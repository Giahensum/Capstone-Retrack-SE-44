using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Services.Depot;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Services.Admin;

public interface IAdminDirectoryService
{
    Task<PagedResult<AdminDepotListItemDto>> DepotsAsync(AdminDirectoryQuery query);
    Task<AdminDepotSummaryDto> DepotSummaryAsync();
    Task<AdminDepotDetailDto> DepotAsync(Guid id);
    Task<AdminDepotDetailDto> SetDepotOwnerActiveAsync(Guid depotId, bool isActive, Guid actorId);

    Task<PagedResult<AdminFactoryListItemDto>> FactoriesAsync(AdminDirectoryQuery query);
    Task<AdminFactorySummaryDto> FactorySummaryAsync();
    Task<AdminFactoryDetailDto> FactoryAsync(Guid id);
    Task<AdminFactoryDetailDto> SetFactoryOwnerActiveAsync(Guid factoryId, bool isActive, Guid actorId);
}

/// <summary>
/// Danh bạ kho vựa và nhà máy cho Admin. Chỉ đọc, ngoại trừ khóa/mở tài khoản chủ
/// (đi qua <see cref="IAdminService.SetUserActiveAsync"/> để dùng chung quy tắc và nhật ký audit).
/// </summary>
public sealed class AdminDirectoryService(AppDbContext db, IAdminService admin, TimeProvider clock) : IAdminDirectoryService
{
    /// <summary>Gói còn hạn nhưng hết trong số ngày này được coi là "sắp hết hạn".</summary>
    public const int ExpiringWindowDays = 7;
    /// <summary>Cửa sổ đếm "đơn gần đây" trong ngăn chi tiết.</summary>
    public const int RecentWindowDays = 30;
    private const int MaxSiblings = 20;

    private static readonly string[] VerificationStates = ["UNVERIFIED", "SUBMITTED", "APPROVED", "REJECTED"];
    private static readonly string[] SubscriptionStates = ["ACTIVE", "EXPIRING", "EXPIRED", "NONE"];
    // Đơn thu gom chưa kết thúc: mọi trạng thái khác hai trạng thái này.
    private static readonly string[] ClosedPickupStates = ["DONE", "CANCELLED"];
    // Lô chưa vào luồng đơn (nháp, đang rao) hoặc đã kết thúc. COMPLETED của luồng quyết toán mới còn chờ kho xác nhận tiền.
    private static readonly string[] NotRunningBatchStates = ["DRAFT", "LISTED", "MARKETPLACE", "PAID", "RETURNED", "CANCELLED", "REJECTED"];

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ── Kho vựa ────────────────────────────────────────────────────

