using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;

namespace Retrack.API.Repositories.Interfaces;

public record DepotCostLayer(Guid Id, string SourceType, string Label, decimal Quantity, decimal? UnitCost, DateTime ReceivedAt);
public record DepotBulkCostItem(Guid Id, decimal? Amount);
public record DepotBulkStockSource(Guid DepotId, decimal Amount, bool Ready);
public record BatchCostTotals(int SourceCount, decimal Quantity, int MissingOriginal, int MissingEffective,
    decimal OriginalCost, decimal EffectiveCost, int ExpenseCount, decimal SellingCosts, bool HasReconciliation);
public interface IDepotStockRepository
{
    Task<bool> IsActiveStaffAsync(Guid userId, Guid depotId);
    Task<DepotStockReceipt?> FindReceiptAsync(Guid id);
    Task<DepotStockReceipt?> ReloadReceiptAsync(Guid id);
    void ReplaceLines(DepotStockReceipt receipt, List<DepotStockLine> lines);
    Task<PagedResult<DepotStockReceipt>> ListAsync(Guid depotId, DepotQuery query);
    void AddReceipt(DepotStockReceipt receipt);
    void AddNotice(Notification notice);
    Task<Guid> OwnerIdAsync(Guid depotId);
    Task<DepotBulkStockSource?> BulkSourceAsync(Guid agreementId);
    Task<LiquidationAgreement?> LockBulkSourceAsync(Guid agreementId);
    Task<bool> HasBulkReceiptAsync(Guid agreementId);
    Task<List<DepotBulkCostItem>> BulkCostItemsAsync(Guid agreementId);
    void ReplaceExpenses(DepotStockReceipt receipt, List<StockExpenseInput> expenses);
    Task<PagedResult<ReusableStockDto>> ReusableAsync(Guid depotId, DepotQuery query);
    Task<DepotStockLine?> FindLineAsync(Guid depotId, Guid lineId);
    Task<decimal> SoldAsync(Guid lineId);
    Task<DepotReuseSale?> FindSaleAsync(Guid id);
    void AddSale(DepotReuseSale sale);
    Task<PagedResult<ReuseSaleDto>> SalesAsync(Guid depotId, DepotQuery query);
    Task<List<DepotCostLayer>> AvailableLayersAsync(Guid depotId, string material);
    void AddAllocations(IEnumerable<DepotBatchCostSource> sources);
    Task<InventoryBatch?> FindBatchAsync(Guid depotId, Guid batchId);
    Task<List<BatchCostSourceDto>> BatchSourcesAsync(Guid batchId, DepotQuery? query = null);
    Task<List<BatchExpenseDto>> BatchExpensesAsync(Guid batchId, DepotQuery? query = null);
    Task<BatchCostTotals> BatchCostTotalsAsync(Guid batchId);
    Task<BatchFreightDto> FreightAsync(Guid batchId);
    Task<DepotBatchExpense?> FindExpenseAsync(Guid id);
    void AddExpense(DepotBatchExpense expense);
    Task<decimal?> CurrentLineCostAsync(Guid lineId);
    Task<DepotStockCostAdjustment?> FindAdjustmentAsync(Guid id);
    void AddAdjustment(DepotStockCostAdjustment adjustment);
    Task<PagedResult<StockAdjustmentDto>> AdjustmentsAsync(Guid receiptId, DepotQuery query);
    Task<bool> HasLateCostsAsync(Guid batchId);
    Task<List<StockLineCostBalanceDto>> CurrentReceiptCostsAsync(Guid receiptId);
    Task ForwardCostAsync(Guid lineId, Guid adjustmentId, decimal? unitCost);
}
