using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.Services.Admin;

namespace Retrack.API.Controllers.Admin;

/// <summary>Giám sát đơn hàng và giao dịch toàn hệ thống. Chỉ có GET.</summary>
[ApiController, Authorize(Roles = "ADMIN"), Route("api/admin/orders")]
public sealed class AdminOrderController(IAdminOrderOversightService service) : ControllerBase
{
    [HttpGet("pickups")]
    public async Task<IActionResult> Pickups([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.PickupsAsync(query, ct));
    [HttpGet("pickups/summary")]
    public async Task<IActionResult> PickupSummary([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.PickupSummaryAsync(query, ct));
    [HttpGet("pickups/{id:guid}")]
    public async Task<IActionResult> Pickup(Guid id, CancellationToken ct) => Data(await service.PickupAsync(id, ct));

    [HttpGet("batches")]
    public async Task<IActionResult> Batches([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.BatchesAsync(query, ct));
    [HttpGet("batches/summary")]
    public async Task<IActionResult> BatchSummary([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.BatchSummaryAsync(query, ct));
    [HttpGet("batches/{id:guid}")]
    public async Task<IActionResult> Batch(Guid id, CancellationToken ct) => Data(await service.BatchAsync(id, ct));

    [HttpGet("transport")]
    public async Task<IActionResult> Transport([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.TransportAsync(query, ct));
    [HttpGet("transport/summary")]
    public async Task<IActionResult> TransportSummary([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.TransportSummaryAsync(query, ct));
    [HttpGet("transport/{id:guid}")]
    public async Task<IActionResult> TransportDetail(Guid id, CancellationToken ct) => Data(await service.TransportDetailAsync(id, ct));

    [HttpGet("liquidations")]
    public async Task<IActionResult> Liquidations([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.LiquidationsAsync(query, ct));
    [HttpGet("liquidations/summary")]
    public async Task<IActionResult> LiquidationSummary([FromQuery] AdminOrderQuery query, CancellationToken ct) => Data(await service.LiquidationSummaryAsync(query, ct));
    [HttpGet("liquidations/{id:guid}")]
    public async Task<IActionResult> Liquidation(Guid id, CancellationToken ct) => Data(await service.LiquidationAsync(id, ct));

    private OkObjectResult Data<T>(T data) => Ok(ApiResponse<T>.Ok(data));
}
