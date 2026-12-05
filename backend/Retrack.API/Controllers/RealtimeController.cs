using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.Services.Realtime;

namespace Retrack.API.Controllers;

public sealed record RealtimeTicketDto(string Ticket, int ExpiresInSeconds);

/// <summary>Đổi phiên đăng nhập (JWT ở header) lấy vé dùng một lần để mở kết nối realtime.</summary>
[ApiController, Route("api/realtime"), Authorize(Roles = "SELLER,DEPOT_OWNER,FACTORY,ADMIN")]
public sealed class RealtimeController(RealtimeTicketStore tickets) : ControllerBase
{
    [HttpPost("ticket")]
    public IActionResult Ticket()
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
        var ticket = tickets.Issue(new(userId, User.FindFirstValue(ClaimTypes.Role)!));
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<RealtimeTicketDto>.Ok(new(ticket, (int)RealtimeTicketStore.Lifetime.TotalSeconds)));
    }
}
