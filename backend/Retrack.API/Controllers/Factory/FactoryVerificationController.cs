using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Retrack.API.Controllers.Shared;
using Retrack.API.DTOs;
using Retrack.API.Services.Factory;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Controllers.Factory;

[ApiController, Route("api/factory/verification"), Authorize(Roles = "FACTORY")]
public sealed class FactoryVerificationController(FactoryVerificationService service) : ControllerBase
{
    [HttpPost("submit")]
    [EnableRateLimiting(Retrack.API.Helpers.VerificationRateLimits.Upload)]
    public async Task<IActionResult> Submit(CancellationToken ct) =>
        this.ToActionResult(await service.SubmitAsync(UserId, ct));

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

[ApiController, Route("api/admin/factory-verifications"), Authorize(Roles = "ADMIN")]
public sealed class AdminFactoryVerificationController(FactoryVerificationService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? search = null, [FromQuery] string? sort = null,
        CancellationToken ct = default) =>
        Ok(ApiResponse<PagedResult<FactoryVerificationItem>>.Ok(await service.ListAsync(UserId, page, pageSize, status, ct, search, sort)));

    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct) =>
        Ok(ApiResponse<VerificationSummaryDto>.Ok(await service.SummaryAsync(UserId, ct)));

    [HttpGet("{factoryId:guid}/history")]
    public async Task<IActionResult> History(Guid factoryId, CancellationToken ct) =>
        Ok(ApiResponse<List<VerificationHistoryDto>>.Ok(await service.HistoryAsync(UserId, factoryId, ct)));

    [HttpPatch("{factoryId:guid}")]
    public async Task<IActionResult> Review(Guid factoryId, FactoryVerificationDecision request, CancellationToken ct) =>
        this.ToActionResult(await service.ReviewAsync(UserId, factoryId, request.Decision, request.Reason, ct));

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

public sealed record FactoryVerificationDecision(string Decision, string? Reason);
