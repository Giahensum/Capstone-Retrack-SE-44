namespace Retrack.API.DTOs.Admin
{
    // ===== USERS =====
    public class UserListItemDto
    {
        public Guid Id { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class UserDetailDto : UserListItemDto
    {
        public DateTime UpdatedAt { get; set; }
        public DepotProfileSummaryDto? DepotProfile { get; set; }
        public FactoryProfileSummaryDto? FactoryProfile { get; set; }
        public DepotStaffProfileSummaryDto? DepotStaffProfile { get; set; }
    }

    public class DepotProfileSummaryDto
    {
        public Guid DepotId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public decimal Rating { get; set; }
    }

    public class FactoryProfileSummaryDto
    {
        public Guid FactoryId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public decimal Rating { get; set; }
    }

    public class DepotStaffProfileSummaryDto
    {
        public Guid DepotId { get; set; }
        public string DepotName { get; set; } = string.Empty;
        public string StaffType { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }

    public class CreateUserDto
    {
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
    }

    public class UpdateUserDto
    {
        public string FullName { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
    }

    // ===== DASHBOARD =====
    public class AdminDashboardStatsDto
    {
        public int TotalUsers { get; set; }
        public Dictionary<string, int> UsersByRole { get; set; } = new();
        public int TotalPickupRequests { get; set; }
        public int CompletedPickupRequests { get; set; }
        public int TotalInventoryBatches { get; set; }
        public decimal TotalPlatformRevenue { get; set; }
        public decimal RevenueThisMonth { get; set; }
    }

    // ===== MARKET PRICES =====
    public class MarketPriceDto
    {
        public Guid Id { get; set; }
        public string MaterialType { get; set; } = string.Empty;
        public decimal PricePerKg { get; set; }
        public DateTime EffectiveDate { get; set; }
        public string? Source { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class UpsertMarketPriceDto
    {
        public string MaterialType { get; set; } = string.Empty;
        public decimal PricePerKg { get; set; }
        public DateTime EffectiveDate { get; set; }
        public string? Source { get; set; }
    }

    // ===== TÀI KHOẢN NHẬN TIỀN GÓI KHO =====
    public sealed record PlatformPaymentAccountDto(string BankName, string AccountNumber, string AccountHolder)
    {
        public bool IsConfigured => !string.IsNullOrWhiteSpace(BankName) && !string.IsNullOrWhiteSpace(AccountNumber) && !string.IsNullOrWhiteSpace(AccountHolder);
    }

    // ===== DOANH THU GÓI KHO =====
    public class RevenuePointDto
    {
        public string PeriodLabel { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    public class RevenueReportDto
    {
        public decimal TotalRevenue { get; set; }
        public List<RevenuePointDto> Points { get; set; } = new();
    }

    // ===== AUDIT LOGS =====
    public class AuditLogDto
    {
        public Guid Id { get; set; }
        public Guid? UserId { get; set; }
        public string? UserName { get; set; }
        public string Action { get; set; } = string.Empty;
        public string EntityName { get; set; } = string.Empty;
        public Guid? EntityId { get; set; }
        public string? OldData { get; set; }
        public string? NewData { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
