using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Retrack.API.Services.Interfaces;

namespace Retrack.API.Services.Shared;

public sealed class RecaptchaOptions
{
    public bool? Enabled { get; set; }
    public string SecretKey { get; set; } = string.Empty;
    public string AllowedHostnames { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 10;

    public bool IsEnabled => Enabled ?? !string.IsNullOrWhiteSpace(SecretKey);
}

public sealed class RecaptchaService : IRecaptchaService
{
    private const string VerifyEndpoint = "https://www.google.com/recaptcha/api/siteverify";

    private readonly HttpClient _httpClient;
    private readonly RecaptchaOptions _options;
    private readonly ILogger<RecaptchaService> _logger;

    public RecaptchaService(
        HttpClient httpClient,
        IOptions<RecaptchaOptions> options,
        ILogger<RecaptchaService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task EnsureValidAsync(
        string? token,
        string? remoteIp = null,
        CancellationToken cancellationToken = default)
    {
        if (!_options.IsEnabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            _logger.LogError("ReCaptcha:Enabled đang bật nhưng thiếu ReCaptcha:SecretKey.");
            throw new InvalidOperationException("Hệ thống xác thực bảo mật CAPTCHA chưa được cấu hình đầy đủ.");
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Vui lòng xác nhận bạn không phải là robot (CAPTCHA).");
        }

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("secret", _options.SecretKey.Trim()),
            new("response", token.Trim()),
        };

        if (!string.IsNullOrWhiteSpace(remoteIp))
        {
            formFields.Add(new KeyValuePair<string, string>("remoteip", remoteIp.Trim()));
        }

        HttpResponseMessage response;
        try
        {
            using var content = new FormUrlEncodedContent(formFields);
            response = await _httpClient.PostAsync(VerifyEndpoint, content, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Không thể kết nối tới Google reCAPTCHA siteverify.");
            throw new InvalidOperationException("Không thể kiểm tra mã CAPTCHA lúc này. Vui lòng thử lại sau.");
        }

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Google reCAPTCHA siteverify trả về HTTP {StatusCode}.", (int)response.StatusCode);
            throw new InvalidOperationException("Không thể kiểm tra mã CAPTCHA lúc này. Vui lòng thử lại sau.");
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        var result = JsonSerializer.Deserialize<RecaptchaVerifyResponse>(json);

        if (result is not { Success: true })
        {
            _logger.LogWarning(
                "Xác thực reCAPTCHA thất bại. Errors: {Errors}",
                result?.ErrorCodes != null ? string.Join(",", result.ErrorCodes) : "unknown");
            throw new ArgumentException("Xác thực CAPTCHA không hợp lệ hoặc đã hết hạn. Vui lòng tích chọn lại.");
        }

        if (!string.IsNullOrWhiteSpace(_options.AllowedHostnames) && !string.IsNullOrWhiteSpace(result.Hostname))
        {
            var allowed = _options.AllowedHostnames
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (allowed.Length > 0 && !allowed.Contains(result.Hostname, StringComparer.OrdinalIgnoreCase))
            {
                _logger.LogWarning("reCAPTCHA hostname '{Hostname}' không nằm trong danh sách cho phép.", result.Hostname);
                throw new ArgumentException("Tên miền xác thực CAPTCHA không hợp lệ.");
            }
        }
    }

    private sealed class RecaptchaVerifyResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("hostname")]
        public string? Hostname { get; set; }

        [JsonPropertyName("error-codes")]
        public string[]? ErrorCodes { get; set; }
    }
}

