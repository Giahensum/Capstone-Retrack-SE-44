namespace Retrack.API.DTOs.Depot;

public record CostChannelDto(string Channel, int TransactionCount, int IncompleteCount,
    decimal? GrossRevenue, decimal? NetRevenue,
    decimal KnownCostOfGoods, decimal SellingCosts, decimal? PretaxDifference,
    decimal OutputVat = 0, decimal? SettlementAmount = null, decimal? DeterminedDifference = null) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("grossRevenue",GrossRevenue),("netRevenue",NetRevenue),("knownCostOfGoods",KnownCostOfGoods),("sellingCosts",SellingCosts),("pretaxDifference",PretaxDifference),("outputVat",OutputVat),("settlementAmount",SettlementAmount),("determinedDifference",DeterminedDifference)); }
public record CostReportDto(int TransactionCount, int IncompleteCount, decimal? GrossRevenue,
    decimal? NetRevenue, decimal KnownCostOfGoods, decimal SellingCosts,
    decimal? PretaxDifference, List<CostChannelDto> Channels, string Note,
    decimal OutputVat = 0, decimal? SettlementAmount = null, decimal? DeterminedDifference = null) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("grossRevenue",GrossRevenue),("netRevenue",NetRevenue),("knownCostOfGoods",KnownCostOfGoods),("sellingCosts",SellingCosts),("pretaxDifference",PretaxDifference),("outputVat",OutputVat),("settlementAmount",SettlementAmount),("determinedDifference",DeterminedDifference)); }

public record CostTransactionDto(Guid Id, string Channel, string Label, DateTime Date, decimal Quantity, string Unit, Guid? BatchId, Guid? ReceiptId, decimal? NetRevenue, decimal? CostOfGoods, decimal SellingCosts, decimal? PretaxDifference, bool NeedsReconciliation) { [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Dictionary<string,string?> Amounts => ExactAmounts.From(("netRevenue",NetRevenue),("costOfGoods",CostOfGoods),("sellingCosts",SellingCosts),("pretaxDifference",PretaxDifference)); }
