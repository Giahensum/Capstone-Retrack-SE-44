using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Services.Shared;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Services.Factory;

public sealed record FactoryVerificationItem(Guid Id, string CompanyName, string? TaxCode, string Address,
    string? BusinessLicenseUrl, string? EnvironmentalLicenseUrl, string? ContactPhone,
    string Status, DateTime? SubmittedAt, DateTime? ReviewedAt, string? ReviewReason,
    string? ReviewedByName = null, string? OwnerName = null);

public sealed class FactoryVerificationService(AppDbContext db, FactoryAttachmentService attachments) : FactoryServiceBase(db)
{
    public async Task<ServiceResult> SubmitAsync(Guid userId, CancellationToken ct)
    {
        var factory = await CurrentFactory(userId, ct);
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        factory = await Db.Factories.FromSqlInterpolated($"SELECT * FROM factories WHERE id = {factory.Id} FOR UPDATE").SingleAsync(ct);
        await Db.Entry(factory).ReloadAsync(ct);
        if (factory.VerificationStatus is null or "APPROVED")
            return ServiceResult.Conflict("Hồ sơ nhà máy đã được xác minh.");
        if (factory.VerificationStatus == "SUBMITTED")
            return ServiceResult.Conflict("Hồ sơ đang chờ Admin duyệt.");
        if (factory.VerificationStatus == "REJECTED")
            return ServiceResult.Conflict("Hãy chỉnh sửa thông tin pháp lý hoặc giấy phép theo lý do từ chối rồi nộp lại.");
        if (string.IsNullOrWhiteSpace(factory.Name) || factory.Address == "Chưa cập nhật" ||
            factory.TaxCode is null || factory.TaxCode.Length is not (10 or 13) || !factory.TaxCode.All(char.IsDigit) ||
            string.IsNullOrWhiteSpace(factory.BusinessLicenseUrl) ||
            !attachments.IsOwnedUrl(factory.BusinessLicenseUrl, userId) ||
            (factory.EnvironmentalLicenseUrl != null && !attachments.IsOwnedUrl(factory.EnvironmentalLicenseUrl, userId)))
            return ServiceResult.Invalid("Cần lưu tên, địa chỉ, mã số thuế 10 hoặc 13 chữ số và giấy phép kinh doanh hợp lệ trước khi nộp hồ sơ.");
        factory.VerificationStatus = "SUBMITTED";
        factory.VerificationSubmittedAt = DateTime.UtcNow;
        factory.VerificationReviewedAt = null;
        factory.VerificationReviewedBy = null;
        factory.VerificationReason = null;
        await Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Success("Đã nộp hồ sơ nhà máy; chờ Admin RETRACK xác minh.");
    }

    public async Task<PagedResult<FactoryVerificationItem>> ListAsync(Guid actorId, int page, int pageSize, string? status, CancellationToken ct,
        string? search = null, string? sort = null)
    {
        await RequireAdmin(actorId, ct);
        if (page < 1 || pageSize is < 1 or > 100) throw new ArgumentException("Phân trang không hợp lệ.");
        if (status is not (null or "SUBMITTED" or "APPROVED" or "REJECTED")) throw new ArgumentException("Trạng thái không hợp lệ.");
        if (search?.Length > AdminVerificationRules.SearchMaxLength) throw new ArgumentException("Từ khóa tìm kiếm tối đa 255 ký tự.");
        if (sort is not (null or "" or "newest" or "oldest")) throw new ArgumentException("Cách sắp xếp không hợp lệ.");
        var source = Reviewable();
        if (status != null) source = source.Where(f => f.VerificationStatus == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = AdminVerificationRules.ContainsPattern(search);
            source = source.Where(f => EF.Functions.ILike(f.Name, pattern, "\\")
                || f.TaxCode != null && EF.Functions.ILike(f.TaxCode, pattern, "\\"));
        }
        var total = await source.CountAsync(ct);
        var ordered = sort == "oldest"
            ? source.OrderBy(f => f.VerificationSubmittedAt).ThenBy(f => f.Id)
            : source.OrderByDescending(f => f.VerificationSubmittedAt).ThenBy(f => f.Id);
        var offset = (long)(page - 1) * pageSize;
        var items = offset > int.MaxValue ? [] : await ordered.Skip((int)offset).Take(pageSize)
            .Select(f => new FactoryVerificationItem(f.Id, f.Name, f.TaxCode, f.Address,
                f.BusinessLicenseUrl, f.EnvironmentalLicenseUrl, f.ContactPhone,
                f.VerificationStatus!, f.VerificationSubmittedAt, f.VerificationReviewedAt, f.VerificationReason,
                Db.Users.Where(u => u.Id == f.VerificationReviewedBy).Select(u => u.FullName).FirstOrDefault(),
                Db.Users.Where(u => u.Id == f.OwnerId).Select(u => u.FullName).FirstOrDefault()))
            .ToListAsync(ct);
        return new PagedResult<FactoryVerificationItem> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
    }

