using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.DTOs.Admin;
namespace Retrack.API.Repositories;

public sealed class DepotVerificationRepository(AppDbContext db) : IDepotVerificationRepository
{
    public async Task LockOwnerAsync(Guid id) => await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {id} FOR UPDATE").LoadAsync();
    public Task<int> CountDepotsAsync(Guid ownerId) => db.Depots.CountAsync(d => d.OwnerId == ownerId);
    public Task<Depot?> FindDepotAsync(Guid id) => db.Depots.SingleOrDefaultAsync(x => x.Id == id);
    public void AddDepot(Depot depot) => db.Depots.Add(depot);
    public async Task LockDepotAsync(Guid id)
    {
        var depot = await db.Depots.FromSqlInterpolated($"SELECT * FROM depots WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync();
        if (depot != null) await db.Entry(depot).ReloadAsync();
    }
    public Task<bool> ActiveAdminAsync(Guid id) => db.Users.AnyAsync(x => x.Id == id && x.Role == "ADMIN" && x.IsActive);
    public async Task<DepotVerificationSubmission?> FindAsync(Guid id, bool includeDocuments = false)
    {
        var query = db.DepotVerificationSubmissions.AsQueryable();
        if (includeDocuments) query = query.Include(x => x.Documents);
        var row = await query.SingleOrDefaultAsync(x => x.Id == id);
        if (row != null) await db.Entry(row).ReloadAsync();
        return row;
    }
    public Task<bool> HasPendingAsync(Guid id) => db.DepotVerificationSubmissions.AnyAsync(x => x.DepotId == id && x.Status == "SUBMITTED");
    public Task<int> RecentCountAsync(Guid id) => db.DepotVerificationSubmissions.CountAsync(x => x.DepotId == id && x.SubmittedAt > DateTime.UtcNow.AddDays(-1));
    public void Add(DepotVerificationSubmission submission) => db.DepotVerificationSubmissions.Add(submission);
    public void AddNotice(Notification notice) => db.Notifications.Add(notice);
    public Task<PagedResult<VerificationSubmissionDto>> ListAsync(Guid? depotId, DepotQuery query)
    {
        var source = db.DepotVerificationSubmissions.AsNoTracking().Where(x => depotId == null || x.DepotId == depotId);
        if (!string.IsNullOrEmpty(query.Status)) source = source.Where(x => x.Status == query.Status);
        // Tìm kiếm, sắp cũ nhất trước và thông tin bổ sung chỉ áp dụng cho hàng đợi Admin (depotId == null).
        var admin = depotId == null;
        if (admin && !string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = AdminVerificationRules.ContainsPattern(query.Search);
            source = source.Where(x => EF.Functions.ILike(x.DepotName, pattern, "\\")
                || x.TaxCode != null && EF.Functions.ILike(x.TaxCode, pattern, "\\"));
        }
        var ordered = admin && query.Sort == "oldest"
            ? source.OrderBy(x => x.SubmittedAt).ThenBy(x => x.Id)
            : source.OrderByDescending(x => x.SubmittedAt).ThenBy(x => x.Id);
        return DepotRepositoryPage.ReadAsync(ordered
            .Select(x => new VerificationSubmissionDto(x.Id, x.DepotId, x.DepotName, x.Status, x.Note, x.SubmittedAt,
                x.ReviewedAt, x.ReviewReason, x.Documents.OrderBy(d => d.Id).Select(d => new VerificationFileDto(d.Id, d.Name, d.ContentType, d.ByteSize ?? d.Content.Length, d.Kind, d.ScanStatus, d.ScannedAt)).ToList(), x.DepotAddress, x.TaxCode,
                admin ? db.Users.Where(u => u.Id == x.ReviewedBy).Select(u => u.FullName).FirstOrDefault() : null,
                admin ? db.Users.Where(u => u.Id == x.Depot.OwnerId).Select(u => u.FullName).FirstOrDefault() : null,
                admin ? x.Depot.ContactPhone : null)), query);
    }
    // Đếm theo lượt nộp, khớp với danh sách hàng đợi (mỗi dòng là một lượt nộp).
    public async Task<VerificationSummaryDto> SummaryAsync(DateTime overdueBefore)
    {
        var counts = await db.DepotVerificationSubmissions.AsNoTracking().GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync();
        int Of(string status) => counts.Where(x => x.Status == status).Sum(x => x.Count);
        var overdue = await db.DepotVerificationSubmissions.CountAsync(x => x.Status == "SUBMITTED" && x.SubmittedAt < overdueBefore);
        return new(Of("SUBMITTED"), Of("APPROVED"), Of("REJECTED"), counts.Sum(x => x.Count), overdue);
    }
    public async Task<List<VerificationHistoryDto>?> HistoryAsync(Guid submissionId)
    {
        var depotId = await db.DepotVerificationSubmissions.AsNoTracking()
            .Where(x => x.Id == submissionId).Select(x => (Guid?)x.DepotId).SingleOrDefaultAsync();
        if (depotId == null) return null;
        return await db.DepotVerificationSubmissions.AsNoTracking()
            .Where(x => x.DepotId == depotId && x.Status != "SUBMITTED")
            .OrderByDescending(x => x.ReviewedAt).ThenBy(x => x.Id).Take(AdminVerificationRules.HistoryLimit)
            .Select(x => new VerificationHistoryDto(x.Id, x.Status, x.SubmittedAt, x.ReviewedAt,
                db.Users.Where(u => u.Id == x.ReviewedBy).Select(u => u.FullName).FirstOrDefault(), x.ReviewReason))
            .ToListAsync();
    }
    public Task<Guid?> FileOwnerAsync(Guid id) => db.DepotVerificationDocuments.AsNoTracking()
        .Where(x => x.Id == id).Select(x => (Guid?)x.Submission.Depot.OwnerId).SingleOrDefaultAsync();
    // Kiểm tra lại quyền trong chính truy vấn đọc byte để không tải hồ sơ của chủ kho khác.
    public Task<DepotVerificationDocument?> FileAsync(Guid id, Guid actor) => db.DepotVerificationDocuments.AsNoTracking()
        .Where(x => x.Id == id && db.Users.Any(u => u.Id == actor && u.IsActive &&
            (u.Role == "ADMIN" || (u.Role == "DEPOT_OWNER" && x.Submission.Depot.OwnerId == actor))))
        .SingleOrDefaultAsync();
}
