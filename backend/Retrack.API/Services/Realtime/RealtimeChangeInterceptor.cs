using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Retrack.API.Models;

namespace Retrack.API.Services.Realtime;

/// <summary>
/// Bắt thay đổi của đấu giá, đơn thu gom, lô hàng và hợp đồng hợp tác ở một chỗ (request, worker, webhook) và chỉ phát tín hiệu
/// SAU KHI dữ liệu đã commit, để giao diện tải lại không đọc phải dữ liệu cũ. Rollback thì không phát.
/// Lưu ý: cập nhật hàng loạt (ExecuteUpdate/SQL thô) không đi qua đây; các thao tác nhận đơn/nhận chuyến được bắt nhờ thông báo lưu cùng giao dịch.
/// </summary>
public sealed class RealtimeChangeInterceptor(IRealtimeSignalQueue queue) : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private static readonly string[] MarketStates = ["MARKETPLACE", "LISTED"];
    private readonly ConditionalWeakTable<DbContext, Dictionary<(string Scope, Guid Id), bool>> pending = new();

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        FlushIfCommitted(eventData.Context);
        return result;
    }

    public ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        FlushIfCommitted(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData) => DiscardIfNoTransaction(eventData.Context);

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        DiscardIfNoTransaction(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Flush(eventData.Context);

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Flush(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Discard(eventData.Context);

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Discard(eventData.Context);
        return Task.CompletedTask;
    }

    // Giao dịch mới trên cùng DbContext: bỏ phần còn sót của giao dịch trước đã bị hủy ngầm (dispose không commit).
    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        Discard(eventData.Context);
        return result;
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        Discard(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Collect(DbContext? context)
    {
        if (context == null) return;
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (OnlyHeartbeat(entry)) continue;
            var (scope, id, listChanged) = Describe(entry);
            Add(context, scope, id, listChanged);
            // Thông báo mới: người nhận cần cập nhật chuông và danh sách thông báo.
            if (entry.Entity is Notification notice && entry.State == EntityState.Added) Add(context, RealtimeScopes.Notification, notice.UserId, false);
            if (NeedsAdmin(entry)) Add(context, RealtimeScopes.Admin, RealtimeScopes.AdminQueue, false);
        }
    }

    private void Add(DbContext context, string? scope, Guid? id, bool listChanged)
    {
        if (scope == null || id == null || id == Guid.Empty) return;
        var changes = pending.GetOrCreateValue(context);
        var key = (scope, id.Value);
        changes[key] = listChanged || changes.GetValueOrDefault(key);
    }

    // Worker nền chỉ cập nhật mốc kiểm tra thì không phải thay đổi người dùng cần thấy (tránh phát tín hiệu liên tục).
    private static bool OnlyHeartbeat(EntityEntry entry) => entry.State == EntityState.Modified && entry.Properties.Where(p => p.IsModified)
        .All(p => p.Metadata.Name is "UpdatedAt" or "LastCheckedAt" or "LastSyncedAt" or "LastWebhookAt" or "NextCheckAt");

    /// <summary>Thay đổi làm đổi hàng đợi của Admin. Lệnh hoàn tiền cập nhật bằng SQL thô được bắt qua nhật ký lưu cùng giao dịch.</summary>
    private static bool NeedsAdmin(EntityEntry entry) => entry.Entity switch
    {
        DepotVerificationSubmission or DepotSubscriptionOrder or DepotSubscriptionRefund => true,
        Retrack.API.Models.Factory => entry.State == EntityState.Added || entry.Properties.Any(p => p.IsModified && p.Metadata.Name.StartsWith("Verification", StringComparison.Ordinal)),
        LiquidationAgreement => entry.State == EntityState.Modified && (entry.Property(nameof(LiquidationAgreement.AbandonReportedAt)).IsModified || entry.Property(nameof(LiquidationAgreement.Resolution)).IsModified),
        AuditLog log => entry.State == EntityState.Added && log.EntityName != null && (log.EntityName.Contains("Refund", StringComparison.OrdinalIgnoreCase) || log.EntityName.Contains("subscription", StringComparison.OrdinalIgnoreCase)),
        _ => false,
    };

    private static (string? Scope, Guid? Id, bool ListChanged) Describe(EntityEntry entry) => entry.Entity switch
    {
        // Đấu giá thanh lý
        LiquidationLot lot => (RealtimeScopes.Liquidation, lot.Id, entry.State == EntityState.Added || StatusChanged(entry, nameof(LiquidationLot.Status))),
        LiquidationItem item => (RealtimeScopes.Liquidation, item.LotId, false),
        LiquidationItemBid bid => (RealtimeScopes.Liquidation, bid.LotId, false),
        LiquidationParticipation participation => (RealtimeScopes.Liquidation, participation.LotId, false),
        LiquidationParticipationItem line => (RealtimeScopes.Liquidation, line.Participation?.LotId, false),
        LiquidationAgreement agreement => (RealtimeScopes.Liquidation, agreement.LotId, false),
        LiquidationHandover handover => (RealtimeScopes.Liquidation, handover.Agreement?.LotId, false),
        // Thu gom
        PickupRequest pickup => (RealtimeScopes.Pickup, pickup.Id, false),
        PickupRequestItem pickupItem => (RealtimeScopes.Pickup, pickupItem.PickupRequestId, false),
        PickupCheckIn checkIn => (RealtimeScopes.Pickup, checkIn.PickupRequestId, false),
        EmployeeCollectionEvent collection => (RealtimeScopes.Pickup, collection.PickupRequestId, false),
        // Lô hàng và vận chuyển
        InventoryBatch batch => (RealtimeScopes.Batch, batch.Id, TouchesMarket(entry)),
        BatchQualityCheck quality => (RealtimeScopes.Batch, quality.BatchId, false),
        BatchWorkflowEvent workflow => (RealtimeScopes.Batch, workflow.BatchId, false),
        ExternalShipment shipment => (RealtimeScopes.Batch, shipment.BatchId, false),
        TransportJob job => (RealtimeScopes.Batch, job.BatchId, false),
        DriverDeliveryEvent delivery => (RealtimeScopes.Transport, delivery.JobId, false),
        // Điều phối, ca làm và giá thu mua. Không bắt employee_dispatch_queue: worker cập nhật bảng này mỗi 5 giây.
        EmployeeDispatchEvent dispatch => (RealtimeScopes.Pickup, dispatch.PickupId, false),
        EmployeeDispatchShift shift => (RealtimeScopes.Shift, shift.AreaId, false),
        EmployeeCollectionArea area => (RealtimeScopes.Shift, area.Id, false),
        DepotBuyingPrice price => (RealtimeScopes.Price, price.DepotId, false),
        // Hợp đồng hợp tác Nhà máy – Kho
        FactoryDepotPartnership partnership => (RealtimeScopes.Partnership, partnership.Id, false),
        // Thông báo lưu cùng giao dịch: bắt được cả thao tác nhận đơn/nhận chuyến vốn cập nhật bằng ExecuteUpdate.
        Notification notice when entry.State == EntityState.Added => Describe(notice),
        _ => (null, null, false),
    };

    private static (string? Scope, Guid? Id, bool ListChanged) Describe(Notification notice) =>
        notice.PickupRequestId != null ? (RealtimeScopes.Pickup, notice.PickupRequestId, false)
        : notice.BatchId != null ? (RealtimeScopes.Batch, notice.BatchId, false)
        : notice.TransportJobId != null ? (RealtimeScopes.Transport, notice.TransportJobId, false)
        : (null, null, false);

    private static bool StatusChanged(EntityEntry entry, string property) => entry.State == EntityState.Modified && entry.Property(property).IsModified;

    /// <summary>Lô mới đăng chợ hoặc đổi trạng thái từ/đến chợ chung: danh sách chợ của mọi nhà máy đổi.</summary>
    private static bool TouchesMarket(EntityEntry entry)
    {
        var status = entry.Property(nameof(InventoryBatch.Status));
        if (entry.State == EntityState.Modified && !status.IsModified) return false;
        return MarketStates.Contains(status.CurrentValue as string) || entry.State != EntityState.Added && MarketStates.Contains(status.OriginalValue as string);
    }

    private void FlushIfCommitted(DbContext? context)
    {
        if (context?.Database.CurrentTransaction == null) Flush(context);
    }

    private void Flush(DbContext? context)
    {
        if (context == null || !pending.TryGetValue(context, out var changes)) return;
        pending.Remove(context);
        foreach (var (key, listChanged) in changes) queue.Enqueue(new(key.Scope, key.Id, listChanged));
    }

    private void DiscardIfNoTransaction(DbContext? context)
    {
        if (context?.Database.CurrentTransaction == null) Discard(context);
    }

    private void Discard(DbContext? context)
    {
        if (context != null) pending.Remove(context);
    }
}
