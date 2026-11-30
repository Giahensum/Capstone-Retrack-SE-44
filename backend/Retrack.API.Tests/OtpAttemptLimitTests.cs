using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Retrack.API.Controllers;
using Retrack.API.DTOs;
using Retrack.API.Helpers;
using Retrack.API.Services;
using Xunit;

namespace Retrack.API.Tests;

public sealed class OtpAttemptLimitTests
{
    [Fact]
    public void Limiter_allows_five_attempts_per_email_ignoring_case_and_spaces()
    {
        using var limiter = new OtpAttemptLimiter();
        for (var n = 0; n < OtpAttemptLimiter.PermitLimit; n++) Assert.True(limiter.TryAcquire("seller@retrack.test"));
        Assert.False(limiter.TryAcquire("  SELLER@retrack.test "));
        Assert.True(limiter.TryAcquire("other@retrack.test"));
    }

    [Fact]
    public async Task Ten_consecutive_wrong_otp_requests_return_429_after_the_fifth()
    {
        using var limiter = new OtpAttemptLimiter();
        var controller = Controller(limiter);
        var statuses = new List<int>();
        for (var n = 0; n < 10; n++)
        {
            var result = Assert.IsAssignableFrom<ObjectResult>(
                await controller.VerifyOtp(new VerifyOtpDto { Email = "victim@retrack.test", Otp = "000000" }));
            statuses.Add(result.StatusCode ?? 200);
        }
        Assert.Equal(Enumerable.Repeat(400, 5).Concat(Enumerable.Repeat(429, 5)), statuses);
    }

    [Fact]
    public async Task Reset_password_shares_the_same_otp_budget()
    {
        using var limiter = new OtpAttemptLimiter();
        for (var n = 0; n < OtpAttemptLimiter.PermitLimit; n++) limiter.TryAcquire("victim@retrack.test");
        var result = Assert.IsAssignableFrom<ObjectResult>(await Controller(limiter).ResetPassword(
            new ResetPasswordDto { Email = "victim@retrack.test", Otp = "000000", NewPassword = "Matkhau@123" }));
        Assert.Equal(StatusCodes.Status429TooManyRequests, result.StatusCode);
    }

    // Không có kho OTP nên mọi mã đều bị coi là sai, đủ để kiểm tra giới hạn số lần thử.
    private static AuthController Controller(OtpAttemptLimiter limiter) =>
        new(new AlwaysWrongOtp(), NullLogger<AuthController>.Instance, limiter);

    private sealed class AlwaysWrongOtp : IAuthService
    {
        public Task<bool> VerifyOtpAsync(string email, string otp) => Task.FromResult(false);
        public Task<AuthResponseDto?> LoginAsync(LoginDto dto) => throw new NotSupportedException();
        public Task<AuthResponseDto> RegisterAsync(RegisterDto dto) => throw new NotSupportedException();
        public Task<AuthResponseDto> GoogleLoginAsync(string googleIdToken) => throw new NotSupportedException();
        public Task ForgotPasswordAsync(string email) => throw new NotSupportedException();
        public Task ResetPasswordAsync(string email, string otp, string newPassword) => throw new NotSupportedException();
        public Task<bool> IsPhoneAvailableAsync(string phone) => throw new NotSupportedException();
        public Task<bool> IsEmailAvailableAsync(string email) => throw new NotSupportedException();
    }
}
