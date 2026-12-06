using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Interfaces;
using VerificationRateLimits = Retrack.API.Helpers.VerificationRateLimits;
using Microsoft.AspNetCore.RateLimiting;
using Retrack.API.DTOs.Admin;
namespace Retrack.API.Controllers.Depot;

public sealed class SubmitDepotVerificationForm
{
    public Guid OperationId { get; set; }
    public string? Note { get; set; }
    public List<IFormFile> Files { get; set; } = [];
    public List<string>? FileKinds { get; set; }
}

[ApiController, Route("api/depot/verifications"), Authorize(Roles = "DEPOT_OWNER,ADMIN")]
public sealed class DepotVerificationController(DepotVerificationService service, IVerificationFileScanner scanner) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    [HttpGet("policy")]
    public IActionResult Policy() => Ok(ApiResponse<VerificationScanPolicy>.Ok(scanner.Policy));
    [HttpGet("/api/depot/owned/capacity"), Authorize(Roles = "DEPOT_OWNER")]
    public async Task<IActionResult> Capacity() => Ok(ApiResponse<CapacityDto>.Ok(await service.GetCapacityAsync(Actor)));
    [HttpPost("/api/depot/owned"), Authorize(Roles = "DEPOT_OWNER")]
    public async Task<IActionResult> Create(CreateDepotDto dto) => Ok(ApiResponse<DepotProfileDto>.Ok(await service.CreateDepotAsync(Actor, dto)));
    [HttpGet, Authorize(Roles = "DEPOT_OWNER")]
    public async Task<IActionResult> Mine(Guid depotId, [FromQuery] DepotQuery query) =>
        Ok(ApiResponse<PagedResult<VerificationSubmissionDto>>.Ok(await service.ListAsync(Actor, depotId, query)));
    [HttpPost, Authorize(Roles = "DEPOT_OWNER"), RequestSizeLimit(7 * 1024 * 1024), EnableRateLimiting(VerificationRateLimits.Upload)]
    public async Task<IActionResult> Submit(Guid depotId, [FromForm] SubmitDepotVerificationForm form) =>
        Ok(ApiResponse<Guid>.Ok(await service.SubmitAsync(Actor, depotId, form.OperationId, form.Note, form.Files, form.FileKinds, HttpContext.RequestAborted)));
    [HttpGet("/api/admin/depot-verifications"), Authorize(Roles = "ADMIN")]
    public async Task<IActionResult> Queue([FromQuery] DepotQuery query) =>
        Ok(ApiResponse<PagedResult<VerificationSubmissionDto>>.Ok(await service.ListAsync(Actor, null, query)));
    [HttpGet("/api/admin/depot-verifications/summary"), Authorize(Roles = "ADMIN")]
    public async Task<IActionResult> Summary() =>
        Ok(ApiResponse<VerificationSummaryDto>.Ok(await service.SummaryAsync(Actor)));
    [HttpGet("/api/admin/depot-verifications/{id:guid}/history"), Authorize(Roles = "ADMIN")]
    public async Task<IActionResult> History(Guid id) =>
        Ok(ApiResponse<List<VerificationHistoryDto>>.Ok(await service.HistoryAsync(Actor, id)));
    [HttpPatch("/api/admin/depot-verifications/{id:guid}"), Authorize(Roles = "ADMIN")]
    public async Task<IActionResult> Review(Guid id, VerificationReviewDto dto)
    {
        await service.ReviewAsync(Actor, id, dto); return Ok(ApiResponse<string>.Ok("Đã lưu kết quả duyệt hồ sơ."));
    }
    [HttpGet("documents/{id:guid}"), EnableRateLimiting(VerificationRateLimits.Download)]
    public async Task<IActionResult> Document(Guid id)
    {
        var document = await service.FileAsync(Actor, id, HttpContext.RequestAborted);
        Response.Headers.CacheControl = "no-store"; Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "sandbox; default-src 'none'; base-uri 'none'; form-action 'none'";
        return File(document.Content, document.ContentType, document.Name);
    }
}