    public async Task<VerificationSummaryDto> SummaryAsync(Guid actorId, CancellationToken ct)
    {
        await RequireAdmin(actorId, ct);
        var counts = await Reviewable().GroupBy(f => f.VerificationStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        int Of(string status) => counts.Where(x => x.Status == status).Sum(x => x.Count);
        var overdueBefore = DateTime.UtcNow - AdminVerificationRules.OverdueAfter;
        var overdue = await Db.Factories.CountAsync(f => f.VerificationStatus == "SUBMITTED" && f.VerificationSubmittedAt < overdueBefore, ct);
        return new(Of("SUBMITTED"), Of("APPROVED"), Of("REJECTED"), counts.Sum(x => x.Count), overdue);
    }

    // Cột trên factories chỉ giữ lần duyệt gần nhất (bị xóa khi nộp lại), nên lịch sử lấy từ audit_logs.
    public async Task<List<VerificationHistoryDto>> HistoryAsync(Guid actorId, Guid factoryId, CancellationToken ct)
    {
        await RequireAdmin(actorId, ct);
        var factory = await Db.Factories.AsNoTracking().Where(f => f.Id == factoryId)
            .Select(f => new { f.VerificationStatus, f.VerificationSubmittedAt, f.VerificationReviewedAt, f.VerificationReason,
                Reviewer = Db.Users.Where(u => u.Id == f.VerificationReviewedBy).Select(u => u.FullName).FirstOrDefault() })
            .SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Không tìm thấy hồ sơ nhà máy.");
        var logs = await Db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityName == "Factory" && a.EntityId == factoryId && a.Action == "REVIEW_FACTORY_VERIFICATION")
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id).Take(AdminVerificationRules.HistoryLimit)
            .Select(a => new { a.Id, a.CreatedAt, a.NewData,
                Reviewer = Db.Users.Where(u => u.Id == a.UserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        var history = logs.Select(a =>
        {
            var (status, reason) = ReadDecision(a.NewData);
            return new VerificationHistoryDto(a.Id, status, null, a.CreatedAt, a.Reviewer, reason);
        }).ToList();
        // Hồ sơ được duyệt trước khi có nhật ký: dùng thông tin còn lưu trên nhà máy.
        if (history.Count == 0 && factory.VerificationStatus is "APPROVED" or "REJECTED" && factory.VerificationReviewedAt != null)
            history.Add(new(factoryId, factory.VerificationStatus, factory.VerificationSubmittedAt,
                factory.VerificationReviewedAt, factory.Reviewer, factory.VerificationReason));
        return history;
    }

    private IQueryable<Retrack.API.Models.Factory> Reviewable() => Db.Factories.AsNoTracking()
        .Where(f => f.VerificationStatus == "SUBMITTED" || f.VerificationStatus == "APPROVED" || f.VerificationStatus == "REJECTED");

    // Chỉ đọc hai trường cần hiển thị; dữ liệu nhật ký hỏng không được làm lỗi cả lịch sử.
    private static (string Status, string? Reason) ReadDecision(string? json)
    {
        try
        {
            using var document = JsonDocument.Parse(json ?? "{}");
            string? Text(string name) => document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return (Text("Status") ?? "UNKNOWN", Text("Reason"));
        }
        catch (JsonException) { return ("UNKNOWN", null); }
    }

    public async Task<ServiceResult> ReviewAsync(Guid actorId, Guid factoryId, string decision, string? reason, CancellationToken ct)
    {
        await RequireAdmin(actorId, ct);
        decision = decision?.Trim().ToUpperInvariant() ?? "";
        reason = reason?.Trim();
        if (decision is not ("APPROVED" or "REJECTED")) return ServiceResult.Invalid("Chọn duyệt hoặc từ chối hồ sơ.");
        if (decision == "REJECTED" && (reason is null || reason.Length is < 10 or > 1000))
            return ServiceResult.Invalid("Cần ghi lý do từ chối từ 10 đến 1.000 ký tự.");
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var factory = await Db.Factories.FromSqlInterpolated($"SELECT * FROM factories WHERE id = {factoryId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (factory is null) return ServiceResult.NotFound("Không tìm thấy nhà máy.");
        if (factory.VerificationStatus != "SUBMITTED") return ServiceResult.Conflict("Hồ sơ không còn ở trạng thái chờ duyệt.");
        if (decision == "APPROVED" && !await Db.Users.AsNoTracking().AnyAsync(u => u.Id == factory.OwnerId && u.IsActive && u.Role == "FACTORY", ct))
            return ServiceResult.Conflict("Tài khoản nhà máy không còn hoạt động.");
        if (decision == "APPROVED" && (!attachments.IsOwnedUrl(factory.BusinessLicenseUrl, factory.OwnerId) ||
            string.IsNullOrWhiteSpace(factory.BusinessLicenseUrl) ||
            (factory.EnvironmentalLicenseUrl != null && !attachments.IsOwnedUrl(factory.EnvironmentalLicenseUrl, factory.OwnerId))))
            return ServiceResult.Conflict("Giấy phép kinh doanh không còn hợp lệ; yêu cầu nhà máy nộp lại.");
        factory.VerificationStatus = decision;
        factory.VerificationReviewedAt = DateTime.UtcNow;
        factory.VerificationReviewedBy = actorId;
        factory.VerificationReason = decision == "REJECTED" ? reason : null;
        Db.AuditLogs.Add(new AuditLog { UserId = actorId, Action = "REVIEW_FACTORY_VERIFICATION",
            EntityName = "Factory", EntityId = factory.Id,
            OldData = JsonSerializer.Serialize(new { Status = "SUBMITTED" }),
            NewData = JsonSerializer.Serialize(new { Status = decision, Reason = factory.VerificationReason }) });
        Db.Notifications.Add(new Notification { UserId = factory.OwnerId, Category = "FACTORY",
            TargetType = "PROFILE", TargetId = factory.Id,
            Title = decision == "APPROVED" ? "Hồ sơ nhà máy đã được xác minh" : "Hồ sơ nhà máy cần bổ sung",
            Message = decision == "APPROVED" ? "Admin RETRACK đã duyệt hồ sơ; bạn có thể bắt đầu giao dịch với kho."
                : $"Admin RETRACK từ chối hồ sơ: {reason}" });
        await Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult.Success("Đã lưu kết quả duyệt hồ sơ nhà máy.");
    }

    private async Task RequireAdmin(Guid actorId, CancellationToken ct)
    {
        if (!await Db.Users.AsNoTracking().AnyAsync(u => u.Id == actorId && u.IsActive && u.Role == "ADMIN", ct))
            throw new UnauthorizedAccessException("Không có quyền duyệt hồ sơ nhà máy.");
    }
}
