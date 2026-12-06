namespace Retrack.API.DTOs.Depot;

public record BatchSalePreviewInput(string MaterialType, decimal WeightKg, decimal? PricePerKg, decimal SellingCost = 0);
public record BatchSalePreviewDto(decimal WeightKg, bool HasCompleteCost, decimal? CostOfGoods, decimal SellingCost,
    decimal? Revenue, decimal? EstimatedDifference, decimal? BreakEvenPricePerKg, int SourceCount)
{ [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("costOfGoods",CostOfGoods),("sellingCost",SellingCost),
    ("revenue",Revenue),("estimatedDifference",EstimatedDifference),("breakEvenPricePerKg",BreakEvenPricePerKg)); }
public record BatchPriceEstimateInput(decimal FeePercent, decimal MarginPercent);
public record BatchPriceEstimateDto(decimal? SuggestedPricePerKg)
{ [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("suggestedPricePerKg",SuggestedPricePerKg)); }
public record ReuseSalePreviewInput(decimal Quantity, decimal UnitPrice, decimal SellingCost);
public record ReuseSalePreviewDto(decimal? CostOfGoods, decimal Revenue, decimal? Difference)
{ [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("costOfGoods",CostOfGoods),("revenue",Revenue),("difference",Difference)); }
