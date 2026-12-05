namespace Retrack.API.DTOs.Factory;

public sealed record OrderResponse
{
    public required Guid Id { get; init; }
    public required Guid BatchId { get; init; }
    public required string BatchCode { get; init; }
    public required string MaterialType { get; init; }
    public required decimal EstimatedWeightKg { get; init; }
    public required decimal? ActualWeightKg { get; init; }
    public required Guid DepotId { get; init; }
    public required string DepotName { get; init; }
    public required string DepotAddress { get; init; }
    public required string? DepotPhone { get; init; }
    public OrderDepotBankResponse? DepotBank { get; init; }
    public int? PaymentAccountRevision { get; init; }
    public string? PaymentAccountNote { get; init; }
    public required decimal AgreedPrice { get; init; }
    public required decimal? TotalAmount { get; init; }
    public required string? VatTreatment { get; init; }
    public required decimal? VatPercentage { get; init; }
    public required decimal? VatAmount { get; init; }
    public required decimal? InvoiceTotalAmount { get; init; }
    public required bool PriceIncludesVat { get; init; }
    public required DateOnly? InvoiceDate { get; init; }
    public required string? SellerTaxCode { get; init; }
    public required string? VatLegalBasis { get; init; }
    public required string Status { get; init; }
    public required DateTime? ReceivedAt { get; init; }
    public required DateTime? DecidedAt { get; init; }
    public required string? RejectionReason { get; init; }
    public required DateTime? SettledAt { get; init; }
    public required decimal? NetPayableAmount { get; init; }
    public required string? PaymentReference { get; init; }
    public string? PaymentProofUrl { get; init; }
    public string? PaymentMethod { get; init; }
    public DateTime? DepotPaymentConfirmedAt { get; init; }
    public int SettlementWorkflowVersion { get; init; }
    public int SettlementRevision { get; init; }
    public DateTime? SettlementProposedAt { get; init; }
    public DateTime? SettlementApprovedAt { get; init; }
    public string? SettlementDecisionReason { get; init; }
    public Retrack.API.DTOs.Depot.BatchReturnDto? Return { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required OrderTransportResponse? Transport { get; init; }
    public required OrderWeightVerificationResponse? WeightVerification { get; init; }
    public required OrderWeightTicketResponse? WeightTicket { get; init; }
    public required OrderInvoiceResponse? Invoice { get; init; }
}

public sealed record OrderDepotBankResponse(string BankName, string AccountNumber, string AccountName, string Source = "VERIFIED_PROFILE");
