using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Retrack.API.Models;

namespace Retrack.API.Services.Realtime;

/// <summary>
/// Bắt mọi thay đổi của đấu giá thanh lý ở một chỗ (request, worker đóng phiên, webhook ký hợp đồng) và chỉ phát tín hiệu
/// SAU KHI dữ liệu đã commit, để giao diện tải lại không đọc phải dữ liệu cũ. Rollback thì không phát.
/// </summary>
public sealed class LiquidationChangeInterceptor(ILiquidationSignalQueue queue) : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private readonly ConditionalWeakTable<DbContext, Dictionary<Guid, bool>> pending = new();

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
            var (lotId, listChanged) = Describe(entry);
            if (lotId == null || lotId == Guid.Empty) continue;
            var changes = pending.GetOrCreateValue(context);
            changes[lotId.Value] = listChanged || changes.GetValueOrDefault(lotId.Value);
        }
    }

    private static (Guid? LotId, bool ListChanged) Describe(EntityEntry entry) => entry.Entity switch
    {
        LiquidationLot lot => (lot.Id, entry.State == EntityState.Added || entry.State == EntityState.Modified && entry.Property(nameof(LiquidationLot.Status)).IsModified),
        LiquidationItem item => (item.LotId, false),
        LiquidationItemBid bid => (bid.LotId, false),
        LiquidationParticipation participation => (participation.LotId, false),
        LiquidationParticipationItem line => (line.Participation?.LotId, false),
        LiquidationAgreement agreement => (agreement.LotId, false),
        LiquidationHandover handover => (handover.Agreement?.LotId, false),
        _ => (null, false),
    };

    private void FlushIfCommitted(DbContext? context)
    {
        if (context?.Database.CurrentTransaction == null) Flush(context);
    }

    private void Flush(DbContext? context)
    {
        if (context == null || !pending.TryGetValue(context, out var changes)) return;
        pending.Remove(context);
        foreach (var (lotId, listChanged) in changes) queue.Enqueue(new(lotId, listChanged));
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
