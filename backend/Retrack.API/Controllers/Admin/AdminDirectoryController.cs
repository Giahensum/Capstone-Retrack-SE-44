using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.Services;
using Retrack.API.Services.Admin;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Controllers.Admin;

/// <summary>Quản lý kho vựa và nhà máy: danh sách, chi tiết, khóa/mở tài khoản chủ.</summary>
[ApiController, Authorize(Roles = "ADMIN"), Route("api/admin")]
public sealed class AdminDirectoryController(IAdminDirectoryService service) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("depots")]
    public async Task<IActionResult> Depots([FromQuery] AdminDirectoryQuery query) =>
        Ok(ApiResponse<PagedResult<AdminDepotListItemDto>>.Ok(await service.DepotsAsync(query)));

    [HttpGet("depots/summary")]
    public async Task<IActionResult> DepotSummary() => Ok(ApiResponse<AdminDepotSummaryDto>.Ok(await service.DepotSummaryAsync()));

    [HttpGet("depots/{id:guid}")]
    public async Task<IActionResult> Depot(Guid id) => Ok(ApiResponse<AdminDepotDetailDto>.Ok(await service.DepotAsync(id)));

    [HttpPatch("depots/{id:guid}/owner-status")]
    public async Task<IActionResult> SetDepotOwner(Guid id, [FromBody] AdminDirectoryStatusDto body) =>
        Ok(ApiResponse<AdminDepotDetailDto>.Ok(await service.SetDepotOwnerActiveAsync(id, body.IsActive!.Value, Actor),
            body.IsActive.Value ? "Đã mở khóa tài khoản chủ kho." : "Đã khóa tài khoản chủ kho."));

    [HttpGet("factories")]
    public async Task<IActionResult> Factories([FromQuery] AdminDirectoryQuery query) =>
        Ok(ApiResponse<PagedResult<AdminFactoryListItemDto>>.Ok(await service.FactoriesAsync(query)));

    [HttpGet("factories/summary")]
    public async Task<IActionResult> FactorySummary() => Ok(ApiResponse<AdminFactorySummaryDto>.Ok(await service.FactorySummaryAsync()));

    [HttpGet("factories/{id:guid}")]
    public async Task<IActionResult> Factory(Guid id) => Ok(ApiResponse<AdminFactoryDetailDto>.Ok(await service.FactoryAsync(id)));

    [HttpPatch("factories/{id:guid}/owner-status")]
    public async Task<IActionResult> SetFactoryOwner(Guid id, [FromBody] AdminDirectoryStatusDto body) =>
        Ok(ApiResponse<AdminFactoryDetailDto>.Ok(await service.SetFactoryOwnerActiveAsync(id, body.IsActive!.Value, Actor),
            body.IsActive.Value ? "Đã mở khóa tài khoản chủ nhà máy." : "Đã khóa tài khoản chủ nhà máy."));
}
