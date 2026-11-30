using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Services.Depot;

namespace Retrack.API.Services.Payout;

/// <summary>Tài khoản ngân hàng của chính chủ kho; số tài khoản luôn che (****1234).</summary>
public sealed record OwnerBankDto(string? BankName, string? BankBin, string? AccountNumberMasked, string? AccountName, string Status,
    DateTime? VerifiedAt, DateTime? ChangedAt, string? RejectReason);
public sealed record UpdateOwnerBankRequest(string? BankName, string? BankBin, string? AccountNumber, string? AccountName);
/// <summary>Chi tiết cho Admin đối chiếu trước khi duyệt/từ chối (có số tài khoản đầy đủ; chỉ Admin gọi). NameMatchesFullName chỉ là gợi ý.</summary>
public sealed record OwnerBankAdminDto(Guid UserId, string FullName, string? Email, string? BankName, string? BankBin, string? AccountNumber, string? AccountName,
    string Status, DateTime? VerifiedAt, DateTime? ChangedAt, bool NameMatchesFullName, string? RejectReason);
public sealed record OwnerBankSummaryDto(Guid UserId, string FullName, string? Email, string? BankName, string? BankBin, string? AccountNumberMasked,
    string? AccountName, string Status, DateTime? ChangedAt);
public sealed record VerifyBankRequest(string ExpectedAccountNumber);
public sealed record RejectBankRequest(string ExpectedAccountNumber, string? Reason);

/// <summary>
/// Tài khoản nhận tiền hoàn gói của CHỦ KHO (role DEPOT_OWNER), lấy lại từ MyMoneyService/MoneyAdminService cũ.
/// Chủ kho nhập BIN 6 số + số tài khoản 6-20 số + tên chủ tài khoản; MỌI thay đổi về PENDING_VERIFICATION; chỉ Admin duyệt mới VERIFIED;
/// không tự xác minh theo tên, không có thời gian chờ. Admin duyệt/từ chối kèm số tài khoản đã xem (lệch thì 409).
/// </summary>
public sealed class OwnerBankService(AppDbContext db, TimeProvider clock)
{
    private const string OwnerRole = "DEPOT_OWNER";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static OwnerBankDto Dto(User u) => new(u.BankName, u.BankBin, PayoutBankRules.Mask(u.BankAccountNumber), u.BankAccountName,
        PayoutBankRules.StatusOf(u.BankAccountNumber, u.BankStatus), u.BankVerifiedAt, u.BankChangedAt, u.BankStatus == "REJECTED" ? u.BankRejectReason : null);

    private async Task<User> RequireOwnerAsync(Guid userId, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (u == null || !u.IsActive || u.Role != OwnerRole) throw new DepotForbiddenException("Chỉ chủ kho đang hoạt động mới quản lý tài khoản nhận tiền hoàn gói.");
        return u;
    }

