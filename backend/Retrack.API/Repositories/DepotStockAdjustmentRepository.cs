using Microsoft.EntityFrameworkCore;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories.Interfaces;
namespace Retrack.API.Repositories;

public sealed partial class DepotStockRepository
{
    public async Task<List<DepotCostTarget>> CostTargetsAsync(Guid lineId)
    {
        var line = await db.DepotStockLines.Include(x => x.Receipt).SingleAsync(x => x.Id == lineId);
        var active = ActiveBatches(line.Receipt.DepotId, Services.Shared.MaterialCatalog.Values(line.MaterialType ?? ""));
        var targets = await db.DepotBatchCostSources.Where(x => x.SourceType == "RECEIPT" && x.SourceId == lineId)
            .Select(x => new DepotCostTarget(x.Id,false,x.Quantity,active.Any(b => b.Id == x.BatchId),x.Batch.CreatedAt)).ToListAsync();
        targets.AddRange(await db.DepotReuseSales.Where(x => x.LineId == lineId)
            .Select(x => new DepotCostTarget(x.Id,true,x.Quantity,true,x.CreatedAt)).ToListAsync());
        return targets;
    }
    public void AddReconciliations(IEnumerable<DepotCostReconciliation> rows) => db.DepotCostReconciliations.AddRange(rows);
    public async Task<DepotReuseCostUsage> ReuseCostUsageAsync(Guid lineId)
    {
        var rows = await db.DepotReuseSales.Where(x => x.LineId == lineId).Select(x => new {
            x.Quantity, Cost = db.DepotCostReconciliations.Where(r => r.ReuseSaleId == x.Id).OrderByDescending(r => r.SequenceNo)
                .Select(r => r.CostAmount ?? r.UnitCost * x.Quantity).FirstOrDefault() ?? x.CostAmount ?? x.UnitCost*x.Quantity }).ToListAsync();
        return new(rows.Sum(x => x.Quantity),rows.Sum(x => x.Cost ?? 0));
    }
    private sealed class CostedLine { public DepotStockLine Line { get; set; } = null!; public decimal? Cost { get; set; } }
    private IQueryable<CostedLine> CostLines() => db.DepotStockLines.AsNoTracking().Select(x => new CostedLine {
        Line = x,
        Cost = (x.AllocatedCost ?? db.DepotStockCostAdjustments.Where(a => a.LineId == x.Id && a.Kind == "CONFIRM_BASE_COST").Select(a => (decimal?)a.Amount).FirstOrDefault())
            + (db.DepotStockCostAdjustments.Where(a => a.LineId == x.Id && a.Kind == "ADDITIONAL_COST").Sum(a => (decimal?)a.Amount) ?? 0)
    });
    public Task<decimal?> CurrentLineCostAsync(Guid id) => CostLines().Where(x => x.Line.Id == id).Select(x => x.Cost).SingleOrDefaultAsync();
    public Task<List<StockLineCostBalanceDto>> CurrentReceiptCostsAsync(Guid id) => CostLines().Where(x => x.Line.ReceiptId == id).OrderBy(x => x.Line.Position)
        .Select(x => new StockLineCostBalanceDto(x.Line.Id, x.Line.Name, x.Line.Quantity, x.Line.AllocatedCost, x.Cost)).ToListAsync();
    public Task<DepotStockCostAdjustment?> FindAdjustmentAsync(Guid id) => db.DepotStockCostAdjustments.Include(x => x.Line).ThenInclude(x => x.Receipt).SingleOrDefaultAsync(x => x.Id == id);
    public void AddAdjustment(DepotStockCostAdjustment row) => db.DepotStockCostAdjustments.Add(row);
    public Task<PagedResult<StockAdjustmentDto>> AdjustmentsAsync(Guid id, DepotQuery query) => PageAsync(db.DepotStockCostAdjustments.AsNoTracking()
        .Where(x => x.Line.ReceiptId == id).OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
        .Select(x => new StockAdjustmentDto(x.Id, x.LineId, x.Line.Name, x.Kind, x.Amount, x.Reason, x.CreatedBy, x.CreatedAt)), query);
    public Task<bool> HasLateCostsAsync(Guid id) => db.DepotBatchCostSources.AnyAsync(s => s.BatchId == id && s.SourceType == "RECEIPT" &&
        db.DepotStockCostAdjustments.Any(a => a.LineId == s.SourceId && a.CreatedAt > s.Batch.CreatedAt &&
            !db.DepotCostReconciliations.Any(r => r.AdjustmentId == a.Id && r.BatchSourceId == s.Id)));
}
