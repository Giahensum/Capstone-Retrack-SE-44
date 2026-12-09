using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.Services.Shared;

namespace Retrack.API.Repositories;

public sealed partial class DepotStockRepository(AppDbContext db) : IDepotStockRepository
{
    public Task<bool> IsActiveStaffAsync(Guid userId, Guid depotId) => db.DepotStaffs.AnyAsync(x =>
        x.DepotId == depotId && x.UserId == userId && x.IsActive && x.StaffType == "DEPOT_EMPLOYEE" &&
        x.User.IsActive && x.User.Role == "DEPOT_EMPLOYEE" && x.Depot.Owner.IsActive && x.Depot.Owner.Role == "DEPOT_OWNER");
    public Task<DepotStockReceipt?> FindReceiptAsync(Guid id) => db.DepotStockReceipts
        .Include(x => x.Lines).Include(x => x.Expenses).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id);
    public Task<PagedResult<DepotStockReceipt>> ListAsync(Guid depotId, DepotQuery query)
    {
        var source = db.DepotStockReceipts.AsNoTracking().Where(x => x.DepotId == depotId);
        if (!string.IsNullOrWhiteSpace(query.Status)) source = source.Where(x => x.Status == query.Status);
        if (!string.IsNullOrWhiteSpace(query.Search)) source = source.Where(x => x.Reference.Contains(query.Search));
        return PageAsync(source.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Include(x => x.Lines).Include(x => x.Expenses).AsSplitQuery(), query);
    }
    public void AddReceipt(DepotStockReceipt receipt) => db.DepotStockReceipts.Add(receipt);
    public Task<DepotStockReceipt?> ReloadReceiptAsync(Guid id)
    {
        // Đọc lại sau khi lấy khóa depot, tránh dùng entity cũ trước khi chờ giao dịch khác.
        foreach (var entry in db.ChangeTracker.Entries().Where(x =>
            x.Entity is DepotStockLine line && line.ReceiptId == id ||
            x.Entity is DepotStockExpense expense && expense.ReceiptId == id ||
            x.Entity is DepotStockReceipt receipt && receipt.Id == id).ToList())
            entry.State = EntityState.Detached;
        return FindReceiptAsync(id);
    }
    public void ReplaceLines(DepotStockReceipt receipt, List<DepotStockLine> lines)
    {
        db.DepotStockLines.RemoveRange(receipt.Lines);
        receipt.Lines = lines;
        db.DepotStockLines.AddRange(lines);
    }
    public void AddNotice(Notification notice) => db.Notifications.Add(notice);
    public Task<Guid> OwnerIdAsync(Guid depotId) => db.Depots.Where(x => x.Id == depotId).Select(x => x.OwnerId).SingleAsync();
    public Task<DepotBulkStockSource?> BulkSourceAsync(Guid agreementId) => db.LiquidationAgreements.AsNoTracking()
        .Where(x => x.Id == agreementId).Select(x => new DepotBulkStockSource(x.DepotId, x.Amount,
            x.PaymentConfirmedAt != null && x.OwnerCollectedAt != null && x.SellerHandedOverAt != null)).SingleOrDefaultAsync();
    public Task<List<DepotBulkCostItem>> BulkCostItemsAsync(Guid agreementId) => db.LiquidationAgreementItems.AsNoTracking()
        .Where(x=>x.AgreementId==agreementId).OrderBy(x=>x.Item.Position).ThenBy(x=>x.Id)
        .Select(x=>new DepotBulkCostItem(x.Id,x.Agreement.PricingBasis=="CONFIRMED_HANDOVER_QUANTITY"
            ? db.LiquidationHandoverLines.Where(l=>l.AgreementItemId==x.Id && l.Handover.AgreementId==agreementId &&
                l.Handover.Revision==x.Agreement.HandoverRevision && l.Handover.Status=="CONFIRMED")
                .Select(l=>(decimal?)l.Amount).SingleOrDefault()
            : x.Amount)).ToListAsync();
    public Task<bool> HasBulkReceiptAsync(Guid agreementId) => db.DepotStockReceipts.AnyAsync(x => x.BulkAgreementId == agreementId && x.Status != "VOIDED" && x.Status != "REJECTED");
    // Caller đã khóa Depot. Khóa phiên cùng thứ tự với Seller/Owner xác nhận thỏa thuận.
    public async Task<LiquidationAgreement?> LockBulkSourceAsync(Guid agreementId)
    {
        var lotId = await db.LiquidationAgreements.AsNoTracking().Where(x => x.Id == agreementId).Select(x => (Guid?)x.LotId).SingleOrDefaultAsync();
        if (lotId == null) return null;
        await db.LiquidationLots.FromSqlInterpolated($"SELECT * FROM liquidation_lots WHERE id = {lotId.Value} FOR UPDATE").LoadAsync();
        var tracked = db.ChangeTracker.Entries<LiquidationAgreement>().SingleOrDefault(x => x.Entity.Id == agreementId);
        if (tracked != null) await tracked.ReloadAsync();
        return await db.LiquidationAgreements.Include(x => x.Lot).SingleOrDefaultAsync(x => x.Id == agreementId);
    }
    public void ReplaceExpenses(DepotStockReceipt receipt, List<StockExpenseInput> expenses)
    {
        db.DepotStockExpenses.RemoveRange(receipt.Expenses);
        receipt.Expenses = expenses.Select(x => new DepotStockExpense {
            ReceiptId = receipt.Id, Category = x.Category, Description = x.Description.Trim(), Amount = x.Amount }).ToList();
        db.DepotStockExpenses.AddRange(receipt.Expenses);
    }
    public Task<PagedResult<ReusableStockDto>> ReusableAsync(Guid depotId, DepotQuery query)
    {
        var source = CostLines().Where(x => x.Line.Receipt.DepotId == depotId && x.Line.Receipt.Status == "POSTED" && x.Line.Kind == "REUSABLE");
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            source = source.Where(x => x.Line.Name.ToLower().Contains(search));
        }
        if (query.Status == "AVAILABLE") source = source.Where(x => x.Line.Quantity > (db.DepotReuseSales.Where(s => s.LineId == x.Line.Id).Sum(s => (decimal?)s.Quantity) ?? 0));
        if (query.Status == "SOLD_OUT") source = source.Where(x => x.Line.Quantity <= (db.DepotReuseSales.Where(s => s.LineId == x.Line.Id).Sum(s => (decimal?)s.Quantity) ?? 0));
        return PageAsync(source.OrderByDescending(x => x.Line.Receipt.ReceivedAt).ThenBy(x => x.Line.Id).Select(x =>
            new ReusableStockDto(x.Line.Id, x.Line.Name, x.Line.Unit, x.Line.ConditionNote, x.Line.Receipt.Reference, x.Line.Quantity,
                db.DepotReuseSales.Where(s => s.LineId == x.Line.Id).Sum(s => (decimal?)s.Quantity) ?? 0,
                x.Line.Quantity - (db.DepotReuseSales.Where(s => s.LineId == x.Line.Id).Sum(s => (decimal?)s.Quantity) ?? 0),
                x.Cost / x.Line.Quantity)), query);
    }
    public async Task<DepotStockLine?> FindLineAsync(Guid depotId, Guid lineId)
    {
        var line = await db.DepotStockLines.Include(x => x.Receipt).SingleOrDefaultAsync(x => x.Id == lineId && x.Receipt.DepotId == depotId);
        if (line != null)
        {
            await db.Entry(line).ReloadAsync();
            await db.Entry(line.Receipt).ReloadAsync();
        }
        return line;
    }
    public async Task<decimal> SoldAsync(Guid lineId) => await db.DepotReuseSales.Where(x => x.LineId == lineId)
        .SumAsync(x => (decimal?)x.Quantity) ?? 0;
    public Task<DepotReuseSale?> FindSaleAsync(Guid id) => db.DepotReuseSales.Include(x => x.Line).ThenInclude(x => x.Receipt).SingleOrDefaultAsync(x => x.Id == id);
    public void AddSale(DepotReuseSale sale) => db.DepotReuseSales.Add(sale);
    public Task<PagedResult<ReuseSaleDto>> SalesAsync(Guid depotId, DepotQuery query)
    {
        var source = db.DepotReuseSales.AsNoTracking().Where(x => x.Line.Receipt.DepotId == depotId);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            source = source.Where(x => x.Line.Name.ToLower().Contains(search) || x.Note.ToLower().Contains(search));
        }
        var rows = source.Select(x => new {
            Sale = x, EffectiveAmount = db.DepotCostReconciliations.Where(r => r.ReuseSaleId == x.Id).OrderByDescending(r => r.SequenceNo)
                .Select(r => r.CostAmount ?? r.UnitCost*x.Quantity).FirstOrDefault() ?? x.CostAmount ?? x.UnitCost*x.Quantity,
            Reconciled = db.DepotCostReconciliations.Any(r => r.ReuseSaleId == x.Id)
        });
        return PageAsync(rows.OrderByDescending(x => x.Sale.CreatedAt).ThenBy(x => x.Sale.Id).Select(x => new ReuseSaleDto(
            x.Sale.Id, x.Sale.LineId, x.Sale.Line.Name, x.Sale.Quantity, x.Sale.Quantity * x.Sale.UnitPrice, x.Sale.SellingCost,
            x.Sale.CostAmount ?? x.Sale.UnitCost * x.Sale.Quantity, x.Sale.Quantity * x.Sale.UnitPrice - x.Sale.SellingCost - x.EffectiveAmount,
            x.Sale.Note, x.Sale.CreatedAt, x.EffectiveAmount, x.Reconciled)), query);
    }

    private IQueryable<InventoryBatch> ActiveBatches(Guid depotId, string[] names) => db.InventoryBatches.Where(b =>
        b.DepotId == depotId && names.Contains(b.MaterialType) && b.Status != "CANCELLED" && b.Status != "RETURNED" &&
        (b.Status != "REJECTED" || b.FactoryReceivedAt != null || b.QualityCheck != null ||
            (b.TransportJob != null && (b.TransportJob.Status == "PICKED_UP" || b.TransportJob.Status == "DELIVERED"))));

    public async Task<List<DepotCostLayer>> AvailableLayersAsync(Guid depotId, string material)
    {
        var names = MaterialCatalog.Values(material);
        var layers = await db.PickupRequestItems.AsNoTracking().Where(x => x.PickupRequest.TargetDepotId == depotId &&
            x.PickupRequest.Status == "DONE" &&
            (x.PickupRequest.DispatchReviewReason == null || !x.PickupRequest.DispatchReviewReason.StartsWith("SHIFT_INTAKE_")) &&
            names.Contains(x.MaterialType))
            .Select(x => new DepotCostLayer(x.Id, "PICKUP", "Thu gom " + x.PickupRequestId, x.WeightKg,
                (decimal?)x.PricePerKg, x.PickupRequest.StockReceivedAt ?? x.PickupRequest.UpdatedAt, x.WeightKg,
                x.SubTotal == 0 && x.PricePerKg > 0 ? x.WeightKg*x.PricePerKg : x.SubTotal, 0, 0)).ToListAsync();
        layers.AddRange(await CostLines().Where(x => x.Line.Receipt.DepotId == depotId &&
            x.Line.Receipt.Status == "POSTED" && x.Line.Kind == "MATERIAL" && names.Contains(x.Line.MaterialType!))
            .Select(x => new DepotCostLayer(x.Line.Id, "RECEIPT", x.Line.Receipt.Reference, x.Line.Quantity,
                x.Cost / x.Line.Quantity, x.Line.Receipt.ReceivedAt, x.Line.Quantity, x.Cost, 0, 0)).ToListAsync());
        var active = ActiveBatches(depotId, names);
        var used = await db.DepotBatchCostSources.AsNoTracking().Where(x => active.Any(b => b.Id == x.BatchId))
            .Select(x => new { x.SourceId, x.SourceType, x.Quantity, Cost =
                db.DepotCostReconciliations.Where(r => r.BatchSourceId == x.Id).OrderByDescending(r => r.SequenceNo)
                    .Select(r => r.CostAmount ?? r.UnitCost * x.Quantity).FirstOrDefault() ?? x.CostAmount ?? x.UnitCost * x.Quantity })
            .ToListAsync();
        var usedBySource = used.GroupBy(x => (x.SourceType, x.SourceId)).ToDictionary(g => g.Key,
            g => (Quantity: g.Sum(x => x.Quantity), Cost: g.Sum(x => x.Cost ?? 0)));
        var legacy = await active.Where(b => !db.DepotBatchCostSources.Any(x => x.BatchId == b.Id))
            .SumAsync(b => (decimal?)b.DeclaredWeightKg) ?? 0;
        var result = new List<DepotCostLayer>();
        // Lô cũ chưa có snapshot vẫn chiếm lượng tồn; không cộng lại DONE thành một phiếu nhận mới.
        foreach (var layer in layers.OrderBy(x => x.ReceivedAt).ThenBy(x => x.Id))
        {
            var recorded = usedBySource.GetValueOrDefault((layer.SourceType, layer.Id));
            var left = Math.Max(0, layer.Quantity - recorded.Quantity);
            var legacyUsed = Math.Min(left, legacy);
            legacy -= legacyUsed;
            left -= legacyUsed;
            if (left > 0) result.Add(layer with { Quantity = left, UsedQuantity = layer.TotalQuantity - left,
                UsedCost = recorded.Cost + (layer.TotalCost ?? 0) * legacyUsed / layer.TotalQuantity });
        }
        return result;
    }
    public void AddAllocations(IEnumerable<DepotBatchCostSource> sources) => db.DepotBatchCostSources.AddRange(sources);
    public Task<InventoryBatch?> FindBatchAsync(Guid depotId, Guid batchId) => db.InventoryBatches
        .SingleOrDefaultAsync(x => x.Id == batchId && x.DepotId == depotId);
    public Task<List<BatchCostSourceDto>> BatchSourcesAsync(Guid batchId, DepotQuery? query = null) => ReadRowsAsync(db.DepotBatchCostSources.AsNoTracking()
        .Where(x => x.BatchId == batchId).OrderBy(x => x.SourceLabel).ThenBy(x => x.Id)
        .Select(x => new BatchCostSourceDto(x.SourceType, x.SourceLabel, x.Quantity, x.UnitCost,
            db.DepotCostReconciliations.Where(r => r.BatchSourceId == x.Id).OrderByDescending(r => r.SequenceNo).Select(r => r.UnitCost).FirstOrDefault(),
            db.DepotCostReconciliations.Any(r => r.BatchSourceId == x.Id), x.CostAmount ?? x.UnitCost * x.Quantity,
            db.DepotCostReconciliations.Where(r => r.BatchSourceId == x.Id).OrderByDescending(r => r.SequenceNo)
                .Select(r => r.CostAmount ?? r.UnitCost * x.Quantity).FirstOrDefault() ?? x.CostAmount ?? x.UnitCost * x.Quantity)), query);
    public Task<List<BatchExpenseDto>> BatchExpensesAsync(Guid batchId, DepotQuery? query = null) => ReadRowsAsync(
        db.Database.SqlQuery<BatchExpenseDto>($"""
            SELECT id AS "Id", description AS "Description", amount AS "Amount", created_at AS "CreatedAt"
            FROM depot_batch_expenses WHERE batch_id={batchId}
            UNION ALL
            SELECT id AS "Id", 'Cước thuê ngoài — ' || COALESCE(provider_order_id,id::text) AS "Description",
                   amount AS "Amount", updated_at AS "CreatedAt"
            FROM external_shipments WHERE batch_id={batchId} AND status='COMPLETED'
            """).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id), query);

    // Tính trên toàn lô, độc lập với trang nguồn và trang chi phí đang xem.
    public Task<BatchCostTotals> BatchCostTotalsAsync(Guid batchId) => db.Database.SqlQuery<BatchCostTotals>($"""
        WITH sources AS (
            SELECT s.quantity, COALESCE(s.cost_amount,s.quantity*s.unit_cost) AS original_amount,
                   CASE WHEN r.found THEN COALESCE(r.cost_amount,s.quantity*r.unit_cost)
                        ELSE COALESCE(s.cost_amount,s.quantity*s.unit_cost) END AS effective_amount,
                   r.found
            FROM depot_batch_cost_sources s
            LEFT JOIN LATERAL (
                SELECT unit_cost, cost_amount, TRUE AS found FROM depot_cost_reconciliations
                WHERE batch_source_id = s.id ORDER BY sequence_no DESC LIMIT 1
            ) r ON TRUE
            WHERE s.batch_id = {batchId}
        ), expenses AS (
            SELECT COUNT(*)::int AS count, COALESCE(SUM(amount), 0) AS amount
            FROM (SELECT amount FROM depot_batch_expenses WHERE batch_id = {batchId}
                  UNION ALL SELECT amount FROM external_shipments WHERE batch_id = {batchId} AND status = 'COMPLETED') recorded_expenses
        )
        SELECT COUNT(*)::int AS "SourceCount", COALESCE(SUM(quantity), 0) AS "Quantity",
               (COUNT(*) FILTER (WHERE original_amount IS NULL))::int AS "MissingOriginal",
               (COUNT(*) FILTER (WHERE effective_amount IS NULL))::int AS "MissingEffective",
               COALESCE(SUM(original_amount), 0) AS "OriginalCost",
               COALESCE(SUM(effective_amount), 0) AS "EffectiveCost",
               (SELECT count FROM expenses) AS "ExpenseCount",
               (SELECT amount FROM expenses) AS "SellingCosts",
               COALESCE(BOOL_OR(found), FALSE) AS "HasReconciliation"
        FROM sources
        """).SingleAsync();

    public async Task<BatchFreightDto> FreightAsync(Guid batchId)
    {
        var batch = await db.InventoryBatches.AsNoTracking().SingleAsync(x => x.Id == batchId);
        var estimated = await db.ShippingQuotes.AsNoTracking().Where(x => x.Id == batch.ShippingQuoteId).Select(x => (decimal?)x.EstimatedCost).SingleOrDefaultAsync();
        var internalId = FreightIdentity.InternalExpense(batchId);
        var recorded = await db.DepotBatchExpenses.AsNoTracking().Where(x => x.BatchId == batchId && x.Id == internalId).Select(x => (decimal?)x.Amount).SingleOrDefaultAsync();
        var external = await db.ExternalShipments.AsNoTracking().Where(x => x.BatchId == batchId && x.Status == "COMPLETED").Select(x => (decimal?)x.Amount).SumAsync();
        var hasExternal = await db.ExternalShipments.AnyAsync(x => x.BatchId == batchId && x.Status == "COMPLETED");
        return new(batch.ShippingMethod, estimated, batch.ShippingMethod == "EXTERNAL" ? external ?? 0 : recorded ?? 0,
            batch.ShippingMethod == "EXTERNAL" ? !hasExternal : estimated.HasValue && !recorded.HasValue, recorded.HasValue,
            batch.ShippingMethod == "INTERNAL" && batch.Status is not ("DRAFT" or "LISTED" or "MARKETPLACE" or "PENDING_APPROVAL" or "PENDING_FACTORY" or "TRANSPORT_READY" or "ACCEPTED" or "READY_FOR_PICKUP" or "CANCELLED"));
    }
    private static Task<List<T>> ReadRowsAsync<T>(IQueryable<T> source, DepotQuery? query)
    {
        if (query is null) return source.ToListAsync();
        var offset = (long)(query.Page - 1) * query.PageSize;
        return offset > int.MaxValue ? Task.FromResult(new List<T>())
            : source.Skip((int)offset).Take(query.PageSize).ToListAsync();
    }
    public Task<DepotBatchExpense?> FindExpenseAsync(Guid id) => db.DepotBatchExpenses.SingleOrDefaultAsync(x => x.Id == id);
    public void AddExpense(DepotBatchExpense expense) => db.DepotBatchExpenses.Add(expense);
    private static async Task<PagedResult<T>> PageAsync<T>(IQueryable<T> source, DepotQuery query)
    {
        var total = await source.CountAsync();
        var offset = (long)(query.Page - 1) * query.PageSize;
        return new() { Page = query.Page, PageSize = query.PageSize, TotalCount = total,
            Items = offset > int.MaxValue ? [] : await source.Skip((int)offset).Take(query.PageSize).ToListAsync() };
    }

    public async Task<int> MarkShiftHandoverPickupsAsync(Guid depotId, Guid receiptId, string newStatusPrefix)
    {
        var draftedMarker = $"SHIFT_INTAKE_DRAFTED:{receiptId:N}";
        var nextMarker = $"{newStatusPrefix}:{receiptId:N}";
        var pickups = await db.PickupRequests
            .Where(p => p.TargetDepotId == depotId && p.DispatchReviewReason == draftedMarker)
            .ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var pickup in pickups)
        {
            pickup.DispatchReviewReason = nextMarker;
            pickup.UpdatedAt = now;
        }
        return pickups.Count;
    }
}
