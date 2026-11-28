using System.Text.Json.Serialization;

namespace Retrack.API.DTOs
{
    public class SellerProfileDto
    {
        public Guid Id { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? BankName { get; set; }
        public string? BankAccountNumber { get; set; }
        public string? BankAccountName { get; set; }
        public string? BankQrUrl { get; set; }
    }

    public class ChangeSellerPasswordDto
    {
        public string CurrentPassword { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class DeactivateSellerAccountDto
    {
        public string CurrentPassword { get; set; } = string.Empty;
        public string? Reason { get; set; }
    }

    public class SellerStatsDto
    {
        public int Total { get; set; }
        public int Pending { get; set; }
        public int InProgress { get; set; }
        public int Done { get; set; }
        public decimal TotalIncome { get; set; }
        public decimal MonthlyIncome { get; set; }
        /// <summary>Phần thu nhập từ đơn thu gom DONE (đã nằm trong TotalIncome/MonthlyIncome).</summary>
        public decimal PickupIncome { get; set; }
        /// <summary>Phần thu nhập từ lô thanh lý đã xác nhận nhận đủ tiền (đã nằm trong TotalIncome/MonthlyIncome).</summary>
        public decimal LiquidationIncome { get; set; }
        public int LiquidationSold { get; set; }
        public List<SellerLiquidationSaleDto> LiquidationSales { get; set; } = new();
    }

    public class SellerLiquidationSaleDto
    {
        public Guid LotId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string DepotName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public DateTime ConfirmedAt { get; set; }
        /// <summary>1 = lô trọn gói cũ, 2 = phiên nhiều hạng mục (trang chi tiết khác nhau).</summary>
        public short FormatVersion { get; set; } = 1;
    }

    public class NearbyDepotDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public decimal? Latitude { get; set; }
        public decimal? Longitude { get; set; }
        public string OwnerName { get; set; } = string.Empty;
        public double AvgRating { get; set; }
        public int TotalDone { get; set; }
        public Dictionary<string, decimal> Prices { get; set; } = new();
        public Dictionary<string, string> PriceConditions { get; set; } = new();
        public DateTime? PricesUpdatedAt { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? DistanceKm { get; set; }
    }
}