    public async Task<PagedResult<AdminDepotListItemDto>> DepotsAsync(AdminDirectoryQuery query)
    {
        Validate(query, allowSubscription: true);
        var now = Now;
        var source = db.Depots.AsNoTracking();
        if (Pattern(query.Search) is { } pattern)
            source = source.Where(d => EF.Functions.ILike(d.Name, pattern, "\\") || EF.Functions.ILike(d.Owner.FullName, pattern, "\\")
                || EF.Functions.ILike(d.Owner.Phone, pattern, "\\") || d.ContactPhone != null && EF.Functions.ILike(d.ContactPhone, pattern, "\\"));
        if (!string.IsNullOrEmpty(query.Verification)) source = source.Where(d => d.VerificationStatus == query.Verification);
        if (!string.IsNullOrEmpty(query.OwnerStatus))
        {
            var active = query.OwnerStatus == "ACTIVE";
            source = source.Where(d => d.Owner.IsActive == active);
        }
        if (!string.IsNullOrEmpty(query.Subscription)) source = source.Where(SubscriptionFilter(query.Subscription, now));

        var total = await source.CountAsync();
        var rows = await source.OrderBy(d => d.Name).ThenBy(d => d.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(d => new
            {
                d.Id, d.Name, d.Address, d.TaxCode, d.ContactPhone, d.VerificationStatus, d.OwnerId,
                OwnerName = d.Owner.FullName, OwnerPhone = d.Owner.Phone, OwnerIsActive = d.Owner.IsActive, d.CreatedAt
            }).ToListAsync();
        var ids = rows.Select(x => x.Id).ToArray();
        var subscriptions = await db.DepotSubscriptions.AsNoTracking().Where(s => ids.Contains(s.DepotId)).ToDictionaryAsync(s => s.DepotId);
        return new()
        {
            Items = rows.Select(x =>
            {
                var state = Classify(subscriptions.GetValueOrDefault(x.Id), now);
                return new AdminDepotListItemDto(x.Id, x.Name, x.Address, x.TaxCode, x.ContactPhone, x.VerificationStatus,
                    x.OwnerId, x.OwnerName, x.OwnerPhone, x.OwnerIsActive, state.Status, state.IsTrial, state.AccessUntil, x.CreatedAt);
            }).ToList(),
            TotalCount = total, Page = query.Page, PageSize = query.PageSize
        };
    }

    public async Task<AdminDepotSummaryDto> DepotSummaryAsync()
    {
        var now = Now;
        var depots = db.Depots.AsNoTracking();
        return new(
            await depots.CountAsync(),
            await depots.CountAsync(d => d.VerificationStatus == "APPROVED"),
            await depots.CountAsync(d => d.VerificationStatus == "SUBMITTED"),
            await depots.CountAsync(d => !d.Owner.IsActive),
            await depots.CountAsync(SubscriptionFilter("ACTIVE", now)),
            await depots.CountAsync(SubscriptionFilter("EXPIRING", now)),
            await depots.CountAsync(SubscriptionFilter("EXPIRED", now)),
            await depots.CountAsync(SubscriptionFilter("NONE", now)),
            await SubscriptionEnabledAsync());
    }

    public async Task<AdminDepotDetailDto> DepotAsync(Guid id)
    {
        var now = Now;
        var since = now.AddDays(-RecentWindowDays);
        var depot = await db.Depots.AsNoTracking().Where(d => d.Id == id).Select(d => new
        {
            d.Id, d.Name, d.Address, d.TaxCode, d.ContactPhone, d.Description, d.Rating, d.CreatedAt, d.VerificationStatus, d.OwnerId,
            Owner = new AdminDirectoryOwnerDto(d.Owner.Id, d.Owner.FullName, d.Owner.Email, d.Owner.Phone, d.Owner.IsActive, d.Owner.CreatedAt)
        }).SingleOrDefaultAsync() ?? throw new KeyNotFoundException("Không tìm thấy kho vựa.");

        var submission = await db.DepotVerificationSubmissions.AsNoTracking().Where(s => s.DepotId == id)
            .OrderByDescending(s => s.SubmittedAt).ThenBy(s => s.Id)
            .Select(s => new { s.SubmittedAt, s.ReviewedAt, s.ReviewReason, s.ReviewedBy }).FirstOrDefaultAsync();
        var verification = new AdminDirectoryVerificationDto(depot.VerificationStatus, submission?.SubmittedAt, submission?.ReviewedAt,
            await UserNameAsync(submission?.ReviewedBy), submission?.ReviewReason);

        var subscription = await db.DepotSubscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.DepotId == id);
        var state = Classify(subscription, now);
        var period = await db.DepotSubscriptionOrders.AsNoTracking()
            .Where(o => o.DepotId == id && o.Status == "PAID" && o.PeriodRevokedAt == null && o.PeriodStart <= now && o.PeriodEnd > now)
            .OrderByDescending(o => o.PeriodEnd).ThenBy(o => o.Id).Select(o => new { o.PeriodStart, o.PeriodEnd }).FirstOrDefaultAsync();
        var periodStart = period?.PeriodStart ?? (state.IsTrial ? subscription!.TrialStartedAt : null);
        var periodEnd = period?.PeriodEnd ?? (state.IsTrial ? subscription!.TrialEndsAt : null);

        var staff = await db.DepotStaffs.AsNoTracking().Where(s => s.DepotId == id && s.IsActive && s.User.IsActive)
            .GroupBy(s => s.StaffType).Select(g => new { Type = g.Key, Count = g.Count() }).ToListAsync();
        var partners = db.FactoryDepotPartnerships.AsNoTracking().Where(p => p.DepotId == id);
        var pickups = db.PickupRequests.AsNoTracking().Where(p => p.TargetDepotId == id);
        var batches = db.InventoryBatches.AsNoTracking().Where(b => b.DepotId == id);
        var others = await db.Depots.AsNoTracking().Where(d => d.OwnerId == depot.OwnerId && d.Id != id)
            .OrderBy(d => d.Name).ThenBy(d => d.Id).Take(MaxSiblings).Select(d => new AdminDirectorySiblingDto(d.Id, d.Name)).ToListAsync();

        return new(depot.Id, depot.Name, depot.Address, depot.TaxCode, depot.ContactPhone, depot.Description, depot.Rating, depot.CreatedAt,
            depot.Owner, verification,
            new(state.Status, state.IsTrial, periodStart, periodEnd, state.AccessUntil, await SubscriptionEnabledAsync()),
            staff.Where(s => s.Type == "DEPOT_EMPLOYEE").Sum(s => s.Count), staff.Where(s => s.Type == "DRIVER").Sum(s => s.Count),
            await partners.CountAsync(ApprovedPartner), await partners.CountAsync(ActiveContract(now)),
            RecentWindowDays,
            await pickups.CountAsync(p => p.CreatedAt >= since), await batches.CountAsync(b => b.CreatedAt >= since),
            await pickups.CountAsync(p => !ClosedPickupStates.Contains(p.Status)), await batches.CountAsync(RunningBatch),
            others);
    }

