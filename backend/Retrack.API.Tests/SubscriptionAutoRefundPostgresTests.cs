using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Retrack.API.Controllers.Admin;
using Retrack.API.Controllers.Depot;
using Retrack.API.Data;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Payout;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>Nhà cung cấp chi giả điều khiển được (lấy lại từ PayoutTestSupport cũ): đếm lệnh, đặt kết quả, số dư, ghi khóa tra cứu. An toàn đa luồng.</summary>
public sealed class ControllablePayoutProvider : IPayoutProvider
{
    private readonly object gate = new();
    private readonly Queue<PayoutResult> queued = new();
    private readonly List<PayoutRequest> calls = [];
    private readonly List<string> lookups = [];
    public string Name { get; set; } = "SIMULATED";
    public bool IsConfigured => true;
    public decimal Balance { get; set; } = 100_000_000m;
    public bool BalanceThrows { get; set; }
    public PayoutResult Default { get; set; } = new(PayoutOutcome.Accepted, "FAKE-REF");
    public PayoutStatusResult Status { get; set; } = new(PayoutStatus.Processing, null);
    public TimeSpan CallDelay { get; set; } = TimeSpan.Zero;
    public void Enqueue(PayoutResult r) { lock (gate) queued.Enqueue(r); }
    public IReadOnlyList<PayoutRequest> Calls { get { lock (gate) return calls.ToList(); } }
    public IReadOnlyList<string> Lookups { get { lock (gate) return lookups.ToList(); } }

    public async Task<PayoutResult> PayoutAsync(PayoutRequest request, CancellationToken ct = default)
    {
        if (CallDelay > TimeSpan.Zero) await Task.Delay(CallDelay, ct);
        lock (gate)
        {
            calls.Add(request);
            var r = queued.Count > 0 ? queued.Dequeue() : Default;
            return r.Outcome == PayoutOutcome.Accepted && r.ProviderRef == "FAKE-REF" ? r with { ProviderRef = "FAKE-REF-" + Guid.NewGuid().ToString("N")[..8] } : r;
        }
    }

    public Task<PayoutStatusResult> GetPayoutAsync(string referenceOrProviderRef, CancellationToken ct = default)
    {
        lock (gate) lookups.Add(referenceOrProviderRef);
        return Task.FromResult(Status);
    }

    public Task<decimal> GetBalanceAsync(CancellationToken ct = default) =>
        BalanceThrows ? throw new InvalidOperationException("Không tra cứu được số dư.") : Task.FromResult(Balance);
}

public sealed class FixedPayoutResolver(IPayoutProvider provider) : IPayoutProviderResolver
{
    public Task<IPayoutProvider> ResolveCurrentAsync(CancellationToken ct = default) => Task.FromResult(provider);
    public IPayoutProvider GetByName(string name) => provider;
}

/// <summary>
/// Hoàn tiền gói tự động qua chi hộ trên PostgreSQL thật (schema tạm từ retrack-system.sql trong Retrack_TV2_test, tự xóa).
/// Kiểm tra: thành công → REFUNDED; đồng thời chỉ một lệnh/một lần gọi; timeout → UNKNOWN → đối soát cùng khóa; lỗi rõ → FAILED → code-2;
/// thiếu số dư → PENDING không gọi; kho chưa có tài khoản đã duyệt; chuyển tay khi đang chạy cần xác nhận; quyền; PAYOS thiếu khóa; duyệt ngân hàng.
/// </summary>
public sealed class SubscriptionAutoRefundPostgresTests : IAsyncLifetime
{
    private readonly string schema = "sub_autorefund_" + Guid.NewGuid().ToString("N");
    private NpgsqlConnection admin = null!;
    private string connection = null!;
    private readonly Guid owner = Guid.NewGuid(), otherOwner = Guid.NewGuid(), adminUser = Guid.NewGuid(), depot = Guid.NewGuid(), otherDepot = Guid.NewGuid();
    private readonly ManualClock clock = new(new DateTime(2026, 1, 10, 3, 0, 0, DateTimeKind.Utc));
    private readonly ControllablePayoutProvider fake = new();

    private sealed class NoPayOs : IPayOsClient
    {
        public bool IsConfigured => false;
        public Task<PayOsLink> CreatePaymentLinkAsync(long code, long amount, string description, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PayOsPayment> GetPaymentAsync(long code, CancellationToken ct = default) => throw new NotSupportedException();
        public bool VerifyWebhookData(JsonElement data, string signature) => false;
    }

