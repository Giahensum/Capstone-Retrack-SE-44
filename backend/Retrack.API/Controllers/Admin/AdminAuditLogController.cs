using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.Services;
using Retrack.API.Services.Admin;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Controllers.Admin;

/// <summary>
/// UC-7.6 — Xem, lọc và xuất Audit Logs
/// </summary>
[ApiController]
[Route("api/admin/audit-logs")]
[Authorize(Roles = "ADMIN")]
public class AdminAuditLogController : ControllerBase
{
    private readonly IAdminAuditService _audit;

    public AdminAuditLogController(IAdminAuditService audit) => _audit = audit;

    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] AuditLogFilterDto filter,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _audit.SearchAsync(filter, page, pageSize, ct);
        return Ok(ApiResponse<AuditLogPageDto>.Ok(result));
    }

    /// <summary>Đối tượng, hành động và người thực hiện đang có trong nhật ký, dùng cho bộ lọc.</summary>
    [HttpGet("entities")]
    public async Task<IActionResult> Entities(CancellationToken ct) =>
        Ok(ApiResponse<AuditLogOptionsDto>.Ok(await _audit.GetOptionsAsync(ct)));

    /// <summary>Xuất CSV theo bộ lọc (tối đa 5000 dòng mới nhất). Mỗi lần xuất tự ghi một dòng AUDIT_EXPORT.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] AuditLogFilterDto filter, CancellationToken ct)
    {
        var actorId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var file = await _audit.ExportAsync(filter, actorId, ct);
        Response.Headers["X-Audit-Row-Count"] = file.RowCount.ToString();
        Response.Headers["X-Audit-Truncated"] = file.Truncated ? "true" : "false";
        Response.Headers.CacheControl = "no-store";
        return File(file.Content, "text/csv; charset=utf-8", file.FileName);
    }
}
