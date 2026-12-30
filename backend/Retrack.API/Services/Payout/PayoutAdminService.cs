using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Retrack.API.Data;
using Retrack.API.Models;
using Retrack.API.Services.Depot;

namespace Retrack.API.Services.Payout;

public sealed record PayoutSettingsDto(string Provider, bool PayOsConfigured, bool TestEnabled, decimal TestMaxAmount);
public sealed record UpdatePayoutSettingsDto(string? Provider = null, bool? TestEnabled = null, decimal? TestMaxAmount = null);
public sealed record ProviderBalanceDto(string Provider, bool Configured, string? Balance, string? Error);
public sealed record TestTransferBody(string ClientKey, decimal Amount, string ToBin, string ToAccountNumber);
/// <summary>Kết quả chuyển thử. Outcome: ACCEPTED, FAILED, UNKNOWN. Không chứa số tài khoản đầy đủ.</summary>
public sealed record TestTransferResultDto(string Key, string Provider, string Outcome, string? ProviderRef, string? Message);
public sealed record TestTransferStatusDto(string Key, string Provider, string Status, string? ProviderRef, string? Message);
public sealed record BankOptionDto(string Bin, string Name);

/// <summary>
/// Cấu hình kênh chi hộ cho hoàn tiền gói: chọn nhà cung cấp SIMULATED|PAYOS, xem số dư, chuyển thử số nhỏ.
/// Lấy lại từ MoneyAdminService/PayoutEngine cũ (bỏ hoa hồng, lịch chi, sổ cái). Chỉ Admin gọi.
/// </summary>
public sealed partial class PayoutAdminService(AppDbContext db, PayoutConfigReader config, IPayoutProviderResolver providers,
    IOptions<PayOsPayoutOptions> payOsOptions, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    [GeneratedRegex("^[0-9a-fA-F]{8,32}$")]
    private static partial Regex HexKey();

    public async Task RequireAdminAsync(Guid adminId, CancellationToken ct = default)
    {
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == adminId && u.IsActive && u.Role == "ADMIN", ct)) throw new DepotForbiddenException();
    }

    public async Task<PayoutSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        var cfg = await config.GetAsync(ct);
        return new(cfg.Provider, payOsOptions.Value.IsConfigured, cfg.TestEnabled, cfg.TestMaxAmount);
    }

    /// <summary>Đổi cấu hình. Chọn PAYOS khi thiếu khóa kênh chi thì từ chối (409), không lưu.</summary>
    public async Task<PayoutSettingsDto> UpdateSettingsAsync(UpdatePayoutSettingsDto dto, Guid adminId, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        ArgumentNullException.ThrowIfNull(dto);
        var before = await GetSettingsAsync(ct);
        var changes = new Dictionary<string, string>();
        if (dto.Provider != null)
        {
            var p = dto.Provider.Trim().ToUpperInvariant();
            if (p is not ("SIMULATED" or "PAYOS")) throw new ArgumentException("Nhà cung cấp chi phải là SIMULATED hoặc PAYOS.");
            if (p == "PAYOS" && !payOsOptions.Value.IsConfigured)
                throw new DepotConflictException("Chưa cấu hình khóa kênh chi payOS (PayOSPayout__ClientId, __ApiKey, __ChecksumKey) nên không thể chọn PAYOS.");
            changes[PayoutConfigKeys.Provider] = p;
        }
        if (dto.TestEnabled != null) changes[PayoutConfigKeys.TestEnabled] = dto.TestEnabled.Value ? "true" : "false";
        if (dto.TestMaxAmount != null)
        {
            var v = dto.TestMaxAmount.Value;
            if (v != decimal.Truncate(v) || v < 1000 || v > PayoutConfigKeys.TestMaxCeiling)
                throw new ArgumentException($"Số tiền chuyển thử tối đa phải là số nguyên từ 1.000 đến {MoneyFormat.Vnd(PayoutConfigKeys.TestMaxCeiling)} đồng.");
            changes[PayoutConfigKeys.TestMaxAmount] = v.ToString("0", CultureInfo.InvariantCulture);
        }
        if (changes.Count == 0) return before;
        var now = Now;
        foreach (var (key, value) in changes)
            await db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO system_configs (config_key, config_value, description, updated_at)
                VALUES ({key}, {value}, 'Cấu hình chi hộ hoàn tiền gói', {now})
                ON CONFLICT (config_key) DO UPDATE SET config_value = EXCLUDED.config_value, updated_at = EXCLUDED.updated_at", ct);
        var after = await GetSettingsAsync(ct);
        db.AuditLogs.Add(new AuditLog { UserId = adminId, Action = "PAYOUT_SETTINGS_UPDATED", EntityName = "system_configs", CreatedAt = now,
            OldData = JsonSerializer.Serialize(before, Json), NewData = JsonSerializer.Serialize(after, Json) });
        await db.SaveChangesAsync(ct);
        return after;
    }

    public async Task<ProviderBalanceDto> GetBalanceAsync(CancellationToken ct = default)
    {
        var cfg = await config.GetAsync(ct);
        if (cfg.Provider == "PAYOS" && !payOsOptions.Value.IsConfigured) return new("PAYOS", false, null, "Chưa cấu hình khóa kênh chi payOS.");
        try
        {
            var p = providers.GetByName(cfg.Provider);
            return new(p.Name, p.IsConfigured, (await p.GetBalanceAsync(ct)).ToString("0", CultureInfo.InvariantCulture), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(cfg.Provider, true, null, "Không tra cứu được số dư tài khoản chi.");
        }
    }

    /// <summary>
    /// Chuyển thử số nhỏ qua nhà cung cấp ĐANG CHỌN để kiểm tra kênh chi thật. Không gắn với yêu cầu hoàn nào.
    /// Chỉ khi payout.test_enabled; số tiền nguyên 1.000 tới payout.test_max_amount; số dư đủ; BIN 6 số; tài khoản 6-20 số.
    /// ClientKey (hex 8-32 ký tự) do giao diện sinh và giữ lại: gửi lại cùng khóa thì không chuyển trùng.
    /// </summary>
    public async Task<TestTransferResultDto> TestTransferAsync(Guid adminId, TestTransferBody request, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        ArgumentNullException.ThrowIfNull(request);
        var cfg = await config.GetAsync(ct);
        if (!cfg.TestEnabled) throw new DepotConflictException("Chuyển thử đang tắt. Bật chuyển thử trong cấu hình chi hộ trước.");
        if (request.Amount != decimal.Truncate(request.Amount) || request.Amount < 1000 || request.Amount > cfg.TestMaxAmount)
            throw new ArgumentException($"Số tiền chuyển thử phải là số nguyên từ 1.000 đến {MoneyFormat.Vnd(cfg.TestMaxAmount)} đồng.");
        if (!PayoutBankRules.IsValidBin(request.ToBin)) throw new ArgumentException("Mã BIN phải gồm đúng 6 chữ số.");
        if (!PayoutBankRules.IsValidAccountNumber(request.ToAccountNumber)) throw new ArgumentException("Số tài khoản phải gồm 6 đến 20 chữ số.");
        var key = TestKey(request.ClientKey);
        var provider = await providers.ResolveCurrentAsync(ct);
        decimal balance;
        try { balance = await provider.GetBalanceAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { throw new DepotConflictException("Không kiểm tra được số dư tài khoản chi, chưa chuyển thử."); }
        if (balance < request.Amount) throw new DepotConflictException("Số dư tài khoản chi không đủ để chuyển thử.");

        PayoutResult result;
        try { result = await provider.PayoutAsync(new(key, key, request.Amount, "RETRACK TEST", request.ToBin, request.ToAccountNumber), ct); }
        catch (Exception) { result = new(PayoutOutcome.Unknown, null, "EXCEPTION", "Không nhận được phản hồi từ nhà cung cấp chi."); }
        var outcome = result.Outcome switch { PayoutOutcome.Accepted => "ACCEPTED", PayoutOutcome.DefiniteFailure => "FAILED", _ => "UNKNOWN" };
        db.AuditLogs.Add(new AuditLog { UserId = adminId, Action = "PAYOUT_TEST_TRANSFER", EntityName = "payout_test", CreatedAt = Now,
            NewData = JsonSerializer.Serialize(new { key, provider = provider.Name, amount = request.Amount, bin = request.ToBin,
                account = PayoutBankRules.Mask(request.ToAccountNumber), outcome, result.ProviderRef, result.ErrorCode }, Json) });
        await db.SaveChangesAsync(ct);
        var message = result.Message ?? result.ErrorCode;
        return new(key, provider.Name, outcome, result.ProviderRef, message is { Length: > 500 } ? message[..500] : message);
    }

    /// <summary>Tra trạng thái một lần chuyển thử theo ClientKey (kênh chi chỉ có polling).</summary>
    public async Task<TestTransferStatusDto> GetTestTransferStatusAsync(string clientKey, CancellationToken ct = default)
    {
        var key = TestKey(clientKey);
        var provider = await providers.ResolveCurrentAsync(ct);
        var s = await provider.GetPayoutAsync(key, ct);
        return new(key, provider.Name, s.Status switch
        {
            PayoutStatus.Succeeded => "SUCCEEDED", PayoutStatus.Failed => "FAILED", PayoutStatus.Processing => "PROCESSING", _ => "NOT_FOUND",
        }, s.ProviderRef, s.Message);
    }

    private static string TestKey(string? clientKey)
    {
        if (string.IsNullOrWhiteSpace(clientKey) || !HexKey().IsMatch(clientKey.Trim()))
            throw new ArgumentException("Khóa chuyển thử (clientKey) phải là chuỗi hex 8 đến 32 ký tự do giao diện sinh ra và giữ lại.");
        return "TEST-" + clientKey.Trim().ToLowerInvariant();
    }
}
