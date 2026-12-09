using Retrack.API.Models;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.Services.Interfaces;
namespace Retrack.API.Services.Depot;

public sealed class DepotPaymentService(IDepotOwnerRepository owners, IDepotPaymentRepository payments, IDepotUnitOfWork work) : IDepotPaymentService
{
    public async Task<PickupRequest> MarkSentAsync(Guid requestId, Guid ownerId, string? paymentProofUrl, string paymentMethod = "BANK_TRANSFER", string? reference = null)
    {
        if (!await owners.IsActiveOwnerAsync(ownerId))
            throw new DepotForbiddenException();
        if (paymentMethod is not ("BANK_TRANSFER" or "CASH" or "OTHER") || reference?.Length > 255 ||
            paymentMethod != "BANK_TRANSFER" && string.IsNullOrWhiteSpace(reference))
            throw new ArgumentException("Cần hình thức thanh toán và căn cứ giao tiền thực tế.");
        paymentProofUrl = string.IsNullOrWhiteSpace(paymentProofUrl) ? null : paymentProofUrl.Trim();
        if (paymentMethod == "BANK_TRANSFER" && paymentProofUrl == null || paymentProofUrl != null &&
            (!Uri.TryCreate(paymentProofUrl, UriKind.Absolute, out var proof) || (proof.Scheme != Uri.UriSchemeHttps && proof.Scheme != Uri.UriSchemeHttp)))
            throw new ArgumentException("Đường dẫn chứng từ phải là URL HTTP hoặc HTTPS hợp lệ.");

        await using var transaction = await work.BeginAsync();
        // Tuần tự hóa thanh toán giữa các tiến trình, không chỉ chặn nhấn nút lặp trên trình duyệt.
        var req = await payments.LockAsync(requestId)
            ?? throw new KeyNotFoundException("Không tìm thấy yêu cầu.");
        if (req.TargetDepotId is null || !await owners.OwnsAsync(ownerId, req.TargetDepotId.Value))
            throw new DepotForbiddenException();
        if (req.Status is "PAYMENT_SENT" or "DONE")
        {
            if (req.PaymentProofUrl != paymentProofUrl || (req.PaymentMethod ?? "BANK_TRANSFER") != paymentMethod || req.PaymentReference != reference?.Trim())
                throw new DepotConflictException("Đơn đã có chứng từ thanh toán khác.");
            await transaction.CommitAsync();
            return req;
        }
        if (req.Status != "AWAITING_PAYMENT")
            throw new DepotConflictException("Chỉ được thanh toán đơn đang chờ thanh toán.");
        // Hàng thu gom theo ca phải được nhân viên chở về kho và Chủ kho kiểm đếm ghi sổ (POSTED) trước khi thanh toán.
        if (req.DispatchReviewReason == "SHIFT_INTAKE_PENDING")
            throw new DepotConflictException("Hàng đang trên xe nhân viên, chưa đưa về kho. Vui lòng chờ nhân viên báo đầy xe / ngừng ca mang hàng về kho và kiểm đếm nhập kho trước khi thanh toán.");
        if (req.DispatchReviewReason != null && req.DispatchReviewReason.StartsWith("SHIFT_INTAKE_DRAFTED:", StringComparison.Ordinal))
            throw new DepotConflictException("Hàng đã về kho nhưng phiếu nhập bàn giao chưa được kiểm đếm và ghi sổ. Vui lòng kiểm tra khối lượng thực tế và xác nhận nhập kho trước khi thanh toán.");
        if (req.DispatchReviewReason != null && req.DispatchReviewReason.StartsWith("SHIFT_INTAKE_REJECTED:", StringComparison.Ordinal))
            throw new DepotConflictException("Phiếu nhập bàn giao của đơn này đã bị từ chối. Vui lòng kiểm tra lại với nhân viên trước khi thanh toán.");
        req.PaymentProofUrl = paymentProofUrl;
        req.PaymentMethod = paymentMethod; req.PaymentReference = reference?.Trim();
        req.Status = "PAYMENT_SENT";
        req.UpdatedAt = DateTime.UtcNow;
        // Thông báo lưu cùng trạng thái thanh toán; retry không tạo thêm bản ghi.
        payments.AddNotice(Notification.ForPickup(req.SellerId, req.Id, "Kho báo đã thanh toán",
            $"Kho báo đã trả tiền cho đơn #{req.Id.ToString()[..8].ToUpper()}. Kiểm tra tiền thực nhận trước khi xác nhận.", "PAYMENT"));

        // Ghi sổ khoản đã trả cùng giao dịch với trạng thái và chứng từ (mỗi đơn đúng một dòng).
        payments.AddTransaction(new PlatformTransaction
        {
            SourceType = "PICKUP_REQUEST",
            SourceId = requestId,
            FeeAmount = 0,
            PayerId = ownerId,
            TransactionAmount = req.GrossAmount,
            Description = $"Thanh toán thu gom phế liệu #{requestId}"
        });
        await work.SaveAsync();
        await transaction.CommitAsync();

        return req;
    }

}
