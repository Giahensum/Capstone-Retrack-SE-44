using Microsoft.EntityFrameworkCore;
using Npgsql;
using Retrack.API.Data;
using Retrack.API.DTOs.Depot;
using Retrack.API.DTOs.Factory;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Factory;
using Retrack.API.Services.Shared;
using Xunit;

namespace Retrack.API.Tests;

public sealed class BatchPaymentAccountTests
{
    private static BatchPaymentAccountInput Manual(string account = "123456789") => new()
        { Mode = "MANUAL", BankName = "Ngân hàng thử nghiệm", AccountNumber = account, AccountName = "CHU KHO" };

    [Fact]
    public void VerifiedProfileCannotBeClaimedByClientAndManualDoesNotVerifyOwner()
    {
        var owner = new User { Role = "DEPOT_OWNER", BankStatus = "PENDING_VERIFICATION", BankName = "Ngân hàng",
            BankAccountNumber = "111111111", BankAccountName = "CHU KHO" };
        Assert.Throws<DepotConflictException>(() => BatchPaymentAccounts.Create(new() { Mode = "VERIFIED_PROFILE" }, owner, 1));
        Assert.Equal("MANUAL", BatchPaymentAccounts.Create(Manual(), owner, 1).Mode);
        Assert.Equal("PENDING_VERIFICATION", owner.BankStatus);
        Assert.Equal("111111111", owner.BankAccountNumber);
        owner.BankStatus = "VERIFIED";
        var snapshot = BatchPaymentAccounts.Create(new() { Mode = "VERIFIED_PROFILE" }, owner, 1);
        owner.BankAccountNumber = "999999999";
        Assert.Equal("111111111", BatchPaymentAccounts.Read(BatchPaymentAccounts.Write(snapshot))!.AccountNumber);
        Assert.Throws<DepotConflictException>(() => BatchPaymentAccounts.Create(new() { Mode = "VERIFIED_PROFILE",
            BankName = snapshot.BankName, AccountNumber = snapshot.AccountNumber, AccountName = snapshot.AccountName }, owner, 2));
    }

    [Theory]
    [InlineData("123x5678")]
    [InlineData("12345")]
    [InlineData("123456789012345678901")]
    public void InvalidAccountNumberIsRejected(string number) =>
        Assert.Throws<ArgumentException>(() => BatchPaymentAccounts.Create(Manual(number), null, 1));

    [Fact]
    public void FactoryReadsSnapshotOnlyAfterPriceAcceptanceAndDirectDoesNotExposeProfile()
    {
        var b = new InventoryBatch { Depot = new() { Owner = new() { IsActive = true, BankStatus = "VERIFIED", BankName = "Bank", BankAccountNumber = "111111111", BankAccountName = "NAME" } } };
        b.PaymentAccountJson = BatchPaymentAccounts.Write(BatchPaymentAccounts.Create(Manual(), null, 2));
        b.Status = "SETTLEMENT_PENDING"; Assert.Null(FactoryOrderMapper.Map(b).DepotBank);
        b.Status = "SETTLEMENT_ACCEPTED";
        var dto = FactoryOrderMapper.Map(b);
        Assert.Equal("123456789", dto.DepotBank!.AccountNumber); Assert.Equal("MANUAL", dto.DepotBank.Source); Assert.Equal(2, dto.PaymentAccountRevision);
        b.PaymentAccountJson = BatchPaymentAccounts.Write(BatchPaymentAccounts.Create(new() { Mode = "DIRECT" }, null, 3));
        Assert.Null(FactoryOrderMapper.Map(b).DepotBank);
    }

