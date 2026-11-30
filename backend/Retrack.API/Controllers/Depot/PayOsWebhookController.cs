using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Interfaces;
namespace Retrack.API.Controllers.Depot;

[ApiController]
public sealed class PayOsWebhookController(IDepotSubscriptionService subscriptions, IPayOsClient payos) : ControllerBase
{
    /// <summary>Webhook PayOS cho tiền gói quản lý kho (khai báo URL tại my.payos.vn). Bảo vệ bằng chữ ký HMAC, không dùng JWT.</summary>
    [HttpPost("api/payos/webhook"), AllowAnonymous]
    public async Task<IActionResult> Webhook([FromBody] JsonElement body) =>
        await subscriptions.WebhookAsync(body) || IsSigned(body) ? Ok(new { success = true }) : BadRequest(new { success = false });

    // Chữ ký đúng nhưng mã đơn lạ (PayOS gửi thử khi khai báo URL): xác nhận đã nhận, không đổi dữ liệu.
    private bool IsSigned(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("data", out var data) && body.TryGetProperty("signature", out var signature)
        && signature.ValueKind == JsonValueKind.String && payos.VerifyWebhookData(data, signature.GetString()!);
}