    private async Task RequireAdminAsync(Guid adminId, CancellationToken ct)
    {
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == adminId && u.IsActive && u.Role == "ADMIN", ct)) throw new DepotForbiddenException();
    }

    public async Task<OwnerBankDto> GetMineAsync(Guid userId, CancellationToken ct = default) => Dto(await RequireOwnerAsync(userId, ct));

    /// <summary>Lưu tài khoản. Lưu lại y nguyên thì không đổi gì; có thay đổi thì về PENDING_VERIFICATION, xóa ngày duyệt và lý do từ chối cũ.</summary>
    public async Task<OwnerBankDto> UpdateMineAsync(Guid userId, UpdateOwnerBankRequest req, CancellationToken ct = default)
    {
        var u = await RequireOwnerAsync(userId, ct);
        ArgumentNullException.ThrowIfNull(req);
        var bin = (req.BankBin ?? "").Trim();
        var account = (req.AccountNumber ?? "").Trim();
        var holder = string.Join(' ', (req.AccountName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var name = (req.BankName ?? "").Trim();
        if (!PayoutBankRules.IsValidBin(bin)) throw new ArgumentException("Mã BIN ngân hàng phải gồm đúng 6 chữ số.");
        if (!PayoutBankRules.IsValidAccountNumber(account)) throw new ArgumentException("Số tài khoản phải gồm 6 đến 20 chữ số.");
        if (holder.Length is < 2 or > 100) throw new ArgumentException("Tên chủ tài khoản phải từ 2 đến 100 ký tự.");
        if (name.Length == 0) name = VietnameseBanks.All.FirstOrDefault(b => b.Bin == bin)?.Name ?? "";
        if (name.Length is < 2 or > 100) throw new ArgumentException("Cần nhập tên ngân hàng (2–100 ký tự).");

        var changed = u.BankBin != bin || u.BankAccountNumber != account || u.BankAccountName != holder || u.BankName != name;
        if (!changed) return Dto(u);
        var now = Now;
        var old = new { bin = u.BankBin, account = PayoutBankRules.Mask(u.BankAccountNumber), status = u.BankStatus };
        u.BankName = name; u.BankBin = bin; u.BankAccountNumber = account; u.BankAccountName = holder;
        u.BankChangedAt = now; u.BankStatus = "PENDING_VERIFICATION"; u.BankVerifiedAt = null; u.BankRejectReason = null;
        db.AuditLogs.Add(new AuditLog { UserId = userId, Action = "OWNER_BANK_UPDATED", EntityName = "users", EntityId = userId, CreatedAt = now,
            OldData = JsonSerializer.Serialize(old, Json), NewData = JsonSerializer.Serialize(new { bin, account = PayoutBankRules.Mask(account), status = u.BankStatus }, Json) });
        await db.SaveChangesAsync(ct);
        return Dto(u);
    }

    /// <summary>Danh sách chủ kho có tài khoản ngân hàng cho Admin (lọc theo trạng thái, phân trang ổn định; số tài khoản che).</summary>
    public async Task<PagedResult<OwnerBankSummaryDto>> ListAsync(Guid adminId, string? status, int page, int pageSize, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        if (page < 1 || pageSize is < 1 or > 100) throw new ArgumentException("Phân trang không hợp lệ.");
        var filter = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant();
        if (filter is not (null or "PENDING_VERIFICATION" or "VERIFIED" or "REJECTED")) throw new ArgumentException("Trạng thái tài khoản không hợp lệ.");
        var q = db.Users.AsNoTracking().Where(u => u.Role == OwnerRole && u.IsActive && u.BankAccountNumber != null);
        if (filter == "PENDING_VERIFICATION") q = q.Where(u => u.BankStatus == null || u.BankStatus == "PENDING_VERIFICATION");
        else if (filter != null) q = q.Where(u => u.BankStatus == filter);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(u => u.BankChangedAt).ThenBy(u => u.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new() { Items = rows.Select(u => new OwnerBankSummaryDto(u.Id, u.FullName, u.Email, u.BankName, u.BankBin, PayoutBankRules.Mask(u.BankAccountNumber),
            u.BankAccountName, PayoutBankRules.ReviewStatus(u.BankBin, u.BankAccountNumber, u.BankAccountName, u.BankStatus), u.BankChangedAt)).ToList(),
            TotalCount = total, Page = page, PageSize = pageSize };
    }

    public async Task<OwnerBankAdminDto> GetForAdminAsync(Guid adminId, Guid userId, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && x.Role == OwnerRole, ct) ?? throw new KeyNotFoundException("Không tìm thấy chủ kho.");
        return new(u.Id, u.FullName, u.Email, u.BankName, u.BankBin, u.BankAccountNumber, u.BankAccountName,
            PayoutBankRules.ReviewStatus(u.BankBin, u.BankAccountNumber, u.BankAccountName, u.BankStatus), u.BankVerifiedAt, u.BankChangedAt,
            PayoutBankRules.NamesMatch(u.BankAccountName, u.FullName), u.BankStatus == "REJECTED" ? u.BankRejectReason : null);
    }

    private async Task<User> LoadForReviewAsync(Guid userId, string? expectedAccountNumber, CancellationToken ct)
    {
        // Khóa dòng người dùng để duyệt/từ chối không chen ngang lúc chủ kho đang đổi tài khoản.
        var u = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {userId} FOR UPDATE").AsTracking().SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Không tìm thấy người dùng.");
        if (u.Role != OwnerRole) throw new ArgumentException("Chỉ duyệt tài khoản ngân hàng của chủ kho.");
        if (!PayoutBankRules.IsValidBin(u.BankBin) || !PayoutBankRules.IsValidAccountNumber(u.BankAccountNumber) || string.IsNullOrWhiteSpace(u.BankAccountName))
            throw new DepotConflictException("Chủ kho chưa nhập đủ thông tin ngân hàng (mã BIN, số tài khoản, tên chủ tài khoản).");
        if (string.IsNullOrWhiteSpace(expectedAccountNumber) || !string.Equals(u.BankAccountNumber, expectedAccountNumber.Trim(), StringComparison.Ordinal))
            throw new DepotConflictException("Số tài khoản đã thay đổi so với lúc bạn xem. Hãy tải lại và đối chiếu lại trước khi duyệt hoặc từ chối.");
        return u;
    }

    /// <summary>Admin duyệt tài khoản; expectedAccountNumber là số tài khoản Admin đã xem (lệch thì 409). Thông báo chủ kho.</summary>
    public async Task<OwnerBankDto> VerifyAsync(Guid adminId, Guid userId, string? expectedAccountNumber, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var u = await LoadForReviewAsync(userId, expectedAccountNumber, ct);
        var now = Now;
        var was = u.BankStatus;
        u.BankStatus = "VERIFIED"; u.BankVerifiedAt = now; u.BankRejectReason = null;
        db.AuditLogs.Add(new AuditLog { UserId = adminId, Action = "OWNER_BANK_VERIFIED", EntityName = "users", EntityId = u.Id, CreatedAt = now,
            OldData = JsonSerializer.Serialize(new { status = was }, Json), NewData = JsonSerializer.Serialize(new { bin = u.BankBin, account = PayoutBankRules.Mask(u.BankAccountNumber) }, Json) });
        if (was != "VERIFIED")
            db.Notifications.Add(new Notification { UserId = u.Id, Category = "SUBSCRIPTION", TargetType = "BANK_ACCOUNT", TargetId = u.Id, CreatedAt = now,
                Title = "Tài khoản ngân hàng đã được duyệt",
                Message = $"Tài khoản {PayoutBankRules.Mask(u.BankAccountNumber)} đã được Admin duyệt. RETRACK có thể chuyển tiền hoàn gói vào tài khoản này." });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Dto(u);
    }

    /// <summary>Admin từ chối kèm lý do 5–255 ký tự: REJECTED, chủ kho được thông báo và phải nhập lại.</summary>
    public async Task<OwnerBankDto> RejectAsync(Guid adminId, Guid userId, string? expectedAccountNumber, string? reason, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        var text = (reason ?? "").Trim();
        if (text.Length is < 5 or > 255) throw new ArgumentException("Lý do từ chối phải từ 5 đến 255 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var u = await LoadForReviewAsync(userId, expectedAccountNumber, ct);
        var now = Now;
        var was = u.BankStatus;
        u.BankStatus = "REJECTED"; u.BankVerifiedAt = null; u.BankRejectReason = text;
        db.AuditLogs.Add(new AuditLog { UserId = adminId, Action = "OWNER_BANK_REJECTED", EntityName = "users", EntityId = u.Id, CreatedAt = now,
            OldData = JsonSerializer.Serialize(new { status = was }, Json),
            NewData = JsonSerializer.Serialize(new { bin = u.BankBin, account = PayoutBankRules.Mask(u.BankAccountNumber), reason = text }, Json) });
        db.Notifications.Add(new Notification { UserId = u.Id, Category = "SUBSCRIPTION", TargetType = "BANK_ACCOUNT", TargetId = u.Id, CreatedAt = now,
            Title = "Tài khoản ngân hàng bị từ chối",
            Message = $"Tài khoản {PayoutBankRules.Mask(u.BankAccountNumber)} chưa được duyệt. Lý do: {text}. Hãy nhập lại tài khoản đúng để nhận tiền hoàn gói." });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Dto(u);
    }
}
