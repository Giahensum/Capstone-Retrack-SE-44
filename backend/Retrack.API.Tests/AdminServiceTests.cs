using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Models.Enums;
using Retrack.API.Repositories;
using Retrack.API.Services;
using Retrack.API.Services.Shared;
using Xunit;
using Retrack.API.Services.Admin;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Tests;

public class AdminServiceTests
{
    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static AdminService NewService(AppDbContext db) => new(new UserRepository(db), new MarketPriceRepository(db), new AuditLogRepository(db), db, new global::Retrack.API.Repositories.DepotStaffRepository(db));

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task PaymentAccountRequiresCompleteBankDetailsAndPersistsForFactory()
    {
        await using var db = NewDb();
        var service = NewService(db);
        Assert.False((await service.GetPaymentAccountAsync()).IsConfigured);
        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdatePaymentAccountAsync(
            new PlatformPaymentAccountDto("Ngân hàng thử nghiệm", "abc", "RETRACK"), Guid.NewGuid()));
        Assert.False((await service.GetPaymentAccountAsync()).IsConfigured);

        var saved = await service.UpdatePaymentAccountAsync(
            new PlatformPaymentAccountDto("Ngân hàng thử nghiệm", "0000000000", "RETRACK"), Guid.NewGuid());
        Assert.True(saved.IsConfigured);
        db.ChangeTracker.Clear();
        Assert.Equal("0000000000", (await NewService(db).GetPaymentAccountAsync()).AccountNumber);
    }

    [Fact]
    public async Task CannotDeleteFormerStaffWhoCreatedStockReceipt()
    {
        await using var db = NewDb();
        var user = new User { Email = "former-staff@test.invalid", Role = "DEPOT_EMPLOYEE", FullName = "Nhân viên đã nghỉ" };
        db.Users.Add(user);
        db.DepotStockReceipts.Add(new DepotStockReceipt { Id = Guid.NewGuid(), DepotId = Guid.NewGuid(), CreatedBy = user.Id, Reference = "Phiếu đã tạo" });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => NewService(db).DeleteUserAsync(user.Id, Guid.NewGuid()));
        Assert.True(await db.Users.AnyAsync(x => x.Id == user.Id));
    }

    private static UpsertMarketPriceDto Price(string material, decimal perKg = 10_000m) => new()
    {
        MaterialType = material,
        PricePerKg = perKg,
        EffectiveDate = Utc(2026, 9, 1),
        Source = "Test"
    };

    // Doanh thu nền tảng chỉ đến từ đơn gói quản lý kho đã thanh toán.
    private static DepotSubscriptionOrder Paid(DateTime at, decimal amount)
        => new() { Id = Guid.NewGuid(), DepotId = Guid.NewGuid(), PayerId = Guid.NewGuid(), OrderCode = Random.Shared.NextInt64(1, long.MaxValue),
            Amount = amount, Status = "PAID", PaidAt = at, CreatedAt = at };

    // ── Bảng giá thị trường: enum ↔ string ────────────────────────

    [Fact]
    public async Task CreateMarketPriceParsesMaterialNameAndReturnsEnumName()
    {
        await using var db = NewDb();
        var service = NewService(db);

        var created = await service.CreateMarketPriceAsync(Price("pet"), Guid.NewGuid());

        Assert.Equal("PET", created.MaterialType);
        Assert.Equal(MaterialType.PET, (await db.MarketPrices.SingleAsync()).MaterialType);
    }

    [Theory]
    [InlineData("Sắt vụn")]
    [InlineData("Nhựa PET")]
    [InlineData("")]
    [InlineData("99")]
    public async Task CreateMarketPriceRejectsValueOutsideMaterialTypeEnum(string material)
    {
        await using var db = NewDb();
        var service = NewService(db);

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateMarketPriceAsync(Price(material), Guid.NewGuid()));
        Assert.Empty(await db.MarketPrices.ToListAsync());
    }

    [Fact]
    public async Task GetMarketPricesFiltersByMaterialType()
    {
        await using var db = NewDb();
        var service = NewService(db);
        var actor = Guid.NewGuid();
        await service.CreateMarketPriceAsync(Price("PET"), actor);
        await service.CreateMarketPriceAsync(Price("IRON", 15_000m), actor);

        var all = await service.GetMarketPricesAsync(null);
        var iron = await service.GetMarketPricesAsync("iron");

        Assert.Equal(2, all.Count);
        Assert.Equal("IRON", Assert.Single(iron).MaterialType);
    }

    [Fact]
    public async Task GetMarketPricesRejectsUnknownMaterialFilter()
    {
        await using var db = NewDb();
        var service = NewService(db);

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetMarketPricesAsync("Đồng cáp"));
    }

    [Fact]
    public async Task UpdateMarketPriceLogsMaterialAsEnumNameNotOrdinal()
    {
        await using var db = NewDb();
        var service = NewService(db);
        var actor = Guid.NewGuid();
        var created = await service.CreateMarketPriceAsync(Price("PET"), actor);

        var updated = await service.UpdateMarketPriceAsync(created.Id, Price("IRON", 15_000m), actor);

        Assert.Equal("IRON", updated.MaterialType);
        var log = await db.AuditLogs.SingleAsync(a => a.Action == "UPDATE" && a.EntityName == "MarketPrice");
        using var oldData = JsonDocument.Parse(log.OldData!);
        Assert.Equal("PET", oldData.RootElement.GetProperty("MaterialType").GetString());
    }

    [Fact]
    public async Task DeleteMarketPriceLogsMaterialAsEnumName()
    {
        await using var db = NewDb();
        var service = NewService(db);
        var actor = Guid.NewGuid();
        var created = await service.CreateMarketPriceAsync(Price("COPPER"), actor);

        await service.DeleteMarketPriceAsync(created.Id, actor);

        Assert.Empty(await db.MarketPrices.ToListAsync());
        var log = await db.AuditLogs.SingleAsync(a => a.Action == "DELETE" && a.EntityName == "MarketPrice");
        using var oldData = JsonDocument.Parse(log.OldData!);
        Assert.Equal("COPPER", oldData.RootElement.GetProperty("MaterialType").GetString());
    }

    // ── Báo cáo doanh thu: nhãn kỳ ────────────────────────────────

    [Fact]
    public async Task RevenueReportGroupsByIsoWeek()
    {
        await using var db = NewDb();
        db.DepotSubscriptionOrders.AddRange(
            Paid(Utc(2026, 1, 1), 100m),   // thứ Năm — ISO 2026-W01
            Paid(Utc(2026, 1, 2), 50m),    // thứ Sáu — cùng tuần
            Paid(Utc(2026, 1, 8), 25m));   // thứ Năm — ISO 2026-W02
        await db.SaveChangesAsync();
        var service = NewService(db);

        var report = await service.GetRevenueReportAsync(Utc(2025, 12, 1), Utc(2026, 2, 1), "week");

        Assert.Equal(175m, report.TotalRevenue);
        Assert.Equal(new[] { "2026-W01", "2026-W02" }, report.Points.Select(p => p.PeriodLabel));
        Assert.Equal(150m, report.Points[0].Amount);
        Assert.Equal(25m, report.Points[1].Amount);
    }

    [Theory]
    [InlineData("day", "2026-01-08")]
    [InlineData("month", "2026-01")]
    [InlineData("WEEK", "2026-W02")]
    [InlineData(null, "2026-01-08")]
    public async Task RevenueReportLabelsPeriodPerGrouping(string? groupBy, string expectedLabel)
    {
        await using var db = NewDb();
        db.DepotSubscriptionOrders.Add(Paid(Utc(2026, 1, 8), 40m));
        await db.SaveChangesAsync();
        var service = NewService(db);

        var report = await service.GetRevenueReportAsync(Utc(2026, 1, 1), Utc(2026, 1, 31), groupBy!);

        Assert.Equal(expectedLabel, Assert.Single(report.Points).PeriodLabel);
    }

    // ── Người dùng ────────────────────────────────────────────────

    [Fact]
    public async Task SetUserActiveRefusesToDisableTheLastActiveAdmin()
    {
        await using var db = NewDb();
        var admin = new User { Email = "admin@retrack.vn", Role = "ADMIN", IsActive = true };
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        var service = NewService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetUserActiveAsync(admin.Id, false, admin.Id));
        Assert.True((await db.Users.SingleAsync()).IsActive);
    }

    [Fact]
    public async Task DeleteUserRefusesToDeleteTheLastActiveAdminAndSelf()
    {
        await using var db = NewDb();
        var admin = new User { Email = "admin@retrack.vn", Role = "ADMIN", IsActive = true };
        var other = new User { Email = "seller@retrack.vn", Role = "SELLER", IsActive = true };
        db.Users.AddRange(admin, other);
        await db.SaveChangesAsync();
        var service = NewService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteUserAsync(admin.Id, other.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteUserAsync(admin.Id, admin.Id));
        Assert.Equal(2, await db.Users.CountAsync());
    }

    [Fact]
    public async Task CreateUserStoresBcryptHashAndWritesAuditLog()
    {
        await using var db = NewDb();
        var actor = Guid.NewGuid();
        var service = NewService(db);

        var created = await service.CreateUserAsync(
            new CreateUserDto { Email = "new@retrack.vn", Password = "secret1", FullName = "Người mới", Phone = "0900000000", Role = "SELLER" }, actor);

        var user = await db.Users.SingleAsync();
        Assert.Equal(created.Id, user.Id);
        Assert.StartsWith("$2", user.PasswordHash);
        Assert.NotEqual("secret1", user.PasswordHash);
        Assert.True(user.IsActive);
        var log = await db.AuditLogs.SingleAsync();
        Assert.Equal("CREATE", log.Action);
        Assert.Equal(actor, log.UserId);
    }

    [Fact]
    public async Task CreateUserRejectsDuplicateEmail()
    {
        await using var db = NewDb();
        db.Users.Add(new User { Email = "dup@retrack.vn", Role = "SELLER", IsActive = true });
        await db.SaveChangesAsync();
        var service = NewService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateUserAsync(
            new CreateUserDto { Email = "dup@retrack.vn", Password = "secret1", FullName = "Trùng", Phone = "0900000000", Role = "SELLER" }, Guid.NewGuid()));
        Assert.Single(db.Users);
    }

    [Theory]
    [InlineData("", "secret1", "Tên")]
    [InlineData("khong-co-a-cong", "secret1", "Tên")]
    [InlineData("a@b.vn", "123", "Tên")]
    [InlineData("a@b.vn", "secret1", " ")]
    public async Task CreateUserRejectsInvalidEmailPasswordOrName(string email, string password, string name)
    {
        await using var db = NewDb();
        var service = NewService(db);

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateUserAsync(
            new CreateUserDto { Email = email, Password = password, FullName = name, Phone = "0900000000", Role = "SELLER" }, Guid.NewGuid()));
        Assert.Empty(db.Users);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task MarketPriceRejectsNonPositivePrice(int price)
    {
        await using var db = NewDb();
        var service = NewService(db);

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateMarketPriceAsync(Price("PET", price), Guid.NewGuid()));
        Assert.Empty(db.MarketPrices);
    }

    [Fact]
    public async Task SetUserActiveDisablesAdminWhenAnotherActiveAdminRemains()
    {
        await using var db = NewDb();
        var first = new User { Email = "a@retrack.vn", Role = "ADMIN", IsActive = true };
        var second = new User { Email = "b@retrack.vn", Role = "ADMIN", IsActive = true };
        db.Users.AddRange(first, second);
        await db.SaveChangesAsync();
        var service = NewService(db);

        var result = await service.SetUserActiveAsync(first.Id, false, second.Id);

        Assert.False(result.IsActive);
        Assert.Contains(await db.AuditLogs.ToListAsync(), a => a.Action == "DEACTIVATE" && a.EntityName == "User");
    }

    [Fact]
    public async Task UpdateUserBumpsUpdatedAt()
    {
        await using var db = NewDb();
        var user = new User { Email = "s@retrack.vn", Role = "SELLER", FullName = "Cũ", Phone = "0900000000", UpdatedAt = Utc(2020, 1, 1) };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var service = NewService(db);

        var result = await service.UpdateUserAsync(user.Id, new UpdateUserDto { FullName = "Mới", Phone = "0911111111" }, Guid.NewGuid());

        Assert.Equal("Mới", result.FullName);
        Assert.True(result.UpdatedAt > Utc(2020, 1, 1));
    }

    [Fact]
    public async Task DeleteUserRefusesWhenDepotDependsOnIt()
    {
        await using var db = NewDb();
        var owner = new User { Email = "depot@retrack.vn", Role = "DEPOT_OWNER" };
        db.Depots.Add(new Depot { Owner = owner, Name = "Kho A", Address = "HCM" });
        await db.SaveChangesAsync();
        var service = NewService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteUserAsync(owner.Id, Guid.NewGuid()));
        Assert.NotNull(await db.Users.FindAsync(owner.Id));
    }

    [Fact]
    public async Task CreateUserRejectsUnknownRole()
    {
        await using var db = NewDb();
        var service = NewService(db);
        var dto = new CreateUserDto { Email = "x@retrack.vn", Password = "Pass@123", FullName = "X", Phone = "0900000000", Role = "SUPER_ADMIN" };

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateUserAsync(dto, Guid.NewGuid()));
    }
}
