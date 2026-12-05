using System.Text.Json;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Services.Payout;

namespace Retrack.API.Services.Depot;

public static class BatchPaymentAccounts
{
    public static BatchPaymentAccountDto? Read(string? json) => json == null ? null : JsonSerializer.Deserialize<BatchPaymentAccountDto>(json);
    public static string Write(BatchPaymentAccountDto value) => JsonSerializer.Serialize(value);

    public static BatchPaymentAccountDto? Verified(User? owner, int revision = 0) =>
        owner is { IsActive: true, Role: "DEPOT_OWNER", BankStatus: "VERIFIED" } &&
        !string.IsNullOrWhiteSpace(owner.BankName) && PayoutBankRules.IsValidAccountNumber(owner.BankAccountNumber) &&
        !string.IsNullOrWhiteSpace(owner.BankAccountName)
            ? new("VERIFIED_PROFILE", owner.BankName.Trim(), owner.BankAccountNumber!.Trim(), owner.BankAccountName.Trim(), null, revision, DateTime.UtcNow)
            : null;

    public static BatchPaymentAccountDto Create(BatchPaymentAccountInput input, User? owner, int revision)
    {
        var note = input.Note?.Trim();
        if (note?.Length > 500) throw new ArgumentException("Ghi chú nhận tiền tối đa 500 ký tự.");
        if (input.Mode == "VERIFIED_PROFILE")
        {
            var verified = Verified(owner, revision)
                ?? throw new DepotConflictException("Tài khoản hoàn tiền chưa được duyệt hoặc vừa thay đổi. Chọn tài khoản riêng cho lô.");
            if (input.AccountNumber != null && (input.AccountNumber != verified.AccountNumber || input.BankName != verified.BankName || input.AccountName != verified.AccountName))
                throw new DepotConflictException("Tài khoản được duyệt đã thay đổi. Tải lại để kiểm tra người nhận trước khi chốt.");
            return verified with { Note = note };
        }
        if (input.Mode == "DIRECT") return new("DIRECT", null, null, null, note, revision, DateTime.UtcNow);
        if (input.Mode != "MANUAL") throw new ArgumentException("Cách nhận tiền không hợp lệ.");
        var bank = input.BankName?.Trim(); var number = input.AccountNumber?.Trim();
        var name = string.Join(' ', (input.AccountName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (bank?.Length is not (>= 2 and <= 100) || !PayoutBankRules.IsValidAccountNumber(number) || name.Length is < 2 or > 100)
            throw new ArgumentException("Nhập ngân hàng (2–100 ký tự), số tài khoản (6–20 chữ số) và chủ tài khoản (2–100 ký tự).");
        return new("MANUAL", bank, number, name, note, revision, DateTime.UtcNow);
    }

    public static bool CanEdit(InventoryBatch batch) => batch.Status == "SETTLEMENT_ACCEPTED" &&
        batch.SettlementApprovedAt != null && string.IsNullOrWhiteSpace(batch.PaymentReference) &&
        string.IsNullOrWhiteSpace(batch.QualityCheck?.PaymentProofUrl);

    public static bool Same(BatchPaymentAccountDto left, BatchPaymentAccountDto right) =>
        left.Mode == right.Mode && left.BankName == right.BankName && left.AccountNumber == right.AccountNumber &&
        left.AccountName == right.AccountName && left.Note == right.Note;
}
