using System.ComponentModel.DataAnnotations;

namespace Retrack.API.DTOs.Depot;

public record StockCostPreviewInput(decimal PurchaseCost, List<StockLineInput> Lines, List<StockExpenseInput> Expenses, Guid? BulkAgreementId = null, string? SourceRevision = null);
public record StockCostPreviewLine(string Name, string Unit, decimal Quantity, decimal ReferencePrice,
    decimal ReferenceValue, decimal SharePercent, decimal SharedCost, decimal DirectCost, decimal AllocatedCost, decimal UnitCost) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("unitCost",UnitCost),("allocatedCost",AllocatedCost),("sharedCost",SharedCost),("referenceValue",ReferenceValue)); }
public record StockCostPreviewDto(decimal PurchaseCost, decimal CommonCost, decimal DirectCost, decimal TotalCost,
    decimal ReferenceTotal, List<StockCostPreviewLine> Lines, string? AllocationMode = null) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("purchaseCost",PurchaseCost),("commonCost",CommonCost),("directCost",DirectCost),("totalCost",TotalCost),("referenceTotal",ReferenceTotal)); }

public class CreateStockReceiptDto
{
    public Guid OperationId { get; set; }
    public Guid? BulkAgreementId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    [StringLength(512)] public string? SourceRevision { get; set; }
    [Required, StringLength(40)] public string SourceType { get; set; } = "EXTERNAL_PURCHASE";
    [Required, StringLength(255)] public string Reference { get; set; } = "";
    public DateTime ReceivedAt { get; set; }
    public decimal PurchaseCost { get; set; }
    public bool CostsConfirmed { get; set; }
    public List<StockLineInput> Lines { get; set; } = [];
    public List<StockExpenseInput> Expenses { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PostImmediately { get; set; }
    // Owner xác nhận nhận đủ lô và ghi kho trong cùng giao dịch; consumer cũ mặc định false.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ConfirmBulkReceived { get; set; }
}
public class StockLineInput
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Guid? AgreementItemId { get; set; }
    public string Kind { get; set; } = "MATERIAL";
    public string? MaterialType { get; set; }
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "kg";
    public decimal Quantity { get; set; }
    public decimal ReferencePrice { get; set; }
    public decimal DirectCost { get; set; }
    public string? ConditionNote { get; set; }
}
public record StockExpenseInput(string Category, string Description, decimal Amount);
public record StockLineDto(Guid Id, string Kind, string? MaterialType, string Name, string Unit,
    decimal Quantity, decimal ReferencePrice, decimal DirectCost, decimal? AllocatedCost, string? ConditionNote, Guid? AgreementItemId = null) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("allocatedCost",AllocatedCost),("unitCost",Quantity>0 ? AllocatedCost/Quantity : null)); }
public record StockReceiptDto(Guid Id, string SourceType, string Reference, string Status, DateTime ReceivedAt,
    decimal PurchaseCost, bool CostsConfirmed, decimal TotalCost, string? ReviewNote,
    List<StockLineDto> Lines, List<StockExpenseInput> Expenses, Guid? BulkAgreementId = null, string Revision = "", string? SourceRevision = null) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("purchaseCost",PurchaseCost),("totalCost",TotalCost)); }
public class UpdateStockReceiptDto
{
    [Required, StringLength(64, MinimumLength = 64)] public string ExpectedRevision { get; set; } = "";
    [Required, StringLength(255)] public string Reference { get; set; } = "";
    public decimal PurchaseCost { get; set; }
    public bool CostsConfirmed { get; set; }
    [StringLength(512)] public string? SourceRevision { get; set; }
    public List<StockLineInput> Lines { get; set; } = [];
    public List<StockExpenseInput> Expenses { get; set; } = [];
}
public record ReviewStockReceiptDto([Required, StringLength(1000)] string Reason);
public record StockLineCostInput(Guid Id, decimal ReferencePrice, decimal DirectCost);
public record UpdateStockCostsDto(decimal PurchaseCost, bool CostsConfirmed, List<StockLineCostInput> Lines,
    List<StockExpenseInput> Expenses);
public record ReusableStockDto(Guid Id, string Name, string Unit, string? ConditionNote, string Source,
    decimal ReceivedQuantity, decimal SoldQuantity, decimal AvailableQuantity, decimal? UnitCost) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("unitCost",UnitCost)); }
public record CreateReuseSaleDto(Guid OperationId, decimal Quantity, decimal UnitPrice, decimal SellingCost,
    [Required, StringLength(1000)] string Note);
public record ReuseSaleDto(Guid Id, Guid LineId, string Name, decimal Quantity, decimal Revenue, decimal SellingCost,
    decimal? CostOfGoods, decimal? PretaxDifference, string Note, DateTime CreatedAt, decimal? AdjustedCostOfGoods = null, bool HasReconciliation = false) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("revenue",Revenue),("sellingCost",SellingCost),("costOfGoods",CostOfGoods),("adjustedCostOfGoods",AdjustedCostOfGoods),("pretaxDifference",PretaxDifference)); }
public record BatchCostSourceDto(string SourceType, string SourceLabel, decimal Quantity, decimal? UnitCost,
    decimal? EffectiveUnitCost = null, bool HasReconciliation = false, decimal? CostAmount = null, decimal? EffectiveCostAmount = null) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("unitCost",UnitCost),("effectiveUnitCost",EffectiveUnitCost),("costAmount",CostAmount),("effectiveCostAmount",EffectiveCostAmount)); }
public record CreateBatchExpenseDto(Guid OperationId, [Required, StringLength(255)] string Description, decimal Amount, string Source = "OTHER");
public record BatchExpenseDto(Guid Id, string Description, decimal Amount, DateTime CreatedAt);
public record BatchCostDto(List<BatchCostSourceDto> Sources, List<BatchExpenseDto> Expenses, bool HasCompleteCost,
    decimal? CostOfGoods, decimal SellingCosts, decimal? Revenue,
    decimal? PretaxDifference, bool IsSettled, string Note, bool NeedsCostReconciliation = false, decimal? AdjustedCostOfGoods = null,
    int SourceCount = 0, int ExpenseCount = 0, bool HasReconciliation = false,
    decimal? OutputVat = null, decimal? SettlementAmount = null, BatchFreightDto? Freight = null, decimal? TotalCostPerKg = null) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("costOfGoods",CostOfGoods),("adjustedCostOfGoods",AdjustedCostOfGoods),("sellingCosts",SellingCosts),("revenue",Revenue),("pretaxDifference",PretaxDifference),("totalCostPerKg",TotalCostPerKg)); }

public record CreateStockAdjustmentDto(Guid OperationId, Guid LineId, string Kind, decimal Amount, string Reason);
public record StockAdjustmentDto(Guid Id, Guid LineId, string LineName, string Kind, decimal Amount, string Reason, Guid CreatedBy, DateTime CreatedAt);
public record StockLineCostBalanceDto(Guid LineId, string Name, decimal Quantity, decimal? OriginalCost, decimal? EffectiveCost) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("originalCost",OriginalCost),("effectiveCost",EffectiveCost),("unitCost",Quantity>0 ? EffectiveCost/Quantity : null)); }

public record BatchFreightDto(string Method, decimal? EstimatedCost, decimal RecordedCost, bool IsPending, bool InternalConfirmed, bool CanConfirm);
