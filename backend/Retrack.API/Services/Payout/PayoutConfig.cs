using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;

namespace Retrack.API.Services.Payout;

/// <summary>
/// Khóa cấu hình chi hộ trong system_configs. Dùng lại đúng các khóa đã có từ khối RETRACK_MONEY_V1 (payout.provider, payout.test_*)
/// nên DB cũ không phải đổi dữ liệu. Chỉ phục vụ hoàn tiền gói Depot; không có kỳ chi, hoa hồng hay sổ cái.
/// </summary>
public static class PayoutConfigKeys
{
    public const string Provider = "payout.provider";
    public const string TestEnabled = "payout.test_enabled";
    public const string TestMaxAmount = "payout.test_max_amount";
    public static readonly string[] All = [Provider, TestEnabled, TestMaxAmount];

    /// <summary>Trần cứng của hạn mức chuyển thử (₫). Admin chỉ chỉnh được trong khoảng 1.000 đến mức này.</summary>
    public const decimal TestMaxCeiling = 500_000m;
    /// <summary>Hạn mức chuyển thử mặc định khi chưa cấu hình.</summary>
    public const decimal TestMaxDefault = 10_000m;
}

/// <summary>Ảnh chụp cấu hình chi hộ. Khóa thiếu hoặc sai định dạng dùng mặc định an toàn: SIMULATED, tắt chuyển thử.</summary>
public sealed record PayoutConfig(string Provider, bool TestEnabled, decimal TestMaxAmount)
{
    public static PayoutConfig FromValues(IReadOnlyDictionary<string, string> v)
    {
        var provider = v.TryGetValue(PayoutConfigKeys.Provider, out var p) && string.Equals(p?.Trim(), "PAYOS", StringComparison.OrdinalIgnoreCase) ? "PAYOS" : "SIMULATED";
        var test = v.TryGetValue(PayoutConfigKeys.TestEnabled, out var t) && bool.TryParse(t?.Trim(), out var b) && b;
        var max = v.TryGetValue(PayoutConfigKeys.TestMaxAmount, out var m) && decimal.TryParse(m, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d >= 1000 && d <= PayoutConfigKeys.TestMaxCeiling
            ? decimal.Truncate(d) : PayoutConfigKeys.TestMaxDefault;
        return new(provider, test, max);
    }
}

/// <summary>Đọc cấu hình chi hộ. Không cache: Admin đổi nhà cung cấp có hiệu lực ngay.</summary>
public sealed class PayoutConfigReader(AppDbContext db)
{
    public async Task<PayoutConfig> GetAsync(CancellationToken ct = default)
    {
        var values = await db.SystemConfigs.AsNoTracking().Where(c => PayoutConfigKeys.All.Contains(c.ConfigKey))
            .ToDictionaryAsync(c => c.ConfigKey, c => c.ConfigValue, ct);
        return PayoutConfig.FromValues(values);
    }
}

/// <summary>Worker đối soát lệnh hoàn gói (Payout__Worker__*). Chu kỳ 30 giây, chỉ lệnh có lần gửi cuối cũ hơn 30 giây.</summary>
public sealed class PayoutWorkerOptions
{
    public TimeSpan ReconcileInterval { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan ReconcileMinAge { get; set; } = TimeSpan.FromSeconds(30);
    public int ReconcileBatchSize { get; set; } = 50;
    public bool Enabled { get; set; } = true;
}

/// <summary>Định dạng VND trong thông báo tiếng Việt (dấu chấm phân cách nghìn, không phụ thuộc văn hóa máy chủ).</summary>
public static class MoneyFormat
{
    public static string Vnd(decimal value) => value.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');
}
