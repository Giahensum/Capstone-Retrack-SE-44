using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Services.Shared;

namespace Retrack.API.Services.Factory;

public sealed record FactoryVerificationItem(Guid Id, string CompanyName, string? TaxCode, string Address,
    string? BusinessLicenseUrl, string? EnvironmentalLicenseUrl, string? ContactPhone,
    string Status, DateTime? SubmittedAt, DateTime? ReviewedAt, string? ReviewReason);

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

    public async Task<PagedResult<FactoryVerificationItem>> ListAsync(Guid actorId, int page, int pageSize, string? status, CancellationToken ct)
    {
        await RequireAdmin(actorId, ct);
        if (page < 1 || pageSize is < 1 or > 100) throw new ArgumentException("Phân trang không hợp lệ.");
        if (status is not (null or "SUBMITTED" or "APPROVED" or "REJECTED")) throw new ArgumentException("Trạng thái không hợp lệ.");
        var source = Db.Factories.AsNoTracking().Where(f => f.VerificationStatus == "SUBMITTED" ||
            f.VerificationStatus == "APPROVED" || f.VerificationStatus == "REJECTED");
        if (status != null) source = source.Where(f => f.VerificationStatus == status);
        var total = await source.CountAsync(ct);
        var items = await source.OrderByDescending(f => f.VerificationSubmittedAt).ThenBy(f => f.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(f => new FactoryVerificationItem(f.Id, f.Name, f.TaxCode, f.Address,
                f.BusinessLicenseUrl, f.EnvironmentalLicenseUrl, f.ContactPhone,
                f.VerificationStatus!, f.VerificationSubmittedAt, f.VerificationReviewedAt, f.VerificationReason))
            .ToListAsync(ct);
        return new PagedResult<FactoryVerificationItem> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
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
