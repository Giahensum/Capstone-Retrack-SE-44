namespace Retrack.API.Services.Interfaces
{
    public interface IEmailService
    {
        Task SendPasswordResetOtpAsync(string toEmail, string otpCode, string? recipientName = null);
        /// <summary>Gửi email điều kiện đấu giá (không ném lỗi: SMTP chưa cấu hình hoặc lỗi gửi chỉ được ghi log).</summary>
        Task SendAuctionTermsAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> terms);
    }
}
