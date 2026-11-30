using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.Services.ESign;

namespace Retrack.API.Controllers.ESign;

/// <summary>
/// Ký điện tử hợp đồng mua bán hạng mục thanh lý (phiên nhiều hạng mục V2) bằng DocuSign. Dùng chung cho Seller và Chủ kho; mã là id thỏa thuận.
/// Vai trò lấy từ JWT; Chủ kho phải gửi kèm <c>depotId</c> của kho đang chọn (giống các API V2 khác) để kiểm tra quyền sở hữu kho.
/// </summary>
[ApiController]
[Route("api/liquidations/v2/esign")]
[Authorize(Roles = "SELLER,DEPOT_OWNER")]
public class LiquidationEsignController(ILiquidationEsignService service) : ControllerBase
{
    [HttpGet("{agreementId:guid}")]
    public async Task<IActionResult> Status(Guid agreementId, [FromQuery] Guid? depotId, CancellationToken ct) =>
        Ok(ApiResponse<LiquidationEsignStatusDto>.Ok(await service.GetStatusAsync(Actor(depotId), agreementId, ct)));

    /// <summary>Trả địa chỉ trang ký DocuSign của bên người gọi; frontend chuyển trình duyệt tới đó.</summary>
    [HttpPost("{agreementId:guid}/sign")]
    public async Task<IActionResult> Sign(Guid agreementId, [FromQuery] Guid? depotId, CancellationToken ct) =>
        Ok(ApiResponse<EsignSigningUrlDto>.Ok(await service.CreateSigningUrlAsync(Actor(depotId), agreementId, ct)));

    [HttpPost("{agreementId:guid}/refresh")]
    public async Task<IActionResult> Refresh(Guid agreementId, [FromQuery] Guid? depotId, CancellationToken ct) =>
        Ok(ApiResponse<LiquidationEsignStatusDto>.Ok(await service.RefreshAsync(Actor(depotId), agreementId, ct)));

    [HttpGet("{agreementId:guid}/document")]
    public async Task<IActionResult> Document(Guid agreementId, [FromQuery] Guid? depotId, CancellationToken ct)
    {
        var (content, fileName) = await service.DownloadAsync(Actor(depotId), agreementId, ct);
        return File(content, "application/pdf", fileName);
    }

    private LiquidationEsignActor Actor(Guid? depotId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(raw, out var id)) throw new UnauthorizedAccessException("Token thiếu user id hợp lệ.");
        var seller = User.IsInRole("SELLER");
        return new LiquidationEsignActor(id, seller, seller ? null : depotId);
    }
}
