using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.Services.Payout;

namespace Retrack.API.Controllers.Depot;

/// <summary>
/// Tài khoản ngân hàng nhận tiền hoàn gói của CHÍNH chủ kho (theo người dùng, dùng chung cho mọi kho của chủ). Mã người dùng lấy từ token.
/// Mọi thay đổi chờ Admin duyệt; không trả số tài khoản đầy đủ.
/// </summary>
[ApiController, Authorize(Roles = "DEPOT_OWNER"), Route("api/depot/bank")]
public sealed class DepotOwnerBankController(OwnerBankService service) : ControllerBase
{
    private Guid Owner => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet] public async Task<IActionResult> Get(CancellationToken ct) => Ok(ApiResponse<OwnerBankDto>.Ok(await service.GetMineAsync(Owner, ct)));

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] UpdateOwnerBankRequest req, CancellationToken ct) =>
        Ok(ApiResponse<OwnerBankDto>.Ok(await service.UpdateMineAsync(Owner, req, ct), "Đã lưu tài khoản, đang chờ Admin duyệt."));

    /// <summary>Danh sách ngân hàng kèm mã BIN để chọn.</summary>
    [HttpGet("banks")]
    public IActionResult Banks() => Ok(ApiResponse<IReadOnlyList<BankOptionDto>>.Ok(VietnameseBanks.All.Select(b => new BankOptionDto(b.Bin, b.Name)).ToList()));
}