    public async Task<AdminDepotDetailDto> SetDepotOwnerActiveAsync(Guid depotId, bool isActive, Guid actorId)
    {
        var owner = await db.Depots.AsNoTracking().Where(d => d.Id == depotId)
            .Select(d => new { d.Owner.Id, d.Owner.Role, d.Owner.IsActive }).SingleOrDefaultAsync()
            ?? throw new KeyNotFoundException("Không tìm thấy kho vựa.");
        await SetOwnerActiveAsync(owner.Id, owner.Role, "DEPOT_OWNER", owner.IsActive, isActive, actorId);
        return await DepotAsync(depotId);
    }

    // ── Nhà máy ────────────────────────────────────────────────────

    public async Task<PagedResult<AdminFactoryListItemDto>> FactoriesAsync(AdminDirectoryQuery query)
    {
        Validate(query, allowSubscription: false);
        var now = Now;
        var source = db.Factories.AsNoTracking();
        if (Pattern(query.Search) is { } pattern)
            source = source.Where(f => EF.Functions.ILike(f.Name, pattern, "\\") || EF.Functions.ILike(f.Owner!.FullName, pattern, "\\")
                || EF.Functions.ILike(f.Owner!.Phone, pattern, "\\") || f.ContactPhone != null && EF.Functions.ILike(f.ContactPhone, pattern, "\\"));
        if (!string.IsNullOrEmpty(query.Verification))
        {
            // Hồ sơ cũ chưa có trạng thái được coi là đã duyệt (giống luồng xác minh Factory).
            var includeLegacy = query.Verification == "APPROVED";
            source = source.Where(f => f.VerificationStatus == query.Verification || includeLegacy && f.VerificationStatus == null);
        }
        if (!string.IsNullOrEmpty(query.OwnerStatus))
        {
            var active = query.OwnerStatus == "ACTIVE";
            source = source.Where(f => f.Owner!.IsActive == active);
        }

        var total = await source.CountAsync();
        var approved = db.FactoryDepotPartnerships.Where(ApprovedPartner);
        var page = source.OrderBy(f => f.Name).ThenBy(f => f.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize);
        var rows = await page.Select(f => new
        {
            f.Id, f.Name, f.Address, f.TaxCode, f.ContactPhone, f.VerificationStatus, f.OwnerId,
            OwnerName = f.Owner!.FullName, OwnerPhone = f.Owner!.Phone, OwnerIsActive = f.Owner!.IsActive,
            f.AcceptedMaterialsCsv, f.CapacityKgPerMonth, f.CreatedAt,
            Partners = approved.Count(p => p.FactoryId == f.Id)
        }).ToListAsync();
        var ids = rows.Select(x => x.Id).ToArray();
        var contracts = await db.FactoryDepotPartnerships.AsNoTracking().Where(ActiveContract(now)).Where(p => ids.Contains(p.FactoryId))
            .GroupBy(p => p.FactoryId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return new()
        {
            Items = rows.Select(x => new AdminFactoryListItemDto(x.Id, x.Name, x.Address, x.TaxCode, x.ContactPhone,
                x.VerificationStatus ?? "APPROVED", x.OwnerId, x.OwnerName, x.OwnerPhone, x.OwnerIsActive,
                Materials(x.AcceptedMaterialsCsv), x.CapacityKgPerMonth, x.Partners, contracts.GetValueOrDefault(x.Id), x.CreatedAt)).ToList(),
            TotalCount = total, Page = query.Page, PageSize = query.PageSize
        };
    }

    public async Task<AdminFactorySummaryDto> FactorySummaryAsync()
    {
        var factories = db.Factories.AsNoTracking();
        return new(
            await factories.CountAsync(),
            await factories.CountAsync(f => f.VerificationStatus == "APPROVED" || f.VerificationStatus == null),
            await factories.CountAsync(f => f.VerificationStatus == "SUBMITTED"),
            await factories.CountAsync(f => !f.Owner!.IsActive),
            await db.FactoryDepotPartnerships.AsNoTracking().CountAsync(ActiveContract(Now)));
    }

    public async Task<AdminFactoryDetailDto> FactoryAsync(Guid id)
    {
        var now = Now;
        var since = now.AddDays(-RecentWindowDays);
        var factory = await db.Factories.AsNoTracking().Where(f => f.Id == id).Select(f => new
        {
            f.Id, f.Name, f.Address, f.IndustrialZone, f.TaxCode, f.ContactPhone, f.Rating, f.CreatedAt, f.OwnerId,
            f.VerificationStatus, f.VerificationSubmittedAt, f.VerificationReviewedAt, f.VerificationReviewedBy, f.VerificationReason,
            f.AcceptedMaterialsCsv, f.CapacityKgPerMonth, f.MinimumPurityPercent,
            HasBusinessLicense = f.BusinessLicenseUrl != null && f.BusinessLicenseUrl != "",
            HasEnvironmentalLicense = f.EnvironmentalLicenseUrl != null && f.EnvironmentalLicenseUrl != "",
            Owner = new AdminDirectoryOwnerDto(f.Owner!.Id, f.Owner.FullName, f.Owner.Email, f.Owner.Phone, f.Owner.IsActive, f.Owner.CreatedAt)
        }).SingleOrDefaultAsync() ?? throw new KeyNotFoundException("Không tìm thấy nhà máy.");

        var verification = new AdminDirectoryVerificationDto(factory.VerificationStatus ?? "APPROVED", factory.VerificationSubmittedAt,
            factory.VerificationReviewedAt, await UserNameAsync(factory.VerificationReviewedBy), factory.VerificationReason);
        var partners = db.FactoryDepotPartnerships.AsNoTracking().Where(p => p.FactoryId == id);
        var batches = db.InventoryBatches.AsNoTracking().Where(b => b.TargetFactoryId == id);
        var others = await db.Factories.AsNoTracking().Where(f => f.OwnerId == factory.OwnerId && f.Id != id)
            .OrderBy(f => f.Name).ThenBy(f => f.Id).Take(MaxSiblings).Select(f => new AdminDirectorySiblingDto(f.Id, f.Name)).ToListAsync();

        return new(factory.Id, factory.Name, factory.Address, factory.IndustrialZone, factory.TaxCode, factory.ContactPhone, factory.Rating,
            factory.CreatedAt, factory.Owner, verification,
            Materials(factory.AcceptedMaterialsCsv), factory.CapacityKgPerMonth, factory.MinimumPurityPercent,
            factory.HasBusinessLicense, factory.HasEnvironmentalLicense,
            await partners.CountAsync(ApprovedPartner), await partners.CountAsync(ActiveContract(now)),
            RecentWindowDays, await batches.CountAsync(b => b.CreatedAt >= since), await batches.CountAsync(RunningBatch),
            others);
    }

    public async Task<AdminFactoryDetailDto> SetFactoryOwnerActiveAsync(Guid factoryId, bool isActive, Guid actorId)
    {
        var owner = await db.Factories.AsNoTracking().Where(f => f.Id == factoryId)
            .Select(f => new { f.Owner!.Id, f.Owner.Role, f.Owner.IsActive }).SingleOrDefaultAsync()
            ?? throw new KeyNotFoundException("Không tìm thấy nhà máy.");
        await SetOwnerActiveAsync(owner.Id, owner.Role, "FACTORY", owner.IsActive, isActive, actorId);
        return await FactoryAsync(factoryId);
    }

    // ── Dùng chung ─────────────────────────────────────────────────

    private async Task SetOwnerActiveAsync(Guid ownerId, string ownerRole, string expectedRole, bool current, bool wanted, Guid actorId)
    {
        // Không để thao tác trên kho/nhà máy vô tình khóa một tài khoản Admin hay vai trò khác do dữ liệu liên kết sai.
        if (ownerRole != expectedRole)
            throw new InvalidOperationException("Tài khoản chủ không đúng vai trò. Hãy xử lý tại trang Người dùng.");
        // Gửi lại cùng một yêu cầu không ghi thêm nhật ký.
        if (current == wanted) return;
        await admin.SetUserActiveAsync(ownerId, wanted, actorId);
    }

    private async Task<string?> UserNameAsync(Guid? id) => id == null ? null
        : await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.FullName).SingleOrDefaultAsync();

