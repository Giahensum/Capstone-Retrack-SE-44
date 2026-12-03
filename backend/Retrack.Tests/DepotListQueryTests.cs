using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Retrack.API.Data;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Xunit;

namespace Retrack.Tests;

// Fixture riêng trong transaction: không đổi seed hoặc xóa dữ liệu của bài kiểm thử khác.
public sealed class DepotListQueryTests : IAsyncLifetime
{
    private AppDbContext db = null!;
    private IDbContextTransaction tx = null!;
    private readonly User owner = NewUser("DEPOT_OWNER"), otherOwner = NewUser("DEPOT_OWNER"), seller = NewUser("SELLER");
    private Depot depot = null!, otherDepot = null!;
    private static User NewUser(string role) => new() { Email = $"lists-{Guid.NewGuid()}@test.invalid", Role = role, FullName = "Nguyễn An", Phone = "0901234567", IsActive = true };
    public async Task InitializeAsync()
    {
        var connection = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")!;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(connection).Database);
        db = new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        await TestDatabase.MigrateAsync(db);
        tx = await db.Database.BeginTransactionAsync();
        depot = new() { Owner = owner, Name = "Kho kiểm tra danh sách", Address = "Đà Nẵng" };
        otherDepot = new() { Owner = otherOwner, Name = "Kho khác", Address = "Đà Nẵng" };
        db.Depots.AddRange(depot, otherDepot); db.Users.Add(seller);
        await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { if (tx != null) { await tx.RollbackAsync(); await tx.DisposeAsync(); } if (db != null) await db.DisposeAsync(); }

    [Fact]
    public async Task BatchSearchUnderstandsVietnameseAndPagingIsStableAndScoped()
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < 25; i++) db.InventoryBatches.Add(new() { DepotId = depot.Id, MaterialType = "IRON", Code = $"LO-IRON-{i}", DeclaredWeightKg = 1, Status = "LISTED", CreatedAt = now });
        db.InventoryBatches.AddRange(new InventoryBatch { DepotId = otherDepot.Id, MaterialType = "IRON", Status = "LISTED" }, new InventoryBatch { DepotId = depot.Id, MaterialType = "PET", Status = "LISTED" });
        await db.SaveChangesAsync();
        var repo = new DepotBatchRepository(db);
        var ids = new List<Guid>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await repo.ListAsync(depot.Id, new() { Search = " sẮt ", Status = "LISTED", Page = page, PageSize = 10 });
            Assert.Equal(25, result.TotalCount); Assert.Equal(page == 3 ? 5 : 10, result.Items.Count);
            ids.AddRange(result.Items.Select(x => x.Id));
        }
        Assert.Equal(25, ids.Distinct().Count());
        var again = await repo.ListAsync(depot.Id, new() { Search = "sắt", PageSize = 10 });
        Assert.Equal(ids.Take(10), again.Items.Select(x => x.Id));
        Assert.Single((await repo.ListAsync(depot.Id, new() { Search = " lo-iron-24 " })).Items);
        Assert.Empty((await repo.ListAsync(depot.Id, new() { Page = int.MaxValue })).Items);
    }

    [Fact]
    public async Task FactoryNoRelationshipIsPendingAndContractsFilterBeforePaging()
    {
        var prefix = Guid.NewGuid().ToString("N");
        for (var i = 0; i < 25; i++)
        {
            var factory = new Factory { Owner = NewUser("FACTORY"), Name = prefix + " Nhà máy " + i, VerificationStatus = "APPROVED" };
            db.Factories.Add(factory);
            if (i < 3) db.FactoryDepotPartnerships.Add(new() { Factory = factory, Depot = depot, Status = i == 2 ? "BLOCKED" : i == 1 ? "PENDING" : "APPROVED", ContractStatus = i < 2 ? "PENDING_DEPOT" : null, ContractCode = "HD-" + i });
            db.FactoryDemands.Add(new() { Factory = factory, MaterialType = i == 0 ? "Sắt" : "IRON", Deadline = DateTime.UtcNow.AddDays(1), IsActive = true, RequiredWeightKg = 1 });
        }
        await db.SaveChangesAsync();
        var owners = new DepotOwnerRepository(db);
        var first = await owners.FactoriesAsync(depot.Id, new() { Search = prefix.ToUpperInvariant(), Status = "PENDING", PageSize = 10 });
        var second = await owners.FactoriesAsync(depot.Id, new() { Search = prefix, Status = "PENDING", Page = 2, PageSize = 10 });
        Assert.Equal(23, first.TotalCount); Assert.Equal(10, first.Items.Count); Assert.Empty(first.Items.Select(x => x.Id).Intersect(second.Items.Select(x => x.Id)));
        var contracts = await new DepotPartnershipRepository(db).ListAsync(depot.Id, new() { Search = prefix.ToUpperInvariant(), Status = "PENDING_DEPOT", PageSize = 1 }, default);
        Assert.Equal(2, contracts.TotalCount); Assert.Single(contracts.Items);
        Assert.Equal(25, (await owners.DemandsAsync(depot.Id, new() { Search = " SẮT " }, DateTime.UtcNow)).TotalCount);
        Assert.Equal(0, (await owners.FactoriesAsync(depot.Id, new() { Search = prefix + "%" })).TotalCount);
        Assert.Empty((await new DepotPartnershipRepository(db).ListAsync(otherDepot.Id, new(), default)).Items);
    }

    [Fact]
    public async Task PriceAndPaymentFiltersAreScopedAndCaseInsensitive()
    {
        db.DepotBuyingPrices.AddRange(new DepotBuyingPrice { Depot = depot, MaterialType = "IRON", PricePerKg = 5000, IsActive = true }, new DepotBuyingPrice { Depot = depot, MaterialType = "PET", PricePerKg = 3000, IsActive = false }, new DepotBuyingPrice { Depot = otherDepot, MaterialType = "IRON", PricePerKg = 9000, IsActive = true });
        db.PickupRequests.AddRange(new PickupRequest { Seller = seller, TargetDepot = depot, Status = "AWAITING_PAYMENT" }, new PickupRequest { Seller = seller, TargetDepot = otherDepot, Status = "AWAITING_PAYMENT" });
        await db.SaveChangesAsync();
        var prices = new DepotBuyingPriceRepository(db);
        Assert.Equal(5000m, Assert.Single((await prices.ListAsync(depot.Id, new() { Search = " SẮT ", Status = "ACTIVE" })).Items).PricePerKg);
        Assert.Equal("PET", Assert.Single((await prices.ListAsync(depot.Id, new() { Status = "INACTIVE" })).Items).MaterialType);
        var payments = new DepotPaymentReadRepository(db);
        Assert.Single((await payments.ListAsync(depot.Id, new() { Search = " NGUYỄN ", Status = "AWAITING_PAYMENT" })).Items);
        Assert.Single((await payments.ListAsync(depot.Id, new() { Search = "012345" })).Items);
    }

    [Fact]
    public async Task StaffAndAreaSearchTrimAndIgnoreCaseWithoutLeakingOtherDepots()
    {
        var staff = NewUser("DEPOT_EMPLOYEE");
        db.DepotStaffs.Add(new() { Depot = depot, User = staff, StaffType = "DEPOT_EMPLOYEE", IsActive = true });
        for (var i = 0; i < 23; i++) db.EmployeeCollectionAreas.Add(new() { DepotId = depot.Id, Name = "Ngũ Hành Sơn", Latitude = 16, Longitude = 108, RadiusMeters = 1000 });
        db.EmployeeCollectionAreas.Add(new() { DepotId = otherDepot.Id, Name = "Ngũ Hành Sơn", Latitude = 16, Longitude = 108, RadiusMeters = 1000 });
        await db.SaveChangesAsync();
        var staffRepo = new DepotStaffRepository(db);
        Assert.Single((await staffRepo.ListAsync(depot.Id, new() { Search = " NGUYỄN ", Status = "ACTIVE" })).Items);
        Assert.Single((await staffRepo.ListAsync(depot.Id, new() { Search = "012345" })).Items);
        Assert.Empty((await staffRepo.ListAsync(otherDepot.Id, new() { Search = "Nguyễn" })).Items);
        var areas = new DepotDispatchRepository(db);
        var first = await areas.AreasAsync(depot.Id, new() { Search = " NGŨ HÀNH ", PageSize = 10 });
        var next = await areas.AreasAsync(depot.Id, new() { Search = "ngũ hành", PageSize = 10, Page = 2 });
        Assert.Equal(23, first.TotalCount); Assert.Equal(10, first.Items.Count);
        Assert.Empty(first.Items.Select(x => x.Id).Intersect(next.Items.Select(x => x.Id)));
    }

    [Fact]
    public async Task ReusableAndHistoryFiltersKeepTotalsAndSupportEmptyLastPages()
    {
        for (var i = 0; i < 25; i++)
        {
            var receipt = new DepotStockReceipt { Id = Guid.NewGuid(), Depot = depot, CreatedBy = owner.Id, Reference = "Phiếu Tivi " + i, Status = "POSTED", ReceivedAt = DateTime.UtcNow, PostedAt = DateTime.UtcNow, PostedBy = owner.Id, CostsConfirmed = true, PurchaseCost = 100 };
            var line = new DepotStockLine { Receipt = receipt, Kind = "REUSABLE", Name = "Tivi " + i, Unit = "cái", Quantity = 1, AllocatedCost = 100 };
            db.DepotStockLines.Add(line);
            if (i == 0) db.DepotReuseSales.Add(new() { Line = line, Quantity = 1, UnitPrice = 200, UnitCost = 100, Note = "ĐÃ GIAO", CreatedBy = owner.Id });
        }
        await db.SaveChangesAsync();
        var stock = new DepotStockRepository(db);
        var available = await stock.ReusableAsync(depot.Id, new() { Status = "AVAILABLE", Search = " TIVI ", PageSize = 10 });
        Assert.Equal(24, available.TotalCount); Assert.Equal(10, available.Items.Count); Assert.All(available.Items, x => Assert.True(x.AvailableQuantity > 0));
        Assert.Single((await stock.ReusableAsync(depot.Id, new() { Status = "SOLD_OUT" })).Items);
        Assert.Single((await stock.SalesAsync(depot.Id, new() { Search = " đã giao " })).Items);
        Assert.Empty((await stock.SalesAsync(otherDepot.Id, new())).Items);
        var history = new DepotInventoryRepository(db);
        var page = await history.HistoryAsync(depot.Id, new() { Source = "RECEIPT", Status = "POSTED", Search = " tivi ", Page = 3, PageSize = 10 });
        Assert.Equal(25, page.TotalCount); Assert.Equal(5, page.Items.Count);
        Assert.Empty((await history.HistoryAsync(depot.Id, new() { Page = int.MaxValue })).Items);
    }
}
