using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services.Seller;
using Xunit;

namespace Retrack.API.Tests;

public class SellerProfileSecurityTests
{
    private static AppDbContext NewDb() => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static User SeedSeller(AppDbContext db, string password = "OldPassword@123")
    {
        var seller = new User
        {
            Id = Guid.NewGuid(),
            Email = $"seller.{Guid.NewGuid():N}@retrack.test",
            FullName = "Test Seller",
            Phone = "0912345678",
            Role = "SELLER",
            IsActive = true,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password)
        };
        db.Users.Add(seller);
        db.SaveChanges();
        return seller;
    }

    [Fact]
    public async Task ChangePassword_rejects_wrong_current_password_and_accepts_valid_new_password()
    {
        await using var db = NewDb();
        var seller = SeedSeller(db, "OldPassword@123");
        var service = new SellerService(new SellerRepository(db), null!);

        var wrongCurrent = await service.ChangePasswordAsync(seller.Id, new ChangeSellerPasswordDto
        {
            CurrentPassword = "WrongPassword@123",
            NewPassword = "NewPassword@456",
            ConfirmPassword = "NewPassword@456"
        });
        Assert.False(wrongCurrent.Success);
        Assert.Equal(400, wrongCurrent.StatusCode);

        var weakNew = await service.ChangePasswordAsync(seller.Id, new ChangeSellerPasswordDto
        {
            CurrentPassword = "OldPassword@123",
            NewPassword = "weak",
            ConfirmPassword = "weak"
        });
        Assert.False(weakNew.Success);
        Assert.Equal(400, weakNew.StatusCode);

        var ok = await service.ChangePasswordAsync(seller.Id, new ChangeSellerPasswordDto
        {
            CurrentPassword = "OldPassword@123",
            NewPassword = "NewPassword@456",
            ConfirmPassword = "NewPassword@456"
        });
        Assert.True(ok.Success);
        Assert.Equal(200, ok.StatusCode);

        var updated = await db.Users.SingleAsync(u => u.Id == seller.Id);
        Assert.True(BCrypt.Net.BCrypt.Verify("NewPassword@456", updated.PasswordHash));
        Assert.False(BCrypt.Net.BCrypt.Verify("OldPassword@123", updated.PasswordHash));
    }

    [Fact]
    public async Task DeactivateAccount_blocks_when_active_pickup_exists_and_succeeds_when_clear()
    {
        await using var db = NewDb();
        var seller = SeedSeller(db, "SellerPass@123");
        var pickup = new PickupRequest
        {
            Id = Guid.NewGuid(),
            SellerId = seller.Id,
            Address = "123 Nguyen Hue",
            Status = "SCHEDULED"
        };
        db.PickupRequests.Add(pickup);
        await db.SaveChangesAsync();

        var service = new SellerService(new SellerRepository(db), null!);

        var blocked = await service.DeactivateAccountAsync(seller.Id, new DeactivateSellerAccountDto
        {
            CurrentPassword = "SellerPass@123",
            Reason = "Tạm nghỉ"
        });
        Assert.False(blocked.Success);
        Assert.Equal(400, blocked.StatusCode);
        Assert.True((await db.Users.SingleAsync(u => u.Id == seller.Id)).IsActive);

        // Complete the order, then deactivate should succeed
        pickup.Status = "DONE";
        await db.SaveChangesAsync();

        var wrongPwd = await service.DeactivateAccountAsync(seller.Id, new DeactivateSellerAccountDto
        {
            CurrentPassword = "WrongPassword@999"
        });
        Assert.False(wrongPwd.Success);
        Assert.Equal(400, wrongPwd.StatusCode);

        var ok = await service.DeactivateAccountAsync(seller.Id, new DeactivateSellerAccountDto
        {
            CurrentPassword = "SellerPass@123",
            Reason = "Không còn nhu cầu bán phế liệu"
        });
        Assert.True(ok.Success);
        Assert.Equal(200, ok.StatusCode);
        Assert.False((await db.Users.SingleAsync(u => u.Id == seller.Id)).IsActive);
    }
}

