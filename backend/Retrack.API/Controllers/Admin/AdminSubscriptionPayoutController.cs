using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Payout;

namespace Retrack.API.Controllers.Admin;

/// <summary>
/// Chuyển tiền hoàn gói tự động (chi hộ) cho Admin: tạo/thử lại/đối soát lệnh, cấu hình nhà cung cấp, số dư, chuyển thử,
/// duyệt tài khoản ngân hàng của chủ kho. Mỏng: logic nằm ở SubscriptionRefundPayoutService, PayoutAdminService, OwnerBankService.
/// Chỉ phục vụ hoàn tiền gói; không có thu chi tiền hàng qua sàn.
/// </summary>
[ApiController, Authorize(Roles = "ADMIN"), Route("api/admin/subscriptions")]
public sealed class AdminSubscriptionPayoutController(IDepotSubscriptionService subscriptions, SubscriptionRefundPayoutService payout,
    PayoutAdminService settings, OwnerBankService banks) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private async Task<IActionResult> Refund(Retrack.API.Models.DepotSubscriptionRefund r) =>
        Ok(ApiResponse<SubscriptionRefundDto>.Ok(await subscriptions.AdminRefundAsync(Actor, r.Id), SubscriptionRefundPayoutService.AdminMessage(r.Status, r.PayoutStatus)));

    /// <summary>Chuyển tự động cho yêu cầu đã duyệt nhưng chưa có lệnh (ví dụ tài khoản chủ kho vừa được duyệt).</summary>
    [HttpPost("refunds/{id:guid}/payout")]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct) => await Refund(await payout.StartAsync(id, Actor, ct));

    /// <summary>Thử lại lệnh PENDING (cùng khóa) hoặc FAILED (khóa mới code-N).</summary>
    [HttpPost("refunds/{id:guid}/payout/retry")]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct) => await Refund(await payout.RetryAsync(id, Actor, ct));

    /// <summary>Đối soát lệnh PROCESSING/UNKNOWN bằng cùng khóa.</summary>
    [HttpPost("refunds/{id:guid}/payout/reconcile")]
    public async Task<IActionResult> Reconcile(Guid id, CancellationToken ct) => await Refund(await payout.ReconcileAsync(id, Actor, ct));

    // ----- Cấu hình, số dư, chuyển thử -----
    [HttpGet("payout/settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        await settings.RequireAdminAsync(Actor, ct);
        return Ok(ApiResponse<PayoutSettingsDto>.Ok(await settings.GetSettingsAsync(ct)));
    }

    [HttpPut("payout/settings")]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdatePayoutSettingsDto dto, CancellationToken ct) =>
        Ok(ApiResponse<PayoutSettingsDto>.Ok(await settings.UpdateSettingsAsync(dto, Actor, ct), "Đã lưu cấu hình chi hộ."));

    [HttpGet("payout/balance")]
    public async Task<IActionResult> Balance(CancellationToken ct)
    {
        await settings.RequireAdminAsync(Actor, ct);
        return Ok(ApiResponse<ProviderBalanceDto>.Ok(await settings.GetBalanceAsync(ct)));
    }

    [HttpPost("payout/test-transfer")]
    public async Task<IActionResult> TestTransfer([FromBody] TestTransferBody body, CancellationToken ct) =>
        Ok(ApiResponse<TestTransferResultDto>.Ok(await settings.TestTransferAsync(Actor, body, ct), "Đã gửi lệnh chuyển thử."));

    [HttpGet("payout/test-transfer/status")]
    public async Task<IActionResult> TestTransferStatus([FromQuery] string key, CancellationToken ct)
    {
        await settings.RequireAdminAsync(Actor, ct);
        return Ok(ApiResponse<TestTransferStatusDto>.Ok(await settings.GetTestTransferStatusAsync(key, ct)));
    }

    [HttpGet("payout/banks")]
    public IActionResult Banks() => Ok(ApiResponse<IReadOnlyList<BankOptionDto>>.Ok(VietnameseBanks.All.Select(b => new BankOptionDto(b.Bin, b.Name)).ToList()));

    // ----- Tài khoản ngân hàng của chủ kho -----
    [HttpGet("owner-banks")]
    public async Task<IActionResult> OwnerBanks([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(ApiResponse<PagedResult<OwnerBankSummaryDto>>.Ok(await banks.ListAsync(Actor, status, page, pageSize, ct)));

    [HttpGet("owner-banks/{userId:guid}")]
    public async Task<IActionResult> OwnerBank(Guid userId, CancellationToken ct) => Ok(ApiResponse<OwnerBankAdminDto>.Ok(await banks.GetForAdminAsync(Actor, userId, ct)));

    /// <summary>Duyệt: { expectedAccountNumber } là số tài khoản Admin đã đối chiếu; lệch thì 409.</summary>
    [HttpPost("owner-banks/{userId:guid}/verify")]
    public async Task<IActionResult> Verify(Guid userId, [FromBody] VerifyBankRequest req, CancellationToken ct) =>
        Ok(ApiResponse<OwnerBankDto>.Ok(await banks.VerifyAsync(Actor, userId, req?.ExpectedAccountNumber, ct), "Đã duyệt tài khoản ngân hàng của chủ kho."));

    /// <summary>Từ chối: { expectedAccountNumber, reason (5–255 ký tự) }.</summary>
    [HttpPost("owner-banks/{userId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid userId, [FromBody] RejectBankRequest req, CancellationToken ct) =>
        Ok(ApiResponse<OwnerBankDto>.Ok(await banks.RejectAsync(Actor, userId, req?.ExpectedAccountNumber, req?.Reason, ct), "Đã từ chối tài khoản ngân hàng."));
}
