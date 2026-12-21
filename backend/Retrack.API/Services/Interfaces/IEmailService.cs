namespace Retrack.API.Services.Interfaces
{
    public sealed record ExternalShippingEmailInfo(
        string ToEmail,
        string? RecipientName,
        string ProviderName,
        string? ProviderOrderId,
        string Status,
        string? ShareLink,
        string BatchCode,
        string MaterialType,
        decimal WeightKg,
        decimal Amount,
        string Currency,
        string? ServiceType,
        string FromAddress,
        string ToAddress,
        string SenderName,
        string SenderPhone,
        string RecipientContactName,
        string RecipientContactPhone,
        string? Note);

    public interface IEmailService
    {
        Task SendPasswordResetOtpAsync(string toEmail, string otpCode, string? recipientName = null);
        /// <summary>Gửi email điều kiện đấu giá (không ném lỗi: SMTP chưa cấu hình hoặc lỗi gửi chỉ được ghi log).</summary>
        Task SendAuctionTermsAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> terms);
        /// <summary>Gửi email thông báo nghiệp vụ theo mẫu chung của RETRACK, nội dung là các dòng gạch đầu dòng (không ném lỗi khi SMTP lỗi hoặc chưa cấu hình).</summary>
        Task SendNoticeAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> details) => Task.CompletedTask;
        /// <summary>Gửi email xác nhận và cập nhật trạng thái vận đơn thuê ngoài (không ném lỗi khi SMTP lỗi hoặc chưa cấu hình).</summary>
        Task SendExternalShippingNotificationAsync(ExternalShippingEmailInfo info, CancellationToken ct = default) => Task.CompletedTask;
    }
}
