using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using RevenueReportDto = Retrack.API.DTOs.Depot.RevenueReportDto;
using Retrack.API.DTOs.Depot;
using Retrack.API.Services.Interfaces;
using Retrack.API.DTOs.Admin;
namespace Retrack.API.Controllers.Depot;

[ApiController, Route("api/depot/reports"), Authorize(Roles = "DEPOT_OWNER")]
public sealed class DepotReportController(IDepotReportService service) : ControllerBase
{
    private Guid OwnerId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    [HttpGet("costs/transactions")]
    public async Task<IActionResult> CostTransactions([FromQuery] Guid depotId, [FromQuery] PeriodQuery period, [FromQuery] DepotQuery query) =>
        Ok(ApiResponse<PagedResult<CostTransactionDto>>.Ok(await service.CostTransactionsAsync(OwnerId, depotId, period, query)));
    [HttpGet("costs")]
    public async Task<IActionResult> Costs([FromQuery] Guid depotId, [FromQuery] PeriodQuery period) =>
        Ok(ApiResponse<CostReportDto>.Ok(await service.CostReportAsync(OwnerId, depotId, period)));
    [HttpGet("revenue")]
    public async Task<IActionResult> Revenue([FromQuery] Guid depotId, [FromQuery] PeriodQuery period) =>
        Ok(ApiResponse<RevenueReportDto>.Ok(await service.RevenueAsync(OwnerId, depotId, period)));
    [HttpGet("staff")]
    public async Task<IActionResult> Staff([FromQuery] Guid depotId, [FromQuery] PeriodQuery period, [FromQuery] DepotQuery query) =>
        Ok(ApiResponse<PagedResult<StaffPerformanceDto>>.Ok(await service.PerformanceAsync(OwnerId, depotId, period, query)));
    [HttpGet("staff/summary")]
    public async Task<IActionResult> StaffSummary([FromQuery] Guid depotId, [FromQuery] PeriodQuery period) =>
        Ok(ApiResponse<StaffPerformanceSummaryDto>.Ok(await service.PerformanceSummaryAsync(OwnerId, depotId, period)));
    [HttpGet("staff/{id:guid}")]
    public async Task<IActionResult> History(Guid id, [FromQuery] Guid depotId, [FromQuery] PeriodQuery period, [FromQuery] DepotQuery query) =>
        Ok(ApiResponse<PagedResult<StaffHistoryDto>>.Ok(await service.HistoryAsync(OwnerId, depotId, id, period, query)));
}
