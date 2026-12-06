using System.ComponentModel.DataAnnotations;

namespace Retrack.API.DTOs.Admin;

// ===== ADMIN: DANH BẠ KHO VỰA VÀ NHÀ MÁY =====
// DTO tối thiểu: không trả entity, không trả băm mật khẩu, token, tài khoản ngân hàng hay đường dẫn giấy tờ.

public sealed class AdminDirectoryQuery
{
    public string? Search { get; set; }
    /// <summary>UNVERIFIED, SUBMITTED, APPROVED, REJECTED.</summary>
    public string? Verification { get; set; }
    /// <summary>Chỉ dùng cho kho: ACTIVE, EXPIRING, EXPIRED, NONE.</summary>
    public string? Subscription { get; set; }
    /// <summary>Tình trạng tài khoản chủ: ACTIVE, LOCKED.</summary>
    public string? OwnerStatus { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed class AdminDirectoryStatusDto
{
    /// <summary>Bắt buộc gửi rõ, để body thiếu trường không bị hiểu là khóa.</summary>
    [Required]
    public bool? IsActive { get; set; }
}

public sealed record AdminDirectoryOwnerDto(Guid Id, string FullName, string Email, string Phone, bool IsActive, DateTime CreatedAt);

public sealed record AdminDirectoryVerificationDto(string Status, DateTime? SubmittedAt, DateTime? ReviewedAt, string? ReviewedByName, string? Reason);

public sealed record AdminDirectorySiblingDto(Guid Id, string Name);

public sealed record AdminDepotListItemDto(
    Guid Id, string Name, string Address, string? TaxCode, string? ContactPhone, string VerificationStatus,
    Guid OwnerId, string OwnerName, string OwnerPhone, bool OwnerIsActive,
    string SubscriptionStatus, bool IsTrial, DateTime? AccessUntil, DateTime CreatedAt);

public sealed record AdminDepotSummaryDto(
    int Total, int Verified, int PendingVerification, int LockedOwner,
    int SubscriptionActive, int SubscriptionExpiring, int SubscriptionExpired, int SubscriptionNone,
    bool SubscriptionEnabled);

/// <summary>PeriodStart/PeriodEnd là kỳ đang chạy (kỳ đã trả tiền hoặc dùng thử); AccessUntil là hạn dùng xa nhất.</summary>
public sealed record AdminDepotSubscriptionDto(string Status, bool IsTrial, DateTime? PeriodStart, DateTime? PeriodEnd, DateTime? AccessUntil, bool Enabled);

public sealed record AdminDepotDetailDto(
    Guid Id, string Name, string Address, string? TaxCode, string? ContactPhone, string? Description, decimal Rating, DateTime CreatedAt,
    AdminDirectoryOwnerDto Owner, AdminDirectoryVerificationDto Verification, AdminDepotSubscriptionDto Subscription,
    int ActiveEmployeeCount, int ActiveDriverCount, int FactoryPartnerCount, int ActiveContractCount,
    int RecentWindowDays, int RecentPickupCount, int RecentBatchCount, int OpenPickupCount, int OpenBatchCount,
    IReadOnlyList<AdminDirectorySiblingDto> OtherSites);

public sealed record AdminFactoryListItemDto(
    Guid Id, string Name, string Address, string? TaxCode, string? ContactPhone, string VerificationStatus,
    Guid OwnerId, string OwnerName, string OwnerPhone, bool OwnerIsActive,
    IReadOnlyList<string> AcceptedMaterials, decimal CapacityKgPerMonth, int DepotPartnerCount, int ActiveContractCount, DateTime CreatedAt);

public sealed record AdminFactorySummaryDto(int Total, int Verified, int PendingVerification, int LockedOwner, int ActiveContracts);

public sealed record AdminFactoryDetailDto(
    Guid Id, string Name, string Address, string? IndustrialZone, string? TaxCode, string? ContactPhone, decimal Rating, DateTime CreatedAt,
    AdminDirectoryOwnerDto Owner, AdminDirectoryVerificationDto Verification,
    IReadOnlyList<string> AcceptedMaterials, decimal CapacityKgPerMonth, decimal MinimumPurityPercent,
    bool HasBusinessLicense, bool HasEnvironmentalLicense,
    int DepotPartnerCount, int ActiveContractCount,
    int RecentWindowDays, int RecentBatchCount, int OpenBatchCount,
    IReadOnlyList<AdminDirectorySiblingDto> OtherSites);
