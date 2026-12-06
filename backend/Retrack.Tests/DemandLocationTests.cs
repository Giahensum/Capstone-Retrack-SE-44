using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Retrack.API.Data;
using Retrack.API.DTOs.Depot;
using Retrack.API.DTOs.Factory;
using Retrack.API.Models;
using Retrack.API.Models.Enums;
using Retrack.API.Repositories;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Factory;
using Xunit;

namespace Retrack.Tests;

public sealed class DemandLocationTests : IAsyncLifetime
{
    private AppDbContext db = null!;
    private IDbContextTransaction tx = null!;
    private readonly string marker = Guid.NewGuid().ToString("N");
    private readonly User owner = User("DEPOT_OWNER"), otherOwner = User("DEPOT_OWNER");
    private Depot depot = null!, otherDepot = null!;
    private Factory near = null!, hue = null!;
    private static User User(string role) => new() { Role = role, Email = $"location-{Guid.NewGuid()}@test.invalid", IsActive = true };
    private DepotService Service => new(new DepotOwnerRepository(db), new DepotPaymentReadRepository(db));
    public async Task InitializeAsync()
    {
        var cs = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")!;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(cs).Database);
        db = new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).Options);
        await TestDatabase.MigrateAsync(db); tx = await db.Database.BeginTransactionAsync();
        depot = new() { Owner = owner, Name = marker, Address = "Đà Nẵng", Latitude = 16, Longitude = 108 };
        otherDepot = new() { Owner = otherOwner, Name = marker, Address = "Huế", Latitude = 16.463m, Longitude = 107.59m };
        db.Depots.AddRange(depot, otherDepot);
        near = AddFactory("Gần", 48, 16.001m, 108, 5);
        AddFactory("Xa hơn", 48, 16.1m, 108, 4);
        hue = AddFactory("Huế", 46, 16.463m, 107.59m, 1);
        AddFactory("Chưa khai tỉnh", null, 16.003m, 108, 3);
        AddFactory("Chưa khai tọa độ", 48, null, null, 2);
        var inactive = AddFactory("Vô hiệu hóa", 48, 16, 108, 6); inactive.Owner!.IsActive = false;
        AddFactory("Hết hạn", 48, 16, 108, -1);
        await db.SaveChangesAsync();
        db.FactoryDepotPartnerships.Add(new() { FactoryId = near.Id, DepotId = depot.Id, Status = "PENDING", BlockedByFactory = true });
        await db.SaveChangesAsync();
    }
    private Factory AddFactory(string name, int? province, decimal? lat, decimal? lng, int days)
    {
        var factory = new Factory { Owner = User("FACTORY"), Name = marker + name, Address = name, ProvinceCode = province, Latitude = lat, Longitude = lng, VerificationStatus = "APPROVED" };
        db.FactoryDemands.Add(new() { Factory = factory, MaterialType = "IRON", RequiredWeightKg = 100, IsActive = true, Deadline = DateTime.UtcNow.AddDays(days) });
        return factory;
    }
    public async Task DisposeAsync() { if (tx != null) { await tx.RollbackAsync(); await tx.DisposeAsync(); } if (db != null) await db.DisposeAsync(); }

    [Fact]
    public async Task ProvinceRadiusAndNearestAreAppliedBeforePagingAndUnknownDistanceIsLast()
    {
        var all = await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker });
        Assert.Equal(5, all.TotalCount); Assert.Equal(near.Id, all.Items[0].FactoryId);
        Assert.Null(all.Items[^1].DistanceKm); Assert.True(all.Items[0].IsBlocked);
        Assert.Equal("Thành phố Đà Nẵng", all.Items[0].ProvinceName);
        Assert.Equal(near.Address, all.Items[0].FactoryAddress);
        var first = await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, ProvinceCode = 48, PageSize = 2 });
        var last = await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, ProvinceCode = 48, PageSize = 2, Page = 2 });
        Assert.Equal(3, first.TotalCount); Assert.Equal(2, first.Items.Count); Assert.Single(last.Items);
        Assert.Empty(first.Items.Select(x => x.Id).Intersect(last.Items.Select(x => x.Id)));
        Assert.Equal(2, (await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, MaxDistanceKm = 5 })).TotalCount);
        Assert.Single((await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, ProvinceCode = 48, MaxDistanceKm = 5 })).Items);
        Assert.Equal(hue.Id, Assert.Single((await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, ProvinceCode = 46, MaxDistanceKm = 100 })).Items).FactoryId);
        Assert.Empty((await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, ProvinceCode = 79 })).Items);
        Assert.Empty((await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, Page = int.MaxValue })).Items);
    }

    [Fact]
    public async Task SelectedDepotAndSortModeDetermineDistanceWithoutCrossOwnerAccess()
    {
        var other = await Service.GetDemandsAsync(otherOwner.Id, otherDepot.Id, new() { Search = marker });
        Assert.Equal(hue.Id, other.Items[0].FactoryId); Assert.False(other.Items.First(x => x.FactoryId == near.Id).IsBlocked);
        Assert.Equal(hue.Id, (await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, NearestFirst = false })).Items[0].FactoryId);
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Service.GetDemandsAsync(otherOwner.Id, depot.Id, new()));
        var factories = await new DepotOwnerRepository(db).FactoriesAsync(depot.Id, new() { Search = marker, NearestFirst = true });
        var demands = await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker });
        Assert.Equal(factories.Items.First(x => x.Id == near.Id).DistanceKm, demands.Items.First(x => x.FactoryId == near.Id).DistanceKm);
    }

    [Fact]
    public async Task MissingDepotCoordinatesFallBackToDeadlineAndInvalidFiltersAreRejected()
    {
        depot.Latitude = null; depot.Longitude = null; await db.SaveChangesAsync();
        Assert.Equal(hue.Id, (await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker })).Items[0].FactoryId);
        Assert.Equal(3, (await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker, ProvinceCode = 48 })).TotalCount);
        await Assert.ThrowsAsync<ArgumentException>(() => Service.GetDemandsAsync(owner.Id, depot.Id, new() { MaxDistanceKm = 5 }));
        foreach (var radius in new[] { 0d, 2001d, double.NaN, double.PositiveInfinity })
            await Assert.ThrowsAsync<ArgumentException>(() => Service.GetDemandsAsync(owner.Id, depot.Id, new() { MaxDistanceKm = radius }));
        await Assert.ThrowsAsync<ArgumentException>(() => Service.GetDemandsAsync(owner.Id, depot.Id, new() { ProvinceCode = 99 }));
    }

    [Fact]
    public async Task PublicDepotBatchAppearsOnFactoryMarketplaceWithExistingMaterialAndBlockRules()
    {
        near.AcceptedMaterialsCsv = "IRON"; hue.AcceptedMaterialsCsv = "IRON";
        near.CapacityKgPerMonth = 1000; hue.CapacityKgPerMonth = 1000;
        var batch = new InventoryBatch { DepotId = depot.Id, MaterialType = "IRON", DeclaredWeightKg = 100, Status = "MARKETPLACE", Code = marker + "-PUBLIC" };
        db.InventoryBatches.AddRange(batch,
            new InventoryBatch { DepotId = depot.Id, MaterialType = "PET", DeclaredWeightKg = 100, Status = "MARKETPLACE", Code = marker + "-PET" },
            new InventoryBatch { DepotId = depot.Id, MaterialType = "IRON", DeclaredWeightKg = 100, Status = "PENDING_FACTORY", DirectOfferFactoryId = hue.Id, Code = marker + "-DIRECT" });
        await db.SaveChangesAsync();
        var market = new FactoryMarketService(db);
        var visible = (await market.BatchesAsync(hue.OwnerId, new() { Search = marker }, default)).Data!;
        Assert.Equal(batch.Id, Assert.Single(visible.Items).Id);
        Assert.Empty((await market.BatchesAsync(near.OwnerId, new() { Search = marker }, default)).Data!.Items);
        hue.CapacityKgPerMonth = 50; await db.SaveChangesAsync();
        Assert.Empty((await market.BatchesAsync(hue.OwnerId, new() { Search = marker }, default)).Data!.Items);
    }

    [Fact]
    public async Task FactoryCreateUpdateAndDepotReadKeepTheSameVietnamDeadlineAfterReload()
    {
        var factory = new FactoryDemandService(db);
        var input = new DemandRequest { MaterialType = MaterialType.IRON, QuantityKg = 100,
            Deadline = new DateTime(2030, 12, 6, 23, 59, 59, DateTimeKind.Utc) };
        var created = (await factory.CreateAsync(near.OwnerId, input, default)).Data!;
        var expected = new DateTime(2030, 12, 6, 16, 59, 59, DateTimeKind.Utc);
        Assert.Equal(expected, created.Deadline);
        db.ChangeTracker.Clear();
        Assert.Equal(expected, (await db.FactoryDemands.AsNoTracking().SingleAsync(x => x.Id == created.Id)).Deadline);
        Assert.Equal(expected, (await Service.GetDemandsAsync(owner.Id, depot.Id, new() { Search = marker })).Items.Single(x => x.Id == created.Id).Deadline);
        Assert.Equal(expected, (await factory.ListAsync(near.OwnerId, new(), default)).Data!.Items.Single(x => x.Id == created.Id).Deadline);

        // Form mới đã gửi đúng UTC: lưu lại không được trừ thêm 7 giờ.
        input.Deadline = expected;
        Assert.Equal(expected, (await factory.UpdateAsync(near.OwnerId, created.Id, input, default)).Data!.Deadline);
        input.Deadline = new DateTime(2030, 12, 31, 23, 59, 59, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2030, 12, 31, 16, 59, 59, DateTimeKind.Utc),
            (await factory.UpdateAsync(near.OwnerId, created.Id, input, default)).Data!.Deadline);
        input.Deadline = expected.AddHours(-2);
        Assert.Equal(input.Deadline, (await factory.UpdateAsync(near.OwnerId, created.Id, input, default)).Data!.Deadline);
    }

    [Fact]
    public async Task FactoryProvincePersistsAndLegacyAddressChangesDoNotKeepStaleProvince()
    {
        var service = new FactoryProfileService(db);
        var input = new ProfileRequest { CompanyName = near.Name, Address = near.Address, ProvinceCode = 51, CapacityKgPerMonth = 100, AcceptedMaterials = [MaterialType.IRON] };
        Assert.NotNull((await service.UpdateAsync(near.OwnerId, input, default)).Data);
        db.ChangeTracker.Clear();
        Assert.Equal(51, (await service.GetAsync(near.OwnerId, default)).Data!.ProvinceCode);
        input.ProvinceCode = null; await service.UpdateAsync(near.OwnerId, input, default);
        Assert.Equal(51, (await service.GetAsync(near.OwnerId, default)).Data!.ProvinceCode);
        input.Address = "Địa chỉ khác"; await service.UpdateAsync(near.OwnerId, input, default);
        Assert.Null((await service.GetAsync(near.OwnerId, default)).Data!.ProvinceCode);
        input.ProvinceCode = 99;
        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdateAsync(near.OwnerId, input, default));
    }
}
