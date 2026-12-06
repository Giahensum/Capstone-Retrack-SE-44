using System.Globalization;
using System.Linq.Expressions;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Services.Admin;

public interface IAdminAuditService
{
    Task<AuditLogPageDto> SearchAsync(AuditLogFilterDto filter, int page, int pageSize, CancellationToken ct = default);
    Task<AuditLogOptionsDto> GetOptionsAsync(CancellationToken ct = default);
    Task<AuditExportFileDto> ExportAsync(AuditLogFilterDto filter, Guid actorId, CancellationToken ct = default);
}

/// <summary>UC-7.6: đọc, lọc và xuất nhật ký. Mọi dữ liệu cũ/mới ra khỏi service đều đã qua <see cref="AdminAuditRedactor"/>.</summary>
public class AdminAuditService : IAdminAuditService
{
    public const int MaxPageSize = 100;
    public const int MaxExportRows = 5000;
    public const int MaxSearchLength = 100;
    /// <summary>Số dòng khớp thô tối đa được đối chiếu lại sau khi che trong một lần tìm.</summary>
    public const int DefaultSearchScanLimit = 20_000;
    public const string ExportAction = "AUDIT_EXPORT";
    public const string ExportEntity = "AuditLog";
    private const int MaxActors = 500;

    private readonly AppDbContext _db;
    private readonly int _scanLimit;

    public AdminAuditService(AppDbContext db) : this(db, DefaultSearchScanLimit) { }
    public AdminAuditService(AppDbContext db, int searchScanLimit) { _db = db; _scanLimit = searchScanLimit; }

    public async Task<AuditLogPageDto> SearchAsync(AuditLogFilterDto filter, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var skip = (page - 1) * pageSize;
        var term = CleanSearch(filter.Search);
        var query = Filtered(filter, term);

        if (term == null)
        {
            var total = await query.CountAsync(ct);
            var items = await Project(Ordered(query).Skip(skip).Take(pageSize)).ToListAsync(ct);
            return Page(items, total, page, pageSize, false);
        }

        var (ids, truncated) = await VisibleMatchesAsync(query, term, ct);
        var pageIds = ids.Skip(skip).Take(pageSize).ToList();
        var rows = pageIds.Count == 0
            ? new List<AuditLogDto>()
            : await Project(Ordered(_db.AuditLogs.AsNoTracking().Where(a => pageIds.Contains(a.Id)))).ToListAsync(ct);
        return Page(rows, ids.Count, page, pageSize, truncated);
    }

    public async Task<AuditLogOptionsDto> GetOptionsAsync(CancellationToken ct = default)
    {
        var pairs = await _db.AuditLogs.AsNoTracking()
            .Select(a => new { a.EntityName, a.Action }).Distinct().ToListAsync(ct);
        var entities = pairs.GroupBy(p => p.EntityName, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new AuditEntityOptionDto(g.Key, g.Select(x => x.Action).OrderBy(x => x, StringComparer.Ordinal).ToList()))
            .ToList();
        var actions = pairs.Select(p => p.Action).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var actors = await _db.Users.AsNoTracking()
            .Where(u => _db.AuditLogs.Any(a => a.UserId == u.Id))
            .OrderBy(u => u.FullName).ThenBy(u => u.Id).Take(MaxActors)
            .Select(u => new AuditActorDto(u.Id, u.FullName, u.Role))
            .ToListAsync(ct);
        return new AuditLogOptionsDto(entities, actions, actors);
    }

    public async Task<AuditExportFileDto> ExportAsync(AuditLogFilterDto filter, Guid actorId, CancellationToken ct = default)
    {
        var term = CleanSearch(filter.Search);
        var query = Filtered(filter, term);
        List<AuditLogDto> rows;
        bool truncated;

        if (term == null)
        {
            // Lấy dư một dòng để biết còn dữ liệu ngoài giới hạn.
            rows = await Project(Ordered(query).Take(MaxExportRows + 1)).ToListAsync(ct);
            truncated = rows.Count > MaxExportRows;
            if (truncated) rows.RemoveAt(rows.Count - 1);
        }
        else
        {
            var (ids, scanTruncated) = await VisibleMatchesAsync(query, term, ct);
            truncated = scanTruncated || ids.Count > MaxExportRows;
            var selected = ids.Take(MaxExportRows).ToList();
            rows = selected.Count == 0
                ? new List<AuditLogDto>()
                : await Project(Ordered(_db.AuditLogs.AsNoTracking().Where(a => selected.Contains(a.Id)))).ToListAsync(ct);
        }

        foreach (var row in rows) Redact(row);
        var content = AdminAuditCsv.Build(rows);
        var now = DateTime.UtcNow;

        // Ghi dấu vết trước khi trả file: không ghi được thì không có file.
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = actorId,
            Action = ExportAction,
            EntityName = ExportEntity,
            CreatedAt = now,
            NewData = JsonSerializer.Serialize(new
            {
                filters = new
                {
                    userId = filter.UserId,
                    action = Clean(filter.Action),
                    entityName = Clean(filter.EntityName),
                    from = filter.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    to = filter.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    search = AdminAuditRedactor.RedactSearchTerm(term)
                },
                rowCount = rows.Count,
                truncated
            }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
        });
        await _db.SaveChangesAsync(ct);

