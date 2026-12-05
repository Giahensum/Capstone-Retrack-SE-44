namespace Retrack.API.DTOs
{
    // ===== ADMIN: GIÁM SÁT ĐƠN HÀNG VÀ GIAO DỊCH (chỉ đọc) =====

    // from/to là ngày theo giờ Việt Nam, tính cả hai đầu, áp lên thời điểm tạo.
    public class AdminOrderQuery
    {
        public string? Status { get; set; }
        public DateOnly? From { get; set; }
        public DateOnly? To { get; set; }
        public string? Search { get; set; }
        public bool StuckOnly { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }

    // Cờ "bị kẹt hoặc quá hạn" do máy chủ tính theo OrderOversightRules; client không tự suy ra.
    public abstract record AdminOrderRowDto
    {
        public bool IsStuck => StuckCode != null;
        public string? StuckCode { get; init; }
        public string? StuckReason { get; init; }
    }

    public sealed record AdminStatusCountDto(string Status, int Count);
    public sealed record AdminOrderSummaryDto(int Total, int Stuck, IReadOnlyList<AdminStatusCountDto> ByStatus);

    public sealed record AdminPartyDto(string Role, string Name, string? ContactName, string? Phone, string? Address);

    public sealed record AdminTimelineEntryDto(DateTime At, string Code, string Label, string? ActorName,
        string? FromStatus = null, string? ToStatus = null, string? Note = null, bool HasImage = false);

    public sealed record AdminRecordedPaymentDto(decimal? Amount, DateTime RecordedAt);

    // ── Đơn thu gom ──
    public sealed record AdminPickupRowDto(Guid Id, string Status, DateTime CreatedAt, DateTime UpdatedAt,
        string SellerName, string? DepotName, string? CollectorName, DateOnly? CollectionDate, decimal GrossAmount) : AdminOrderRowDto;

    public sealed record AdminPickupLineDto(string MaterialType, decimal WeightKg, decimal PricePerKg, decimal SubTotal);

    public sealed record AdminPickupDetailDto(AdminPickupRowDto Summary, IReadOnlyList<AdminPartyDto> Parties,
        string Address, string? Description, DateTime? PreferredDatetime, DateTime? PreferredEndDatetime,
        bool RequiresOwnerReview, string? DispatchReviewReason, DateTime? StockReceivedAt,
        string? PaymentMethod, string? PaymentReference, bool HasPaymentProof, AdminRecordedPaymentDto? RecordedPayment,
        IReadOnlyList<AdminPickupLineDto> Items, IReadOnlyList<AdminTimelineEntryDto> Timeline);

    // ── Lô và đơn xuất kho ──
    public sealed record AdminBatchRowDto(Guid Id, string? Code, string Status, DateTime CreatedAt, DateTime UpdatedAt,
        string MaterialType, decimal DeclaredWeightKg, decimal? ActualWeightKg, string DepotName, string? FactoryName,
        string ShippingMethod, decimal? GrossAmount) : AdminOrderRowDto;

    public sealed record AdminBatchQualityDto(bool IsAccepted, string Grade, decimal ActualWeightKg, decimal? PurityPercent,
        decimal? MoisturePercent, decimal? ContaminationPercent, string? Note, DateTime CreatedAt);

    public sealed record AdminBatchDetailDto(AdminBatchRowDto Summary, IReadOnlyList<AdminPartyDto> Parties,
        string? Description, string? RejectionReason, decimal? AgreedPricePerKg, decimal? VatAmount, decimal? InvoiceTotalAmount,
        int SettlementRevision, string? SettlementDecisionReason,
        DateTime? FactoryReceivedAt, DateTime? FactoryDecidedAt, DateTime? SettlementProposedAt, DateTime? SettlementApprovedAt,
        DateTime? DepotPaymentConfirmedAt,
        string? PaymentMethod, string? PaymentReference, bool HasPaymentProof, AdminRecordedPaymentDto? RecordedPayment,
        AdminBatchQualityDto? Quality, Guid? TransportJobId, string? TransportStatus,
        IReadOnlyList<AdminTimelineEntryDto> Timeline);

    // ── Chuyến vận chuyển ──
    public sealed record AdminTransportRowDto(Guid Id, string Status, DateTime CreatedAt, DateTime UpdatedAt,
        Guid BatchId, string? BatchCode, string BatchStatus, string MaterialType, decimal DeclaredWeightKg,
        string DepotName, string? FactoryName, string? DriverName, string ShippingMethod, string? CarrierStatus) : AdminOrderRowDto;

    public sealed record AdminCarrierDto(string Provider, string Status, string? ProviderOrderId, decimal Amount,
        string? LastError, DateTime UpdatedAt);

    public sealed record AdminTransportDetailDto(AdminTransportRowDto Summary, IReadOnlyList<AdminPartyDto> Parties,
        DateTime? FactoryReceivedAt, bool HasPickupPhoto, bool HasDeliveryPhoto, AdminCarrierDto? Carrier,
        IReadOnlyList<AdminTimelineEntryDto> Timeline);

    // ── Phiên đấu giá thanh lý nhiều hạng mục (V2) ──
    public sealed record AdminLiquidationRowDto(Guid Id, string Title, string Status, DateTime CreatedAt,
        string SellerName, string PublicArea, int ItemCount, int BidCount, int AgreementCount, int OpenDisputeCount,
        decimal AgreementAmount, DateTime BiddingStart, DateTime BiddingEnd, DateTime CollectionDeadline) : AdminOrderRowDto;

    public sealed record AdminLiquidationItemDto(Guid Id, string Name, string Unit, decimal Quantity,
        decimal StartingUnitPrice, decimal? HighestUnitPrice, int BidCount, string Status);

    public sealed record AdminLiquidationAgreementDto(Guid Id, string DepotName, string BuyerName, string? BuyerPhone,
        decimal Amount, string Stage, DateTime CreatedAt, DateTime? PaymentReportedAt, DateTime? PaymentConfirmedAt,
        DateTime? SellerHandedOverAt, DateTime? OwnerCollectedAt, DateTime? AbandonReportedAt, string? Resolution,
        string? EsignStatus);

    public sealed record AdminLiquidationDetailDto(AdminLiquidationRowDto Summary, IReadOnlyList<AdminPartyDto> Parties,
        string? CancelReason, DateTime SurveyStart, DateTime SurveyEnd, DateTime? ClosedAt, int ExtensionCount,
        IReadOnlyList<AdminLiquidationItemDto> Items, IReadOnlyList<AdminLiquidationAgreementDto> Agreements,
        IReadOnlyList<AdminTimelineEntryDto> Timeline);
}
