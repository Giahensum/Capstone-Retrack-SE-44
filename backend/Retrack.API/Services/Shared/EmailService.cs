using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Retrack.API.Services.Interfaces;

namespace Retrack.API.Services.Shared
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration _config;
        private readonly ILogger<EmailService> _logger;

        public EmailService(IConfiguration config, ILogger<EmailService> logger)
        {
            _config = config;
            _logger = logger;
        }

        public Task SendAuctionTermsAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> terms) =>
            SendBrandedAsync(toEmail, recipientName, subject, headline, terms, numbered: true, "điều kiện đấu giá");

        public Task SendNoticeAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> details) =>
            SendBrandedAsync(toEmail, recipientName, subject, headline, details, numbered: false, "thông báo");

        /// <summary>Mẫu email chung (cùng bộ nhận diện với email OTP). Không ném lỗi: thiếu cấu hình SMTP hoặc lỗi gửi chỉ ghi log.</summary>
        private async Task SendBrandedAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> lines, bool numbered, string label)
        {
            if (string.IsNullOrWhiteSpace(toEmail)) return;
            var host = _config["Smtp:Host"];
            var username = _config["Smtp:Username"];
            var password = _config["Smtp:Password"];
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                _logger.LogInformation("SMTP chưa cấu hình, bỏ qua email {Label} gửi tới {Email}.", label, toEmail);
                return;
            }
            try
            {
                Func<string, string> enc = System.Net.WebUtility.HtmlEncode;
                var tag = numbered ? "ol" : "ul";
                var items = string.Concat(lines.Select(x => $"<li style=\"margin-bottom:8px\">{enc(x)}</li>"));
                var html = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"></head><body style=\"margin:0;padding:20px;background:#f4f6f8;font-family:'Segoe UI',Roboto,Arial,sans-serif\">" +
                    "<div style=\"max-width:560px;margin:0 auto;background:#ffffff;border-radius:16px;overflow:hidden;box-shadow:0 4px 20px rgba(0,0,0,.08)\">" +
                    "<div style=\"background:linear-gradient(135deg,#166534,#15803d);padding:28px 24px;text-align:center;color:#ffffff\">" +
                    "<div style=\"font-size:24px;font-weight:800;letter-spacing:1px\">♻️ RETRACK</div>" +
                    "<div style=\"margin-top:6px;font-size:13px;opacity:.9\">Hệ thống Quản lý Tái chế &amp; Thu gom Phế liệu</div></div>" +
                    "<div style=\"padding:28px;color:#1e293b;line-height:1.6;font-size:15px\">" +
                    $"<p style=\"margin:0 0 12px;font-weight:600\">Xin chào {enc(recipientName ?? "quý khách")},</p><p style=\"margin:0 0 14px\">{enc(headline)}</p>" +
                    $"<div style=\"background:#f0fdf4;border-left:4px solid #22c55e;border-radius:8px;padding:12px 16px\"><{tag} style=\"margin:0;padding-left:20px\">{items}</{tag}></div>" +
                    "<p style=\"margin:20px 0 0;color:#475569;font-size:14px\">Trân trọng,<br><strong>Đội ngũ ReTrack</strong></p></div>" +
                    $"<div style=\"background:#f8fafc;padding:16px 24px;text-align:center;font-size:12px;color:#94a3b8;border-top:1px solid #e2e8f0\">© {DateTime.UtcNow.Year} ReTrack Platform. Email gửi tự động, vui lòng không phản hồi trực tiếp.</div>" +
                    "</div></body></html>";
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(_config["Smtp:FromName"] ?? "ReTrack Platform", _config["Smtp:FromEmail"] ?? "noreply@retrack.vn"));
                message.To.Add(new MailboxAddress(recipientName ?? toEmail, toEmail));
                message.Subject = subject;
                message.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();
                using var client = new SmtpClient();
                await client.ConnectAsync(host, int.TryParse(_config["Smtp:Port"], out var p) ? p : 587, SecureSocketOptions.StartTls);
                await client.AuthenticateAsync(username, password);
                await client.SendAsync(message);
                await client.DisconnectAsync(true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Gửi email {Label} thất bại tới {Email}.", label, toEmail);
            }
        }

        public async Task SendExternalShippingNotificationAsync(ExternalShippingEmailInfo info, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(info.ToEmail))
                return;

            var statusLabel = info.Status switch
            {
                "ASSIGNING_DRIVER" => "Đặt xe thành công — Đang tìm tài xế",
                "ON_GOING" => "Tài xế đang trên đường đến kho lấy hàng",
                "PICKED_UP" => "Tài xế đã lấy hàng — Đang vận chuyển tới nhà máy",
                "COMPLETED" => "Đơn vị vận chuyển đã giao hàng tới nhà máy",
                "CANCELED" => "Vận đơn đã được hủy",
                "REJECTED" => "Đơn vị vận chuyển không bố trí được xe",
                "EXPIRED" => "Vận đơn hết thời gian tìm xe",
                _ => info.Status
            };

            var providerLabel = info.ProviderName switch
            {
                "AHAMOVE_SANDBOX" => "Ahamove (Sandbox)",
                "DEMO" => "Đối tác vận chuyển (Demo)",
                _ => info.ProviderName
            };

            var orderDisplay = string.IsNullOrWhiteSpace(info.ProviderOrderId) ? "Đang cập nhật" : info.ProviderOrderId;
            var subject = $"[ReTrack] {statusLabel} — Mã vận đơn {orderDisplay}";

            _logger.LogInformation(
                "[RETRACK SHIPPING EMAIL] To: {Email} | Provider: {Provider} | Order: {OrderId} | Status: {Status} | Batch: {Batch}",
                info.ToEmail, info.ProviderName, orderDisplay, info.Status, info.BatchCode);

            var host = _config["Smtp:Host"];
            var username = _config["Smtp:Username"];
            var password = _config["Smtp:Password"];
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                _logger.LogInformation("SMTP chưa cấu hình, bỏ qua gửi email vận chuyển tới {Email}.", info.ToEmail);
                return;
            }

            try
            {
                static string Enc(string? v) => System.Net.WebUtility.HtmlEncode(v ?? "");
                var safeTrackingLink = Uri.TryCreate(info.ShareLink, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                    ? uri.ToString()
                    : null;

                var amountDisplay = $"{info.Amount:N0} {Enc(info.Currency)}";
                var serviceRow = string.IsNullOrWhiteSpace(info.ServiceType)
                    ? ""
                    : $"<tr><td style=\"padding:6px 0;color:#64748b\">Loại xe / dịch vụ</td><td style=\"padding:6px 0;font-weight:600\">{Enc(info.ServiceType)}</td></tr>";
                var noteRow = string.IsNullOrWhiteSpace(info.Note)
                    ? ""
                    : $"<tr><td style=\"padding:6px 0;color:#64748b\">Ghi chú giao hàng</td><td style=\"padding:6px 0\">{Enc(info.Note)}</td></tr>";
                var trackingBlock = safeTrackingLink == null
                    ? ""
                    : $"<p style=\"margin:20px 0\"><a href=\"{Enc(safeTrackingLink)}\" style=\"display:inline-block;background:#15803d;color:#ffffff;text-decoration:none;padding:12px 20px;border-radius:8px;font-weight:600\">Theo dõi vận đơn trực tuyến</a></p>";

                var html = $@"
<div style=""font-family:Segoe UI,Arial,sans-serif;max-width:600px;margin:auto;color:#1e293b;line-height:1.6;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden"">
    <div style=""background:#166534;color:#ffffff;padding:20px 24px"">
        <h2 style=""margin:0;font-size:20px"">♻️ RETRACK — Thông báo vận chuyển bên thứ 3</h2>
        <p style=""margin:6px 0 0;font-size:14px;opacity:0.92"">{Enc(statusLabel)}</p>
    </div>
    <div style=""padding:24px"">
        <p style=""margin-top:0"">Xin chào <strong>{Enc(string.IsNullOrWhiteSpace(info.RecipientName) ? "Quý kho" : info.RecipientName)}</strong>,</p>
        <p>Hệ thống ReTrack gửi đến bạn thông tin mới nhất cho vận đơn thuê ngoài của lô hàng <strong>{Enc(info.BatchCode)}</strong>:</p>
        <table style=""width:100%;border-collapse:collapse;font-size:14px;margin:16px 0"">
            <tr><td style=""padding:6px 0;color:#64748b;width:42%"">Đơn vị vận chuyển</td><td style=""padding:6px 0;font-weight:600"">{Enc(providerLabel)}</td></tr>
            <tr><td style=""padding:6px 0;color:#64748b"">Mã vận đơn</td><td style=""padding:6px 0;font-weight:700;color:#15803d"">{Enc(orderDisplay)}</td></tr>
            <tr><td style=""padding:6px 0;color:#64748b"">Trạng thái</td><td style=""padding:6px 0;font-weight:600"">{Enc(statusLabel)}</td></tr>
            {serviceRow}
            <tr><td style=""padding:6px 0;color:#64748b"">Loại phế liệu &amp; khối lượng</td><td style=""padding:6px 0"">{Enc(info.MaterialType)} — {info.WeightKg:N2} kg</td></tr>
            <tr><td style=""padding:6px 0;color:#64748b"">Cước vận chuyển</td><td style=""padding:6px 0;font-weight:600"">{amountDisplay}</td></tr>
            <tr><td style=""padding:6px 0;color:#64748b"">Điểm lấy hàng (Kho)</td><td style=""padding:6px 0"">{Enc(info.FromAddress)}</td></tr>
            <tr><td style=""padding:6px 0;color:#64748b"">Người giao tại kho</td><td style=""padding:6px 0"">{Enc(info.SenderName)} ({Enc(info.SenderPhone)})</td></tr>
            <tr><td style=""padding:6px 0;color:#64748b"">Điểm giao hàng (Nhà máy)</td><td style=""padding:6px 0"">{Enc(info.ToAddress)}</td></tr>
            <tr><td style=""padding:6px 0;color:#64748b"">Người nhận tại nhà máy</td><td style=""padding:6px 0"">{Enc(info.RecipientContactName)} ({Enc(info.RecipientContactPhone)})</td></tr>
            {noteRow}
        </table>
        {trackingBlock}
        <p style=""color:#64748b;font-size:12px;margin-top:24px;border-top:1px solid #e2e8f0;padding-top:12px"">
            Email này được gửi tự động từ hệ thống ReTrack tới địa chỉ email tiếp nhận vận chuyển bạn đã cung cấp khi đặt xe.
        </p>
    </div>
</div>";

                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(_config["Smtp:FromName"] ?? "ReTrack Platform", _config["Smtp:FromEmail"] ?? "noreply@retrack.vn"));
                message.To.Add(new MailboxAddress(string.IsNullOrWhiteSpace(info.RecipientName) ? info.ToEmail : info.RecipientName, info.ToEmail));
                message.Subject = subject;
                message.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();

                var port = int.TryParse(_config["Smtp:Port"], out var p) ? p : 587;
                using var client = new SmtpClient();
                await client.ConnectAsync(host, port, SecureSocketOptions.StartTls, ct);
                await client.AuthenticateAsync(username, password, ct);
                await client.SendAsync(message, ct);
                await client.DisconnectAsync(true, ct);

                _logger.LogInformation("✅ Gửi email thông báo vận chuyển thành công tới {Email} (Order {OrderId}, Status {Status}).",
                    info.ToEmail, orderDisplay, info.Status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Gửi email thông báo vận chuyển thất bại tới {Email} (Order {OrderId}).", info.ToEmail, orderDisplay);
            }
        }

        public async Task SendPasswordResetOtpAsync(string toEmail, string otpCode, string? recipientName = null)
        {
            var host = _config["Smtp:Host"];
            var portStr = _config["Smtp:Port"];
            var username = _config["Smtp:Username"];
            var password = _config["Smtp:Password"];
            var fromEmail = _config["Smtp:FromEmail"] ?? "noreply@retrack.vn";
            var fromName = _config["Smtp:FromName"] ?? "ReTrack Platform";
            var port = int.TryParse(portStr, out var p) ? p : 587;

            var greeting = string.IsNullOrWhiteSpace(recipientName) ? "Xin chào quý khách," : $"Xin chào {recipientName},";
            var subject = $"[ReTrack] Mã xác nhận đặt lại mật khẩu của bạn: {otpCode}";

            var bodyHtml = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
    <title>Mã OTP ReTrack</title>
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif; background-color: #f4f6f8; margin: 0; padding: 20px; }}
        .container {{ max-width: 540px; margin: 0 auto; background: #ffffff; border-radius: 16px; overflow: hidden; box-shadow: 0 4px 20px rgba(0,0,0,0.08); }}
        .header {{ background: linear-gradient(135deg, #166534, #15803d); padding: 32px 24px; text-align: center; color: #ffffff; }}
        .header h1 {{ margin: 0; font-size: 26px; font-weight: 800; letter-spacing: 1px; }}
        .content {{ padding: 32px 28px; color: #1e293b; line-height: 1.6; }}
        .otp-box {{ background: #f0fdf4; border: 2px dashed #22c55e; border-radius: 12px; padding: 20px; text-align: center; margin: 24px 0; }}
        .otp-code {{ font-size: 36px; font-weight: 800; color: #15803d; letter-spacing: 8px; margin: 0; font-family: 'Courier New', monospace; }}
        .notice {{ font-size: 13px; color: #64748b; margin-top: 8px; }}
        .warning {{ background: #fffbeb; border-left: 4px solid #f59e0b; padding: 12px 16px; border-radius: 4px; font-size: 13px; color: #92400e; margin: 20px 0; }}
        .footer {{ background: #f8fafc; padding: 20px 24px; text-align: center; font-size: 12px; color: #94a3b8; border-top: 1px solid #e2e8f0; }}
    </style>
</head>
<body>
    <div class=""container"">
        <div class=""header"">
            <h1>♻️ RETRACK</h1>
            <p style=""margin: 6px 0 0; opacity: 0.9; font-size: 14px;"">Hệ thống Quản lý Tái chế &amp; Thu gom Phế liệu</p>
        </div>
        <div class=""content"">
            <p style=""font-size: 16px; font-weight: 600;"">{greeting}</p>
            <p>Chúng tôi nhận được yêu cầu đặt lại mật khẩu cho tài khoản liên kết với địa chỉ email <strong>{toEmail}</strong>.</p>
            <p>Vui lòng sử dụng mã xác thực (OTP) dưới đây để hoàn tất việc đổi mật khẩu mới:</p>
            
            <div class=""otp-box"">
                <div class=""otp-code"">{otpCode}</div>
                <div class=""notice"">Mã có hiệu lực trong vòng <strong>10 phút</strong></div>
            </div>

            <div class=""warning"">
                🔒 <strong>Lưu ý bảo mật:</strong> Tuyệt đối không cung cấp mã OTP này cho bất kỳ ai, kể cả nhân viên hỗ trợ ReTrack. Nếu bạn không gửi yêu cầu này, vui lòng bỏ qua email và bảo vệ tài khoản của bạn.
            </div>

            <p style=""margin-top: 24px; font-size: 14px; color: #475569;"">Trân trọng,<br><strong>Đội ngũ ReTrack</strong></p>
        </div>
        <div class=""footer"">
            <p>© {DateTime.UtcNow.Year} ReTrack Platform. Mọi quyền được bảo lưu.</p>
            <p>Email này được gửi tự động, vui lòng không phản hồi trực tiếp.</p>
        </div>
    </div>
</body>
</html>";

            // Luôn log OTP ra console để tiện test
            _logger.LogInformation("=================================================");
            _logger.LogInformation("[RETRACK OTP EMAIL] To: {Email} | OTP Code: {Otp}", toEmail, otpCode);
            _logger.LogInformation("=================================================");

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                _logger.LogInformation("SMTP chưa cấu hình đầy đủ. OTP đã được in ra console để test.");
                return;
            }

            try
            {
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(fromName, fromEmail));
                message.To.Add(new MailboxAddress(recipientName ?? toEmail, toEmail));
                message.Subject = subject;

                var bodyBuilder = new BodyBuilder { HtmlBody = bodyHtml };
                message.Body = bodyBuilder.ToMessageBody();

                using var client = new SmtpClient();

                // Kết nối với STARTTLS (port 587) - tương thích Gmail App Password
                await client.ConnectAsync(host, port, SecureSocketOptions.StartTls);
                await client.AuthenticateAsync(username, password);
                await client.SendAsync(message);
                await client.DisconnectAsync(true);

                _logger.LogInformation("✅ Gửi email OTP thành công tới {Email} qua {Host}:{Port}", toEmail, host, port);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Gửi email OTP thất bại tới {Email}. OTP đã được in ở console.", toEmail);
            }
        }
    }
}