        var fileName = $"audit-logs-{now.AddHours(7).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.csv";
        return new AuditExportFileDto(content, fileName, rows.Count, truncated);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? CleanSearch(string? search)
    {
        var term = Clean(search);
        if (term == null) return null;
        if (term.Length > MaxSearchLength) throw new ArgumentException($"Từ khóa tìm kiếm tối đa {MaxSearchLength} ký tự.");
        if (term.Contains('\0')) throw new ArgumentException("Từ khóa tìm kiếm không hợp lệ.");
        return term;
    }

    private IQueryable<AuditLog> Filtered(AuditLogFilterDto filter, string? term)
    {
        ValidateDate(filter.From);
        ValidateDate(filter.To);
        if (filter.From > filter.To) throw new ArgumentException("Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.");

        var query = _db.AuditLogs.AsNoTracking();
        if (filter.UserId is { } userId) query = query.Where(a => a.UserId == userId);
        if (Clean(filter.Action) is { } action) query = query.Where(a => a.Action == action);
        if (Clean(filter.EntityName) is { } entity) query = query.Where(a => a.EntityName == entity);
        if (filter.From is { } from)
        {
            var start = VietnamStartUtc(from);
            query = query.Where(a => a.CreatedAt >= start);
        }
        if (filter.To is { } to)
        {
            var end = VietnamStartUtc(to.AddDays(1));
            query = query.Where(a => a.CreatedAt < end);
        }
        if (term != null) query = query.Where(RawContains(term));
        return query;
    }

    private static void ValidateDate(DateOnly? date)
    {
        if (date is { Year: < 2000 or > 9000 }) throw new ArgumentException("Ngày lọc không hợp lệ.");
    }

    private static DateTime VietnamStartUtc(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);

    private static IOrderedQueryable<AuditLog> Ordered(IQueryable<AuditLog> query) =>
        query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id);

    private static IQueryable<AuditLogDto> Project(IQueryable<AuditLog> query) => query.Select(a => new AuditLogDto
    {
        Id = a.Id,
        UserId = a.UserId,
        UserName = a.User == null ? null : a.User.FullName,
        Action = a.Action,
        EntityName = a.EntityName,
        EntityId = a.EntityId,
        OldData = a.OldData,
        NewData = a.NewData,
        CreatedAt = a.CreatedAt
    });

    private static AuditLogDto Redact(AuditLogDto row)
    {
        row.OldData = AdminAuditRedactor.Redact(row.OldData);
        row.NewData = AdminAuditRedactor.Redact(row.NewData);
        return row;
    }

    private static AuditLogPageDto Page(List<AuditLogDto> items, int total, int page, int pageSize, bool truncated) => new()
    {
        Items = items.Select(Redact).ToList(),
        TotalCount = total,
        Page = page,
        PageSize = pageSize,
        SearchTruncated = truncated
    };

    /// <summary>
    /// Database lọc thô bằng ILIKE, sau đó chỉ giữ dòng mà phần ĐÃ CHE vẫn chứa từ khóa.
    /// Nếu chỉ lọc thô, người tìm có thể dò ra giá trị bị che qua việc dòng có xuất hiện hay không.
    /// </summary>
    private async Task<(List<Guid> Ids, bool Truncated)> VisibleMatchesAsync(IQueryable<AuditLog> query, string term, CancellationToken ct)
    {
        var ids = new List<Guid>();
        var scanned = 0;
        var candidates = Ordered(query).Select(a => new { a.Id, a.OldData, a.NewData }).Take(_scanLimit + 1);
        await foreach (var row in candidates.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (++scanned > _scanLimit) return (ids, true);
            if (Visible(row.OldData, term) || Visible(row.NewData, term)) ids.Add(row.Id);
        }
        return (ids, false);
    }

    private static bool Visible(string? raw, string term) =>
        AdminAuditRedactor.Redact(raw)?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;

    private static Expression<Func<AuditLog, bool>> RawContains(string term)
    {
        // JSON ghi bằng System.Text.Json mặc định lưu tiếng Việt dạng \uXXXX nên phải tìm cả dạng đã mã hóa.
        // ILIKE không đổi hoa/thường bên trong mã đó, vì vậy sinh thêm biến thể chữ thường, HOA và Viết Hoa Đầu Từ.
        var lower = term.ToLowerInvariant();
        var cases = new[] { term, lower, term.ToUpperInvariant(), CultureInfo.InvariantCulture.TextInfo.ToTitleCase(lower) };
        var patterns = cases
            .SelectMany(v => new[] { v, JavaScriptEncoder.Default.Encode(v), JavaScriptEncoder.UnsafeRelaxedJsonEscaping.Encode(v) })
            .Distinct(StringComparer.Ordinal)
            .Select(v => "%" + EscapeLike(v) + "%");

        var parameter = Expression.Parameter(typeof(AuditLog), "a");
        Expression? body = null;
        foreach (var pattern in patterns)
        {
            var match = Matches(pattern);
            var replaced = new Swap(match.Parameters[0], parameter).Visit(match.Body)!;
            body = body == null ? replaced : Expression.OrElse(body, replaced);
        }
        return Expression.Lambda<Func<AuditLog, bool>>(body!, parameter);
    }

    private static Expression<Func<AuditLog, bool>> Matches(string pattern) => a =>
        (a.OldData != null && EF.Functions.ILike(a.OldData, pattern, "\\")) ||
        (a.NewData != null && EF.Functions.ILike(a.NewData, pattern, "\\"));

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private sealed class Swap(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