    public async Task InitializeAsync()
    {
        var source = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(source)) return;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(source).Database);
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")).Database);
        admin = new(source); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        connection = new NpgsqlConnectionStringBuilder(source) { SearchPath = schema + ",public", Pooling = false }.ConnectionString;
        var sql = await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../db/bootstrap/retrack-system.sql")));
        await using (var setup = new NpgsqlConnection(connection))
        {
            await setup.OpenAsync();
            await using var command = new NpgsqlCommand(sql[..sql.IndexOf("-- RETRACK_SCHEMA_END", StringComparison.Ordinal)] + "\nCOMMIT;", setup) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync();
        }
        await using var db = Open();
        db.Users.AddRange(
            new User { Id = owner, Role = "DEPOT_OWNER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Nguyễn Văn Chủ" },
            new User { Id = otherOwner, Role = "DEPOT_OWNER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Chủ kho khác" },
            new User { Id = adminUser, Role = "ADMIN", Email = Guid.NewGuid() + "@test.invalid", FullName = "Admin" });
        db.Depots.AddRange(new Depot { Id = depot, OwnerId = owner, Name = "Kho A", VerificationStatus = "APPROVED", TaxCode = "0101234567" },
            new Depot { Id = otherDepot, OwnerId = otherOwner, Name = "Kho B", VerificationStatus = "APPROVED", TaxCode = "0309999999" });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("UPDATE system_configs SET config_value = 'DEPOT_SUBSCRIPTION' WHERE config_key = 'BUSINESS_MODEL'");
        await SetBank(owner, "VERIFIED");
    }

    public async Task DisposeAsync()
    {
        if (admin == null) return;
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin); await drop.ExecuteNonQueryAsync(); await admin.DisposeAsync();
    }

    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
    private async Task<T> Sub<T>(Func<DepotSubscriptionService, Task<T>> action) { await using var db = Open(); return await action(new(new DepotSubscriptionRepository(db), new NoPayOs(), clock)); }
    private async Task<DepotSubscriptionRefund> Pay(Func<SubscriptionRefundPayoutService, Task<DepotSubscriptionRefund>> action, IPayoutProvider? provider = null)
    {
        await using var db = Open();
        return await action(new SubscriptionRefundPayoutService(db, new FixedPayoutResolver(provider ?? fake), clock, NullLogger<SubscriptionRefundPayoutService>.Instance));
    }
    private async Task<DepotSubscriptionRefund> RefundOf(Guid id) { await using var db = Open(); return await db.DepotSubscriptionRefunds.AsNoTracking().SingleAsync(x => x.Id == id); }

    private async Task SetBank(Guid user, string? status, bool clear = false)
    {
        await using var db = Open();
        if (clear) await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE users SET bank_name = NULL, bank_bin = NULL, bank_account_number = NULL, bank_account_name = NULL, bank_status = NULL WHERE id = {user}");
        else await db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE users SET bank_name = 'Vietcombank', bank_bin = '970436', bank_account_number = '0987654321',
            bank_account_name = 'NGUYEN VAN CHU', bank_status = {status} WHERE id = {user}");
    }

    /// <summary>Mua một tháng (đối soát tay), gửi yêu cầu hoàn lỗi dịch vụ và Admin duyệt; trả mã yêu cầu đã APPROVED.</summary>
    private async Task<Guid> ApprovedRefundAsync(decimal amount = 100_000, bool decide = true)
    {
        var order = await Sub(s => s.CreateOrderAsync(owner, depot, Guid.NewGuid()));
        await Sub<int>(async s => { await s.SubmitProofAsync(owner, depot, order.Id, new("https://example.test/proof.png", "CK-" + order.Id.ToString("N")[..6])); return 0; });
        await Sub<int>(async s => { await s.ApproveAsync(adminUser, order.Id, "VCB-" + order.Id.ToString("N")[..6]); return 0; });
        var request = await Sub(s => s.RequestRefundAsync(owner, depot, new(Guid.NewGuid(), order.Id, "SERVICE_ERROR", amount, "Lỗi dịch vụ đã xác minh, cần hoàn tiền gói", null, "VCB-01")));
        if (decide) await Sub(s => s.DecideRefundAsync(adminUser, request.Id, new(true, null, "Đồng ý hoàn lỗi dịch vụ", true)));
        return request.Id;
    }

    [PostgresRefundFact]
    public async Task Auto_transfer_with_simulated_provider_ends_refunded_and_owner_sees_only_status()
    {
        var simulated = new SimulatedPayoutProvider(new SimulatedPayoutOptions { Delay = TimeSpan.Zero }, clock);
        var id = await ApprovedRefundAsync();
        var started = await Pay(p => p.StartAsync(id, adminUser), simulated);
        Assert.Equal(SubscriptionPayoutStatuses.Processing, started.PayoutStatus);
        Assert.Matches("^SR-260110-[0-9A-F]{8}$", started.PayoutCode!);
        Assert.Equal("ACCEPTED", started.PayoutGatewayStatus);
        Assert.Equal("APPROVED", started.Status); // chưa tới tiền thì chưa REFUNDED

        var done = await Pay(p => p.ReconcileAsync(id, adminUser), simulated);
        Assert.Equal("REFUNDED", done.Status);
        Assert.Equal(SubscriptionPayoutStatuses.Paid, done.PayoutStatus);
        Assert.Equal(adminUser, done.RefundedBy);
        Assert.StartsWith("SIM-", done.RefundReference);
        Assert.Equal(99_900_000m, await simulated.GetBalanceAsync());

        // Gọi lại là no-op (không chuyển trùng).
        Assert.Equal("REFUNDED", (await Pay(p => p.StartAsync(id, adminUser), simulated)).Status);
        Assert.Equal("REFUNDED", (await Pay(p => p.ReconcileAsync(id, adminUser), simulated)).Status);
        Assert.Equal(99_900_000m, await simulated.GetBalanceAsync());

        var mine = (await Sub(s => s.RefundsAsync(owner, depot, 1, 10))).Items.Single();
        Assert.Null(mine.Payout);
        Assert.Equal("PAID", mine.PayoutStatus);
        Assert.NotNull(mine.PayoutNote);
        var asAdmin = await Sub(s => s.AdminRefundAsync(adminUser, id));
        Assert.Equal(started.PayoutCode, asAdmin.Payout!.Code);
        Assert.Equal("****4321", asAdmin.Payout.SnapshotAccountMasked);
        Assert.Equal(100_000m, (await Sub(s => s.AdminSummaryAsync(adminUser))).RefundedAmount);

        await using var db = Open();
        Assert.True(await db.Notifications.AnyAsync(n => n.UserId == owner && n.Title == "Đã chuyển tiền hoàn gói"));
        Assert.True(await db.AuditLogs.CountAsync(a => a.EntityId == id && a.Action.StartsWith("SUBSCRIPTION_REFUND_PAYOUT_")) >= 3);
    }

    [PostgresRefundFact]
    public async Task Concurrent_approve_and_start_create_one_order_and_call_provider_once()
    {
        var id = await ApprovedRefundAsync(decide: false);
        fake.CallDelay = TimeSpan.FromMilliseconds(200);
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            await Sub(s => s.DecideRefundAsync(adminUser, id, new(true, null, "Đồng ý hoàn lỗi dịch vụ", true)));
            return await Pay(p => p.StartAsync(id, adminUser));
        })));
        Assert.Single(fake.Calls);
        Assert.Single(results.Select(r => r.PayoutCode).Distinct());
        var r = await RefundOf(id);
        Assert.Equal(SubscriptionPayoutStatuses.Processing, r.PayoutStatus);
        Assert.Equal(r.PayoutCode, fake.Calls[0].IdempotencyKey);
        Assert.Equal(r.PayoutCode, fake.Calls[0].ReferenceId);
        Assert.True(fake.Calls[0].Description.Length <= 20);
        Assert.Equal("970436", fake.Calls[0].ToBin);
        // Gửi lại (worker/đối soát) không gọi thêm.
        await Pay(p => p.SubmitAsync(id));
        Assert.Single(fake.Calls);
    }

    [PostgresRefundFact]
    public async Task Timeout_becomes_unknown_and_is_reconciled_with_the_same_key_by_the_worker()
    {
        var id = await ApprovedRefundAsync();
        fake.Enqueue(new(PayoutOutcome.Unknown, null, "NETWORK", "timeout"));
        var unknown = await Pay(p => p.StartAsync(id, adminUser));
        Assert.Equal(SubscriptionPayoutStatuses.Unknown, unknown.PayoutStatus);
        // Không được gửi lệnh mới khi chưa rõ kết quả.
        await Assert.ThrowsAsync<DepotConflictException>(() => Pay(p => p.RetryAsync(id, adminUser)));

        fake.Status = new(PayoutStatus.Processing, "PO-123");
        var processing = await Pay(p => p.ReconcileAsync(id, adminUser));
        Assert.Equal(SubscriptionPayoutStatuses.Processing, processing.PayoutStatus);
        Assert.Equal("PO-123", processing.PayoutProviderRef);

        fake.Status = new(PayoutStatus.Succeeded, "PO-123");
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
        services.AddSingleton<IPayoutProviderResolver>(new FixedPayoutResolver(fake));
        services.AddSingleton<TimeProvider>(clock);
        services.AddLogging();
        services.AddScoped<SubscriptionRefundPayoutService>();
        await using var sp = services.BuildServiceProvider();
        var worker = new SubscriptionRefundPayoutWorker(sp.GetRequiredService<IServiceScopeFactory>(), Options.Create(new PayoutWorkerOptions()), NullLogger<SubscriptionRefundPayoutWorker>.Instance);
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None)); // chưa đủ 30 giây
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        var done = await RefundOf(id);
        Assert.Equal("REFUNDED", done.Status);
        Assert.Equal("PO-123", done.RefundReference);
        Assert.Single(fake.Calls);
        Assert.All(fake.Lookups, k => Assert.Equal(done.PayoutCode, k)); // luôn tra bằng cùng khóa
    }

    [PostgresRefundFact]
    public async Task Definite_failure_becomes_failed_and_retry_uses_code_2()
    {
        var id = await ApprovedRefundAsync();
        fake.Enqueue(new(PayoutOutcome.DefiniteFailure, null, "231", "Sai tài khoản"));
        var failed = await Pay(p => p.StartAsync(id, adminUser));
        Assert.Equal(SubscriptionPayoutStatuses.Failed, failed.PayoutStatus);
        Assert.Contains("Sai tài khoản", failed.PayoutFailReason);
        await using (var db = Open())
        {
            var note = await db.Notifications.SingleAsync(n => n.UserId == owner && n.Title == "Chuyển tiền hoàn gói chưa thành công");
            Assert.DoesNotContain("231", note.Message); // không lộ lỗi nội bộ cho chủ kho
            Assert.DoesNotContain(failed.PayoutCode!, note.Message);
        }
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Pay(p => p.RetryAsync(id, owner)));
        var retried = await Pay(p => p.RetryAsync(id, adminUser));
        Assert.Equal(SubscriptionPayoutStatuses.Processing, retried.PayoutStatus);
        Assert.Equal(2, retried.PayoutAttempt);
        Assert.Equal(2, fake.Calls.Count);
        Assert.Equal(failed.PayoutCode + "-2", fake.Calls[1].IdempotencyKey);
        Assert.Equal(failed.PayoutCode, retried.PayoutCode);
    }

    [PostgresRefundFact]
    public async Task Insufficient_or_unknown_balance_keeps_pending_without_calling_provider()
    {
        var id = await ApprovedRefundAsync();
        fake.Balance = 1_000;
        var pending = await Pay(p => p.StartAsync(id, adminUser));
        Assert.Equal(SubscriptionPayoutStatuses.Pending, pending.PayoutStatus);
        Assert.Empty(fake.Calls);
        fake.Balance = 100_000_000; fake.BalanceThrows = true;
        Assert.Equal(SubscriptionPayoutStatuses.Pending, (await Pay(p => p.RetryAsync(id, adminUser))).PayoutStatus);
        Assert.Empty(fake.Calls);
        fake.BalanceThrows = false;
        var sent = await Pay(p => p.RetryAsync(id, adminUser));
        Assert.Equal(SubscriptionPayoutStatuses.Processing, sent.PayoutStatus);
        Assert.Equal(1, sent.PayoutAttempt);
        Assert.Equal(sent.PayoutCode, Assert.Single(fake.Calls).IdempotencyKey); // PENDING gửi lại CÙNG khóa
        await using var db = Open();
        Assert.True(await db.Notifications.AnyAsync(n => n.UserId == adminUser && n.Title == "Lệnh hoàn gói chờ do thiếu số dư"));
    }

    [PostgresRefundFact]
    public async Task Owner_without_verified_bank_cannot_auto_transfer_but_manual_transfer_still_works()
    {
        await SetBank(owner, "PENDING_VERIFICATION");
        var id = await ApprovedRefundAsync(decide: false);
        var ex = await Assert.ThrowsAsync<DepotConflictException>(() => Pay(async p => { await p.EnsureCanAutoTransferAsync(adminUser, id); return null!; }));
        Assert.Contains("chưa được Admin duyệt", ex.Message);
        await Sub(s => s.DecideRefundAsync(adminUser, id, new(true, null, "Đồng ý, chuyển tay", false)));
        await Assert.ThrowsAsync<DepotConflictException>(() => Pay(p => p.StartAsync(id, adminUser)));
        await SetBank(owner, null, clear: true);
        await Assert.ThrowsAsync<DepotConflictException>(() => Pay(p => p.StartAsync(id, adminUser)));
        Assert.Null((await RefundOf(id)).PayoutStatus);
        Assert.Empty(fake.Calls);

        var manual = await Sub(s => s.MarkRefundTransferredAsync(adminUser, id, new("VCB-TAY-001")));
        Assert.Equal("REFUNDED", manual.Status);
        Assert.Null(manual.PayoutStatus);
    }

    [PostgresRefundFact]
    public async Task Manual_transfer_while_processing_or_unknown_requires_confirmation()
    {
        var id = await ApprovedRefundAsync();
        await Pay(p => p.StartAsync(id, adminUser));
        await Assert.ThrowsAsync<DepotConflictException>(() => Sub(s => s.MarkRefundTransferredAsync(adminUser, id, new("VCB-TAY-002"))));
        var manual = await Sub(s => s.MarkRefundTransferredAsync(adminUser, id, new("VCB-TAY-002", null, true)));
        Assert.Equal("REFUNDED", manual.Status);
        Assert.Equal(SubscriptionPayoutStatuses.Manual, manual.PayoutStatus);
        // Lệnh tự động đã bị thay bằng chuyển tay: đối soát sau đó không đổi gì.
        fake.Status = new(PayoutStatus.Succeeded, "PO-LATE");
        var after = await Pay(p => p.ReconcileAsync(id, adminUser));
        Assert.Equal("VCB-TAY-002", after.RefundReference);
        Assert.Equal(SubscriptionPayoutStatuses.Manual, after.PayoutStatus);

        // Lệnh FAILED thì chuyển tay không cần xác nhận.
        var other = await ApprovedRefundAsync(50_000);
        fake.Enqueue(new(PayoutOutcome.DefiniteFailure, null, "X", "Từ chối"));
        await Pay(p => p.StartAsync(other, adminUser));
        Assert.Equal("REFUNDED", (await Sub(s => s.MarkRefundTransferredAsync(adminUser, other, new("VCB-TAY-003")))).Status);
    }

    [PostgresRefundFact]
    public async Task Only_admin_controls_payouts_and_other_owner_cannot_see_refunds()
    {
        var id = await ApprovedRefundAsync(decide: false);
        await Sub(s => s.DecideRefundAsync(adminUser, id, new(true, null, "Đồng ý hoàn", false)));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Pay(p => p.StartAsync(id, owner)));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Pay(p => p.ReconcileAsync(id, owner)));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sub(s => s.RefundsAsync(otherOwner, depot, 1, 10)));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sub(s => s.AdminRefundAsync(owner, id)));
        Assert.Empty((await Sub(s => s.RefundsAsync(otherOwner, otherDepot, 1, 10))).Items);
        Assert.Empty(fake.Calls);

        Assert.Equal("ADMIN", typeof(AdminSubscriptionPayoutController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        Assert.Equal("DEPOT_OWNER", typeof(DepotOwnerBankController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
    }

    [PostgresRefundFact]
    public async Task Choosing_payos_without_payout_keys_is_rejected()
    {
        await using var db = Open();
        var options = Options.Create(new PayOsPayoutOptions());
        var client = new PayOsPayoutClient(new HttpClient(), options, NullLogger<PayOsPayoutClient>.Instance);
        var reader = new PayoutConfigReader(db);
        var resolver = new PayoutProviderResolver(reader, new SimulatedPayoutProvider(new(), clock), new PayOsPayoutProvider(client, NullLogger<PayOsPayoutProvider>.Instance));
        var settings = new PayoutAdminService(db, reader, resolver, options, clock);
        await Assert.ThrowsAsync<DepotConflictException>(() => settings.UpdateSettingsAsync(new("PAYOS"), adminUser));
        Assert.Equal("SIMULATED", (await settings.GetSettingsAsync()).Provider);
        await Assert.ThrowsAsync<DepotForbiddenException>(() => settings.UpdateSettingsAsync(new("SIMULATED"), owner));

        // Cấu hình đã lưu PAYOS (ví dụ khóa bị gỡ sau đó): không âm thầm chuyển sang mô phỏng.
        await db.Database.ExecuteSqlRawAsync("UPDATE system_configs SET config_value = 'PAYOS' WHERE config_key = 'payout.provider'");
        await Assert.ThrowsAsync<DepotConflictException>(() => resolver.ResolveCurrentAsync());
        var id = await ApprovedRefundAsync(decide: false);
        await Sub(s => s.DecideRefundAsync(adminUser, id, new(true, null, "Đồng ý hoàn", false)));
        await using var db2 = Open();
        var service = new SubscriptionRefundPayoutService(db2, resolver, clock, NullLogger<SubscriptionRefundPayoutService>.Instance);
        await Assert.ThrowsAsync<DepotConflictException>(() => service.EnsureCanAutoTransferAsync(adminUser, id));
        await Assert.ThrowsAsync<DepotConflictException>(() => service.StartAsync(id, adminUser));
        Assert.Null((await RefundOf(id)).PayoutStatus);

        // Chuyển thử: tắt thì từ chối; bật thì đi qua nhà cung cấp đang chọn, gửi lại cùng khóa không chuyển trùng.
        await db.Database.ExecuteSqlRawAsync("UPDATE system_configs SET config_value = 'SIMULATED' WHERE config_key = 'payout.provider'");
        await Assert.ThrowsAsync<DepotConflictException>(() => settings.TestTransferAsync(adminUser, new("abcdef12", 2000, "970436", "0123456789")));
        await settings.UpdateSettingsAsync(new(null, true, 5000), adminUser);
        await Assert.ThrowsAsync<ArgumentException>(() => settings.TestTransferAsync(adminUser, new("abcdef12", 6000, "970436", "0123456789")));
        var first = await settings.TestTransferAsync(adminUser, new("abcdef12", 2000, "970436", "0123456789"));
        var again = await settings.TestTransferAsync(adminUser, new("abcdef12", 2000, "970436", "0123456789"));
        Assert.Equal("ACCEPTED", first.Outcome);
        Assert.Equal(first.ProviderRef, again.ProviderRef);

        // Hạn mức chuyển thử nâng được tới trần 500.000: đặt 500.000 thì chuyển đúng 500.000 được, 500.001 hoặc đặt hạn mức 500.001 bị từ chối.
        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateSettingsAsync(new(null, null, 500_001), adminUser));
        Assert.Equal(500_000m, (await settings.UpdateSettingsAsync(new(null, null, 500_000), adminUser)).TestMaxAmount);
        Assert.Equal("ACCEPTED", (await settings.TestTransferAsync(adminUser, new("big50000", 500_000, "970436", "0123456789"))).Outcome);
        await Assert.ThrowsAsync<ArgumentException>(() => settings.TestTransferAsync(adminUser, new("big50001", 500_001, "970436", "0123456789")));
    }

    [PostgresRefundFact]
    public async Task Owner_bank_changes_wait_for_admin_and_review_rejects_stale_account()
    {
        await SetBank(owner, null, clear: true);
        await using (var db = Open())
        {
            var banks = new OwnerBankService(db, clock);
            await Assert.ThrowsAsync<ArgumentException>(() => banks.UpdateMineAsync(owner, new(null, "97043", "0123456789", "NGUYEN VAN CHU")));
            await Assert.ThrowsAsync<ArgumentException>(() => banks.UpdateMineAsync(owner, new(null, "970436", "12 34", "NGUYEN VAN CHU")));
            await Assert.ThrowsAsync<DepotForbiddenException>(() => banks.UpdateMineAsync(adminUser, new(null, "970436", "0123456789", "ADMIN")));
            var saved = await banks.UpdateMineAsync(owner, new(null, "970436", "0123456789", "  NGUYEN   VAN CHU "));
            Assert.Equal("PENDING_VERIFICATION", saved.Status);
            Assert.Equal("Vietcombank", saved.BankName);
            Assert.Equal("****6789", saved.AccountNumberMasked);
            Assert.Equal("NGUYEN VAN CHU", saved.AccountName);
        }
        await using (var db = Open())
        {
            var banks = new OwnerBankService(db, clock);
            await Assert.ThrowsAsync<DepotForbiddenException>(() => banks.VerifyAsync(owner, owner, "0123456789"));
            await Assert.ThrowsAsync<DepotConflictException>(() => banks.VerifyAsync(adminUser, owner, "0000000000"));
            var list = await banks.ListAsync(adminUser, "PENDING_VERIFICATION", 1, 20);
            Assert.Equal(owner, Assert.Single(list.Items).UserId);
        }
        await using (var db = Open()) Assert.Equal("VERIFIED", (await new OwnerBankService(db, clock).VerifyAsync(adminUser, owner, "0123456789")).Status);
        // Đổi tài khoản → về chờ duyệt, không tự xác minh.
        await using (var db = Open()) Assert.Equal("PENDING_VERIFICATION", (await new OwnerBankService(db, clock).UpdateMineAsync(owner, new("VCB", "970436", "0123456788", "NGUYEN VAN CHU"))).Status);
        await using (var db = Open())
        {
            var banks = new OwnerBankService(db, clock);
            await Assert.ThrowsAsync<ArgumentException>(() => banks.RejectAsync(adminUser, owner, "0123456788", "ngắn"));
            await Assert.ThrowsAsync<DepotConflictException>(() => banks.RejectAsync(adminUser, owner, "0123456789", "Sai tên chủ tài khoản"));
            var rejected = await banks.RejectAsync(adminUser, owner, "0123456788", "Sai tên chủ tài khoản");
            Assert.Equal("REJECTED", rejected.Status);
            Assert.Equal("Sai tên chủ tài khoản", rejected.RejectReason);
        }
        var id = await ApprovedRefundAsync(decide: false);
        await Assert.ThrowsAsync<DepotConflictException>(() => Pay(async p => { await p.EnsureCanAutoTransferAsync(adminUser, id); return null!; }));
        await using (var db = Open())
        {
            Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityId == owner && a.Action == "OWNER_BANK_REJECTED"));
            Assert.True(await db.Notifications.AnyAsync(n => n.UserId == owner && n.Title == "Tài khoản ngân hàng bị từ chối"));
        }
    }

    [Fact]
    public void Codes_keys_and_descriptions_follow_payout_rules()
    {
        var code = SubscriptionRefundPayoutService.Code(new DateTime(2026, 1, 10, 18, 0, 0, DateTimeKind.Utc), "ab12cd34");
        Assert.Equal("SR-260111-AB12CD34", code); // ngày theo giờ Việt Nam
        Assert.Equal(code + "-B", SubscriptionRefundPayoutService.Code(new DateTime(2026, 1, 10, 18, 0, 0, DateTimeKind.Utc), "ab12cd34", 1));
        Assert.Equal(code, SubscriptionRefundPayoutService.KeyFor(code, 1));
        Assert.Equal(code + "-3", SubscriptionRefundPayoutService.KeyFor(code, 3));
        Assert.Equal("RETRACK HOAN AB12CD", SubscriptionRefundPayoutService.Description(code));
        Assert.True(SubscriptionRefundPayoutService.Description(code).Length <= PayOsPayoutClient.MaxDescriptionLength);
        Assert.Null(SubscriptionRefundPayoutService.OwnerNote(null));
        Assert.DoesNotContain("SR-", SubscriptionRefundPayoutService.OwnerNote("FAILED"));
        Assert.True(PayoutBankRules.CheckBank("970436", "0123456789", "A", "VERIFIED").Ready);
        Assert.False(PayoutBankRules.CheckBank("970436", "0123456789", "A", "PENDING_VERIFICATION").Ready);
        Assert.False(PayoutBankRules.CheckBank("970436", "0123456789", " ", "VERIFIED").Ready);
        Assert.Equal("SIMULATED", PayoutConfig.FromValues(new Dictionary<string, string> { ["payout.provider"] = "lạ" }).Provider);
        Assert.Equal(10_000m, PayoutConfig.FromValues(new Dictionary<string, string> { ["payout.test_max_amount"] = "999999999" }).TestMaxAmount);
        Assert.Equal(10_000m, PayoutConfig.FromValues(new Dictionary<string, string> { ["payout.test_max_amount"] = "500001" }).TestMaxAmount); // vượt trần 500.000
        Assert.Equal(500_000m, PayoutConfig.FromValues(new Dictionary<string, string> { ["payout.test_max_amount"] = "500000" }).TestMaxAmount);
    }
}
