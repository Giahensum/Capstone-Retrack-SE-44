using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.Services.ESign;

namespace Retrack.API.Controllers.ESign;

/// <summary>
/// Ký điện tử hợp đồng hợp tác Nhà máy – Vựa bằng DocuSign. Dùng chung cho cả hai bên; mã là id quan hệ hợp tác (cột id của danh sách đối tác).
/// Vai trò lấy từ JWT; Chủ kho có thể gửi kèm <c>depotId</c> của kho đang chọn (giống các API kho khác) để kiểm tra quyền sở hữu kho.
/// </summary>
[ApiController]
[Route("api/contracts/esign")]
[Authorize(Roles = "FACTORY,DEPOT_OWNER")]
public class ContractEsignController(IContractEsignService service) : ControllerBase
{
    [HttpGet("{partnershipId:guid}")]
    public async Task<IActionResult> Status(Guid partnershipId, [FromQuery] Guid? depotId, CancellationToken ct) =>
        Ok(ApiResponse<EsignStatusDto>.Ok(await service.GetStatusAsync(Actor(depotId), partnershipId, ct)));

    /// <summary>Trả địa chỉ trang ký DocuSign của bên người gọi; frontend chuyển trình duyệt tới đó.</summary>
    [HttpPost("{partnershipId:guid}/sign")]
    public async Task<IActionResult> Sign(Guid partnershipId, [FromQuery] Guid? depotId, CancellationToken ct) =>
        Ok(ApiResponse<EsignSigningUrlDto>.Ok(await service.CreateSigningUrlAsync(Actor(depotId), partnershipId, ct)));

    [HttpPost("{partnershipId:guid}/refresh")]
    public async Task<IActionResult> Refresh(Guid partnershipId, [FromQuery] Guid? depotId, CancellationToken ct) =>
        Ok(ApiResponse<EsignStatusDto>.Ok(await service.RefreshAsync(Actor(depotId), partnershipId, ct)));

    [HttpGet("{partnershipId:guid}/document")]
    public async Task<IActionResult> Document(Guid partnershipId, [FromQuery] Guid? depotId, CancellationToken ct)
    {
        var (content, fileName) = await service.DownloadAsync(Actor(depotId), partnershipId, ct);
        return File(content, "application/pdf", fileName);
    }

    private ContractEsignActor Actor(Guid? depotId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(raw, out var id)) throw new UnauthorizedAccessException("Token thiếu user id hợp lệ.");
        var factory = User.IsInRole("FACTORY");
        return new ContractEsignActor(id, factory, factory ? null : depotId);
    }
}

/// <summary>
/// Địa chỉ DocuSign gọi khi hợp đồng đổi trạng thái. Không dùng JWT; không tin nội dung gửi tới: chỉ lấy mã envelope để tra cứu,
/// rồi hệ thống tự hỏi lại DocuSign bằng khóa của mình. Luôn trả 200 để DocuSign không gửi lại liên tục.
/// </summary>
[ApiController]
public class DocuSignWebhookController(IServiceScopeFactory scopes, ILogger<DocuSignWebhookController> logger) : ControllerBase
{
    [HttpPost("api/esign/docusign/webhook"), AllowAnonymous]
    public async Task<IActionResult> Webhook(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        // Mã envelope chỉ thuộc về một loại hợp đồng; hai dịch vụ tự bỏ qua mã không phải của mình. Mỗi dịch vụ có scope (DbContext) riêng.
        try { await using var scope = scopes.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<IContractEsignService>().HandleWebhookAsync(body, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Xử lý webhook DocuSign (hợp đồng đối tác) lỗi");
        }
        try { await using var scope = scopes.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<ILiquidationEsignService>().HandleWebhookAsync(body, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Xử lý webhook DocuSign (hợp đồng thanh lý) lỗi");
        }
        return Ok();
    }
}
