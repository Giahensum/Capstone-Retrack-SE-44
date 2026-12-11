using System.ComponentModel.DataAnnotations;
using Retrack.API.Models.Enums;

namespace Retrack.API.DTOs.Factory;

public class PageQuery
{
    [Range(1, int.MaxValue)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;
    [EnumDataType(typeof(MaterialType))] public MaterialType? Material { get; set; }
    [RegularExpression("^(PENDING|APPROVED|DECLINED|BLOCKED)$")] public string? PartnerStatus { get; set; }
}

public class MarketQuery : PageQuery
{
    [StringLength(200)] public string? Search { get; set; }
    [Range(0, 1000000000)] public decimal? MinWeightKg { get; set; }
    [Range(0, 1000000000)] public decimal? MaxWeightKg { get; set; }
    [Range(0, 20040)] public double? MaxDistanceKm { get; set; }
    public bool DirectOnly { get; set; }
}

public class OrderQuery : PageQuery
{
    [EnumDataType(typeof(BatchStatus))] public BatchStatus? Status { get; set; }
    [RegularExpression("^(orders|qc|settlements)$")] public string? Stage { get; set; }
    [RegularExpression("^(PENDING_APPROVAL|ACCEPTED|IN_TRANSIT|DELIVERED|RECEIVED|WEIGHED|VERIFIED|SETTLEMENT_PENDING|SETTLEMENT_DISPUTED|SETTLEMENT_ACCEPTED|SETTLEMENT_RECORDED|PAYMENT_REPORTED|PAID|REJECTED|NEGOTIATING|RETURN_REQUESTED|RETURNING|RETURNED|QC_REJECTED_HISTORY)$")] public string? DisplayStatus { get; set; }
    [StringLength(200)] public string? Search { get; set; }
}

public class ProfileRequest
{
    [Required, StringLength(200)] public string CompanyName { get; set; } = "";
    [StringLength(50)] public string? TaxCode { get; set; }
    [StringLength(1000000)] public string? BusinessLicenseUrl { get; set; }
    [StringLength(1000000)] public string? EnvironmentalLicenseUrl { get; set; }
    [Required, StringLength(500)] public string Address { get; set; } = "";
    [Range(1, 99)] public int? ProvinceCode { get; set; }
    [StringLength(200)] public string? IndustrialZone { get; set; }
    [Phone, StringLength(30)] public string? ContactPhone { get; set; }
    [Range(-90, 90)] public decimal? Latitude { get; set; }
    [Range(-180, 180)] public decimal? Longitude { get; set; }
    [Range(0.01, 1000000000)] public decimal CapacityKgPerMonth { get; set; }
    [Range(0, 100)] public decimal MinimumPurityPercent { get; set; }
    [Required, MinLength(1), MaxLength(11)] public MaterialType[] AcceptedMaterials { get; set; } = [];
}

public class DemandRequest
{
    [EnumDataType(typeof(MaterialType))] public MaterialType MaterialType { get; set; }
    [Range(0.01, 1000000000)] public decimal QuantityKg { get; set; }
    [Range(0, 1000000000)] public decimal? MinPricePerKg { get; set; }
    [Range(0, 1000000000)] public decimal? MaxPricePerKg { get; set; }
    public DateTime? Deadline { get; set; }
    public bool IsActive { get; set; } = true;
    [StringLength(2000)] public string? Note { get; set; }
}

public class WeighRequest
{
    [Range(0.001, 1000000000)] public decimal GrossWeightKg { get; set; }
    [Range(0, 1000000000)] public decimal TareWeightKg { get; set; }
    [StringLength(100)] public string? TicketNumber { get; set; }
    [StringLength(1000000)] public string? TicketImageUrl { get; set; }
    [StringLength(2000)] public string? Note { get; set; }
}

public class QualityRequest
{
    public bool Accept { get; set; }
    [Range(0, 100)] public decimal PurityPercent { get; set; }
    [Range(0, 100)] public decimal MoisturePercent { get; set; }
    [Range(0, 100)] public decimal ContaminationPercent { get; set; }
    /// <summary>Không còn dùng: phẩm cấp do server tự tính từ độ tinh khiết và tạp chất (giữ để client cũ không lỗi).</summary>
    [RegularExpression("^([ABC])?$")] public string? Grade { get; set; }
    [StringLength(2000)] public string? Note { get; set; }
    [RegularExpression("^(RENEGOTIATE)?$")] public string? Resolution { get; set; }
}

public class DecisionRequest
{
    public bool Accept { get; set; }
    [StringLength(2000)] public string? Reason { get; set; }
}

public class SettlementRequest
{
    [Range(0, 1000000000)] public decimal AgreedPricePerKg { get; set; }
    public bool PriceIncludesVat { get; set; }
    [Required, RegularExpression("^(NOT_CALCULATED|NOT_APPLICABLE|ZERO_RATE|TAXABLE)$")]
    public string VatTreatment { get; set; } = "NOT_CALCULATED";
    [Range(0, 100)] public decimal VatPercentage { get; set; }
    [StringLength(100)] public string? InvoiceNumber { get; set; }
    public DateOnly? InvoiceDate { get; set; }
    [RegularExpression(@"^\d{10}(-\d{3})?$", ErrorMessage = "Mã số thuế phải có 10 chữ số hoặc 10 chữ số kèm mã đơn vị phụ thuộc.")]
    public string? SellerTaxCode { get; set; }
    [StringLength(500)] public string? VatLegalBasis { get; set; }
    [StringLength(200)] public string? PaymentReference { get; set; }
    [StringLength(500)] public string? PaymentProofUrl { get; set; }
}

public sealed class BatchPaymentProofRequest
{
    public int? PaymentAccountRevision { get; set; }
    [Required, StringLength(200)] public string PaymentReference { get; set; } = "";
    [StringLength(500)] public string? PaymentProofUrl { get; set; }
    public string PaymentMethod { get; set; } = "BANK_TRANSFER";
}

public class PartnerRequest
{
    [EnumDataType(typeof(PartnershipStatus))] public PartnershipStatus Status { get; set; }
    [Range(1, 5)] public int? Rating { get; set; }
    [StringLength(2000)] public string? Comment { get; set; }
}

public class InvoiceRequest
{
    [StringLength(100)] public string? InvoiceNumber { get; set; }
    [Required, StringLength(1000000)] public string InvoiceFileUrl { get; set; } = "";
}

public class BatchOfferRequest
{
    // Factory receives a batch before KCS; final price is agreed at settlement.
    [Range(0, 1000000000)] public decimal AgreedPricePerKg { get; set; }
}

public class RatingRequest
{
    [Range(1, 5)] public int Rating { get; set; }
    [StringLength(2000)] public string? Comment { get; set; }
    public bool BlockPartner { get; set; }
    public PartnershipStatus? PartnershipStatus { get; set; }
}