    private async Task<bool> SubscriptionEnabledAsync()
    {
        var settings = await db.SystemConfigs.AsNoTracking().Where(c => c.ConfigKey == "BUSINESS_MODEL")
            .ToDictionaryAsync(c => c.ConfigKey, c => c.ConfigValue);
        return SubscriptionRules.Enabled(settings);
    }

    /// <summary>Phân loại gói; phải khớp với <see cref="SubscriptionFilter"/> (hạn đúng bằng hiện tại là đã hết).</summary>
    public static (string Status, bool IsTrial, DateTime? AccessUntil) Classify(DepotSubscription? s, DateTime now)
    {
        if (s == null || s.TrialStartedAt == null && s.TrialEndsAt == null && s.PaidUntil == null) return ("NONE", false, null);
        var until = s.PaidUntil > s.TrialEndsAt || s.TrialEndsAt == null ? s.PaidUntil : s.TrialEndsAt;
        var status = !(until > now) ? "EXPIRED" : until > now.AddDays(ExpiringWindowDays) ? "ACTIVE" : "EXPIRING";
        return (status, s.TrialEndsAt > now, until);
    }

    // Viết tường minh điều kiện NULL: phủ định phép so sánh với NULL trong SQL sẽ loại mất dòng.
    private Expression<Func<Models.Depot, bool>> SubscriptionFilter(string state, DateTime now)
    {
        var soon = now.AddDays(ExpiringWindowDays);
        var all = db.DepotSubscriptions;
        return state switch
        {
            "ACTIVE" => d => all.Any(s => s.DepotId == d.Id && (s.PaidUntil != null && s.PaidUntil > soon || s.TrialEndsAt != null && s.TrialEndsAt > soon)),
            "EXPIRING" => d => all.Any(s => s.DepotId == d.Id && (s.PaidUntil != null && s.PaidUntil > now || s.TrialEndsAt != null && s.TrialEndsAt > now)
                && (s.PaidUntil == null || s.PaidUntil <= soon) && (s.TrialEndsAt == null || s.TrialEndsAt <= soon)),
            "EXPIRED" => d => all.Any(s => s.DepotId == d.Id && (s.TrialStartedAt != null || s.TrialEndsAt != null || s.PaidUntil != null)
                && (s.PaidUntil == null || s.PaidUntil <= now) && (s.TrialEndsAt == null || s.TrialEndsAt <= now)),
            _ => d => !all.Any(s => s.DepotId == d.Id && (s.TrialStartedAt != null || s.TrialEndsAt != null || s.PaidUntil != null)),
        };
    }