    [PostgresPickupFact]
    public async Task ScopedAccountsAreAtomicAndPaymentLocksTheSnapshot()
    {
        var cs = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")!);
        Assert.Equal("Retrack_TV2_test", cs.Database);
        var schema = "payment_account_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(cs.ConnectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        var scoped = new NpgsqlConnectionStringBuilder(cs.ConnectionString) { SearchPath = schema, Pooling = false }.ConnectionString;
        AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(scoped).Options);
        BatchSettlementService DepotService(AppDbContext db) => new(new DepotBatchRepository(db), new DepotUnitOfWork(db),
            new Retrack.API.Services.Depot.DepotService(new DepotOwnerRepository(db), new DepotPaymentReadRepository(db)));
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "db", "bootstrap"))) root = root.Parent;
            var sql = (await File.ReadAllTextAsync(Path.Combine(root!.FullName, "db/bootstrap/retrack-system.sql")))
                .Replace("SET LOCAL retrack.seed_demo = 'on';", "SET LOCAL retrack.seed_demo = 'off';");
            await using (var conn = new NpgsqlConnection(scoped)) { await conn.OpenAsync(); await using var cmd = new NpgsqlCommand(sql, conn); await cmd.ExecuteNonQueryAsync(); }
            await using var setup = Context();
            var depot = new Depot { Owner = new() { Email = "owner@payment-test.invalid", Role = "DEPOT_OWNER", FullName = "Người giao", Phone = "0901234567", BankStatus = "PENDING_VERIFICATION" }, ContactPhone = "0901111111" };
            var factory = new Factory { Owner = new() { Email = "factory@payment-test.invalid", Role = "FACTORY", FullName = "Người nhận", Phone = "0902222222" }, VerificationStatus = "APPROVED" };
            var batch = new InventoryBatch { Depot = depot, TargetFactory = factory, Status = "SETTLEMENT_PENDING", MaterialType = "IRON", DeclaredWeightKg = 10,
                SettlementWorkflowVersion = 1, SettlementRevision = 1, SettlementProposedAt = DateTime.UtcNow, VatTreatment = "NOT_APPLICABLE", NetAmount = 100000, GrossAmount = 100000,
                QualityCheck = new() { FactoryId = factory.Id, ActualWeightKg = 10, AgreedPricePerKg = 10000, NetAmount = 100000, GrossAmount = 100000 } };
            setup.InventoryBatches.Add(batch); await setup.SaveChangesAsync();
            await Assert.ThrowsAsync<DepotForbiddenException>(() => DepotService(setup).PaymentAccountAsync(Guid.NewGuid(), depot.Id, batch.Id));
            var contacts = await new ShippingRepository(setup).ContactDefaultsAsync(depot.Id, factory.Id, default);
            Assert.Equal("Người giao", contacts.SenderName); Assert.Equal("0901111111", contacts.SenderPhone); Assert.Equal("0902222222", contacts.RecipientPhone);
            await using (var invalid = Context())
                await Assert.ThrowsAsync<ArgumentException>(() => DepotService(invalid).DecideAsync(depot.OwnerId, depot.Id, batch.Id,
                    new() { Accept = true, Revision = 1, Amount = 100000, PaymentAccount = Manual("invalid") }));
            Assert.Equal("SETTLEMENT_PENDING", await setup.InventoryBatches.AsNoTracking().Where(x => x.Id == batch.Id).Select(x => x.Status).SingleAsync());
            await using (var db = Context()) await DepotService(db).DecideAsync(depot.OwnerId, depot.Id, batch.Id,
                new() { Accept = true, Revision = 1, Amount = 100000, PaymentAccount = Manual() });
            await using (var db = Context()) await DepotService(db).UpdatePaymentAccountAsync(depot.OwnerId, depot.Id, batch.Id, new() { ExpectedRevision = 1, Account = Manual("222222222") });
            await using (var db = Context())
            {
                var service = new FactoryOrderService(db);
                var stale = await service.ReportPaymentAsync(factory.OwnerId, batch.Id, new() { PaymentMethod = "CASH", PaymentReference = "TEST-CASH", PaymentAccountRevision = 1 }, default);
                Assert.Equal(ServiceOutcome.Conflict, stale.Outcome);
            }
            async Task<bool> Change()
            {
                await using var db = Context();
                try { await DepotService(db).UpdatePaymentAccountAsync(depot.OwnerId, depot.Id, batch.Id, new() { ExpectedRevision = 2, Account = Manual("333333333") }); return true; }
                catch (DepotConflictException) { return false; }
            }
            async Task<bool> Pay(int revision)
            {
                await using var db = Context();
                return (await new FactoryOrderService(db).ReportPaymentAsync(factory.OwnerId, batch.Id,
                    new() { PaymentMethod = "CASH", PaymentReference = "TEST-CASH", PaymentAccountRevision = revision }, default)).Outcome == ServiceOutcome.Success;
            }
            var results = await Task.WhenAll(Change(), Pay(2)); Assert.Single(results, x => x);
            if (!results[1]) Assert.True(await Pay(3));
            Assert.True(await Pay(results[1] ? 2 : 3)); // Gửi lại cùng báo thanh toán không tạo thêm giao dịch.
            await using (var db = Context()) await Assert.ThrowsAsync<DepotConflictException>(() => DepotService(db).UpdatePaymentAccountAsync(depot.OwnerId, depot.Id, batch.Id,
                new() { ExpectedRevision = results[1] ? 2 : 3, Account = Manual("444444444") }));
            await using (var db = Context())
            {
                await DepotService(db).ConfirmPaymentAsync(depot.OwnerId, depot.Id, batch.Id, 100000, "TEST-CASH");
                await DepotService(db).ConfirmPaymentAsync(depot.OwnerId, depot.Id, batch.Id, 100000, "TEST-CASH");
            }
            Assert.Equal(1, await setup.PlatformTransactions.CountAsync(x => x.SourceId == batch.Id));
            Assert.Equal("PENDING_VERIFICATION", await setup.Users.AsNoTracking().Where(x => x.Id == depot.OwnerId).Select(x => x.BankStatus).SingleAsync());
            Assert.True(await setup.BatchWorkflowEvents.AnyAsync(x => x.BatchId == batch.Id && x.Action == "PAYMENT_ACCOUNT_CHANGED"));
        }
        finally { await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin); await drop.ExecuteNonQueryAsync(); }
    }
}
