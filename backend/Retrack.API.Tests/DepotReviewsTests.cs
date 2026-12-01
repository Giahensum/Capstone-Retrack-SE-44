using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services.Depot;
using Xunit;

namespace Retrack.API.Tests;

public sealed class DepotReviewsTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private AppDbContext db = null!;
    private readonly User owner = new() { Role = "DEPOT_OWNER", Email = "review-owner@test.local", FullName = "Chủ kho A" };
    private readonly User otherOwner = new() { Role = "DEPOT_OWNER", Email = "review-other@test.local", FullName = "Chủ kho B" };
    private readonly User seller = new() { Role = "SELLER", Email = "review-seller@test.local", FullName = "Nguyễn Văn Bán" };
    private readonly User factoryOwner = new() { Role = "FACTORY", Email = "review-factory@test.local", FullName = "Đại diện nhà máy" };
    private Depot depot = null!;
    private Depot otherDepot = null!;
    private Factory factory = null!;

    private DepotService Service() => new(new DepotOwnerRepository(db), new DepotPaymentReadRepository(db));

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        connection.CreateFunction("NOW", () => DateTime.UtcNow.ToString("O"));
        db = new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        depot = new() { Name = "Kho Minh Phát", Address = "Đà Nẵng", Owner = owner, VerificationStatus = "APPROVED" };
        otherDepot = new() { Name = "Kho Khác", Address = "Đà Nẵng", Owner = otherOwner, VerificationStatus = "APPROVED" };
        factory = new() { Name = "Nhà máy Tái Chế Xanh", Address = "Hòa Khánh", Owner = factoryOwner };
        db.Depots.AddRange(depot, otherDepot);
        db.Factories.Add(factory);
        db.Users.Add(seller);

        var p1 = new PickupRequest { Seller = seller, TargetDepot = depot, Address = "Hải Châu", Status = "DONE" };
        var p2 = new PickupRequest { Seller = seller, TargetDepot = depot, Address = "Ngũ Hành Sơn", Status = "DONE" };
        var pOther = new PickupRequest { Seller = seller, TargetDepot = otherDepot, Address = "Thanh Khê", Status = "DONE" };
        db.PickupRequests.AddRange(p1, p2, pOther);

        var b1 = new InventoryBatch { Code = "LO-2612-001", Depot = depot, TargetFactory = factory, MaterialType = "PET", DeclaredWeightKg = 500, Status = "PAID" };
        var bOther = new InventoryBatch { Code = "LO-2612-999", Depot = otherDepot, TargetFactory = factory, MaterialType = "PET", DeclaredWeightKg = 300, Status = "PAID" };
        db.InventoryBatches.AddRange(b1, bOther);

        var now = DateTime.UtcNow;
        db.SellerDepotReviews.AddRange(
            new SellerDepotReview { PickupRequest = p1, Depot = depot, Rating = 5, Comment = "Thu gom nhanh gọn", CreatedAt = now.AddHours(-3) },
            new SellerDepotReview { PickupRequest = p2, Depot = depot, Rating = 3, Comment = "Cần đến đúng giờ hơn", CreatedAt = now.AddHours(-1) },
            new SellerDepotReview { PickupRequest = pOther, Depot = otherDepot, Rating = 1, Comment = "Thuộc kho khác", CreatedAt = now });
        db.FactoryDepotReviews.AddRange(
            new FactoryDepotReview { Batch = b1, Factory = factory, Depot = depot, Rating = 4, Comment = "Hàng phân loại tốt", CreatedAt = now.AddHours(-2) },
            new FactoryDepotReview { Batch = bOther, Factory = factory, Depot = otherDepot, Rating = 2, Comment = "Kho khác", CreatedAt = now });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await db.DisposeAsync();
        await connection.DisposeAsync();
    }

    [Fact]
    public async Task ReturnsCombinedSummaryAndFiltersBySourceRatingAndPage()
    {
        var all = await Service().GetReviewsAsync(owner.Id, depot.Id, new DepotReviewQuery { Page = 1, PageSize = 2 });
        Assert.Equal(3, all.Summary.TotalCount);
        Assert.Equal(4m, all.Summary.AverageRating);
        Assert.Equal(2, all.Summary.SellerCount);
        Assert.Equal(4m, all.Summary.SellerAverageRating);
        Assert.Equal(1, all.Summary.FactoryCount);
        Assert.Equal(4m, all.Summary.FactoryAverageRating);

        Assert.Equal(3, all.Reviews.TotalCount);
        Assert.Equal(2, all.Reviews.Items.Count);
        Assert.Equal("SELLER", all.Reviews.Items[0].Source);
        Assert.Equal(3, all.Reviews.Items[0].Rating);
        Assert.Equal("Nguyễn Văn Bán", all.Reviews.Items[0].ReviewerName);
        Assert.Equal("FACTORY", all.Reviews.Items[1].Source);
        Assert.Equal("LO-2612-001", all.Reviews.Items[1].ReferenceCode);
        Assert.Equal("Nhà máy Tái Chế Xanh", all.Reviews.Items[1].ReviewerName);

        var factoryOnly = await Service().GetReviewsAsync(owner.Id, depot.Id, new DepotReviewQuery { Source = "FACTORY" });
        Assert.Single(factoryOnly.Reviews.Items);
        Assert.Equal("FACTORY", factoryOnly.Reviews.Items[0].Source);

        var fiveStars = await Service().GetReviewsAsync(owner.Id, depot.Id, new DepotReviewQuery { Rating = 5 });
        Assert.Single(fiveStars.Reviews.Items);
        Assert.Equal("Thu gom nhanh gọn", fiveStars.Reviews.Items[0].Comment);
    }

    [Fact]
    public async Task RejectsWrongOwnerAndInvalidFilters()
    {
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Service().GetReviewsAsync(otherOwner.Id, depot.Id, new DepotReviewQuery()));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().GetReviewsAsync(owner.Id, depot.Id, new DepotReviewQuery { Source = "ADMIN" }));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().GetReviewsAsync(owner.Id, depot.Id, new DepotReviewQuery { Rating = 6 }));
    }
}