    private static readonly Expression<Func<FactoryDepotPartnership, bool>> ApprovedPartner =
        p => p.Status == "APPROVED" && !p.BlockedByDepot && !p.BlockedByFactory;

    // Hợp đồng đang hiệu lực: quan hệ đã duyệt, không bị chặn, hợp đồng ACTIVE và còn trong thời hạn.
    private static Expression<Func<FactoryDepotPartnership, bool>> ActiveContract(DateTime now) =>
        p => p.Status == "APPROVED" && !p.BlockedByDepot && !p.BlockedByFactory && p.ContractStatus == "ACTIVE"
            && (p.ContractEffectiveAt == null || p.ContractEffectiveAt <= now) && (p.ContractExpiresAt == null || p.ContractExpiresAt > now);

    private static readonly Expression<Func<InventoryBatch, bool>> RunningBatch =
        b => !NotRunningBatchStates.Contains(b.Status) && !(b.Status == "COMPLETED" && b.SettlementWorkflowVersion == 0);

    private static IReadOnlyList<string> Materials(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void Validate(AdminDirectoryQuery query, bool allowSubscription)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100 || (long)(query.Page - 1) * query.PageSize > int.MaxValue)
            throw new ArgumentException("Phân trang không hợp lệ.");
        if (query.Search?.Length > 100) throw new ArgumentException("Từ khóa tìm kiếm tối đa 100 ký tự.");
        if (!string.IsNullOrEmpty(query.Verification) && !VerificationStates.Contains(query.Verification))
            throw new ArgumentException("Trạng thái xác minh không hợp lệ.");
        if (!string.IsNullOrEmpty(query.OwnerStatus) && query.OwnerStatus is not ("ACTIVE" or "LOCKED"))
            throw new ArgumentException("Tình trạng tài khoản chủ không hợp lệ.");
        if (!string.IsNullOrEmpty(query.Subscription) && (!allowSubscription || !SubscriptionStates.Contains(query.Subscription)))
            throw new ArgumentException("Trạng thái gói không hợp lệ.");
    }

    private static string? Pattern(string? search)
    {
        var text = search?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }
}
