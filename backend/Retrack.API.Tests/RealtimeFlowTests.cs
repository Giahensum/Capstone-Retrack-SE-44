using Microsoft.EntityFrameworkCore;
using Retrack.API.Models;
using Retrack.API.Services.Realtime;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>Tín hiệu realtime của thu gom, lô hàng và hợp đồng hợp tác trên PostgreSQL thật (dùng lại fixture đấu giá: seller, kho A/B).</summary>
public sealed partial class LiquidationV2PostgresTests
{
    private async Task<(Guid Factory, Guid FactoryOwner)> SeedFactoryAsync()
    {
        var owner = Guid.NewGuid();
        var factory = Guid.NewGuid();
        await using var db = Open();
        db.Users.Add(new User { Id = owner, Role = "FACTORY", Email = Guid.NewGuid() + "@test.invalid", FullName = "Nhà máy thử" });
        db.Factories.Add(new Factory { Id = factory, OwnerId = owner, Name = "Nhà máy thử" });
        await db.SaveChangesAsync();
        return (factory, owner);
    }

    [PostgresV2Fact]
    public async Task Realtime_pickup_changes_reach_seller_and_target_depot_owner_only()
    {
        var signals = new CapturedSignals();
        var id = Guid.NewGuid();
        await using (var db = OpenWith(new RealtimeChangeInterceptor(signals)))
        {
            db.PickupRequests.Add(new PickupRequest { Id = id, SellerId = seller, TargetDepotId = depotA, Address = "12 Đường Thử", Status = "PENDING" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Pickup, id), Assert.Single(signals.Items));

        await using var check = Open();
        var audience = await RealtimeSignalPublisher.AudienceAsync(check, signals.Items[0]);
        Assert.Equal(new[] { seller, ownerA }.OrderBy(x => x), audience.UserIds.OrderBy(x => x));
        Assert.DoesNotContain(ownerB, audience.UserIds);
        Assert.Null(audience.BroadcastRole);

        // Nhân viên nhận đơn cập nhật bằng ExecuteUpdate (không qua interceptor) nhưng thông báo lưu cùng giao dịch vẫn phát được tín hiệu.
        signals.Items.Clear();
        await using (var db = OpenWith(new RealtimeChangeInterceptor(signals)))
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.PickupRequests.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, "SCHEDULED"));
            db.Notifications.Add(Notification.ForPickup(seller, id, "Đơn thu gom đã được nhận", "Nhân viên kho đã nhận đơn."));
            await db.SaveChangesAsync();
            Assert.Empty(signals.Items);
            await tx.CommitAsync();
        }
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Pickup, id), Assert.Single(signals.Items));
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Notification, seller), Assert.Single(signals.Notices));
        Assert.Equal(new[] { seller }, (await RealtimeSignalPublisher.AudienceAsync(check, signals.Notices[0])).UserIds);
    }

    [PostgresV2Fact]
    public async Task Realtime_batch_changes_reach_depot_and_factory_and_market_moves_reach_all_factories()
    {
        var (factory, factoryOwner) = await SeedFactoryAsync();
        var signals = new CapturedSignals();
        var id = Guid.NewGuid();
        await using var db = OpenWith(new RealtimeChangeInterceptor(signals));
        db.InventoryBatches.Add(new InventoryBatch { Id = id, DepotId = depotA, MaterialType = "PET", DeclaredWeightKg = 10, Status = "MARKETPLACE" });
        await db.SaveChangesAsync();
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Batch, id, true), Assert.Single(signals.Items)); // lên chợ: mọi nhà máy

        var market = await RealtimeSignalPublisher.AudienceAsync(db, signals.Items[0]);
        Assert.Equal("FACTORY", market.BroadcastRole);
        Assert.Equal(new[] { ownerA }, market.UserIds);

        signals.Items.Clear();
        var batch = await db.InventoryBatches.SingleAsync(x => x.Id == id);
        batch.TargetFactoryId = factory; batch.Status = "ACCEPTED";
        await db.SaveChangesAsync();
        Assert.True(Assert.Single(signals.Items).ListChanged); // rời chợ: danh sách chợ cũng đổi
        var accepted = await RealtimeSignalPublisher.AudienceAsync(db, new(RealtimeScopes.Batch, id));
        Assert.Equal(new[] { ownerA, factoryOwner }.OrderBy(x => x), accepted.UserIds.OrderBy(x => x));
        Assert.Null(accepted.BroadcastRole);

        signals.Items.Clear();
        batch.Description = "Ghi chú mới";
        await db.SaveChangesAsync();
        Assert.False(Assert.Single(signals.Items).ListChanged);

        var transport = await RealtimeSignalPublisher.AudienceAsync(db, new(RealtimeScopes.Transport, Guid.NewGuid()));
        Assert.Empty(transport.UserIds);
    }

    [PostgresV2Fact]
    public async Task Realtime_partnership_changes_reach_both_parties()
    {
        var (factory, factoryOwner) = await SeedFactoryAsync();
        var signals = new CapturedSignals();
        var id = Guid.NewGuid();
        await using var db = OpenWith(new RealtimeChangeInterceptor(signals));
        db.FactoryDepotPartnerships.Add(new FactoryDepotPartnership { Id = id, FactoryId = factory, DepotId = depotA, Status = "PENDING" });
        await db.SaveChangesAsync();
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Partnership, id), Assert.Single(signals.Items));
        var audience = await RealtimeSignalPublisher.AudienceAsync(db, signals.Items[0]);
        Assert.Equal(new[] { ownerA, factoryOwner }.OrderBy(x => x), audience.UserIds.OrderBy(x => x));
    }

    [PostgresV2Fact]
    public async Task Realtime_ignores_background_heartbeats_and_signals_admin_queue()
    {
        var signals = new CapturedSignals();
        var pickupId = Guid.NewGuid();
        await using var db = OpenWith(new RealtimeChangeInterceptor(signals));
        var pickup = new PickupRequest { Id = pickupId, SellerId = seller, TargetDepotId = depotA, Address = "12 Đường Thử", Status = "PENDING" };
        db.PickupRequests.Add(pickup);
        await db.SaveChangesAsync();

        // Worker điều phối chỉ làm mới hàng đợi/mốc thời gian: không phát gì.
        signals.Items.Clear();
        db.Set<EmployeeDispatchQueue>().Add(new EmployeeDispatchQueue { PickupId = pickupId, Reason = "Đang chờ" });
        await db.SaveChangesAsync();
        pickup.UpdatedAt = DateTime.UtcNow.AddMinutes(1);
        await db.SaveChangesAsync();
        Assert.Empty(signals.Items);

        db.LiquidationLots.RemoveRange();
        db.AuditLogs.Add(new AuditLog { UserId = adminUser, Action = "REFUND_PAID", EntityName = "depot_subscription_refunds", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var admin = Assert.Single(signals.Items);
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Admin, RealtimeScopes.AdminQueue), admin);
        var audience = await RealtimeSignalPublisher.AudienceAsync(db, admin);
        Assert.Equal("ADMIN", audience.BroadcastRole);
        Assert.Empty(audience.UserIds);
    }
}
