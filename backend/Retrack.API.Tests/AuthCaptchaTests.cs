using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Retrack.API.Controllers;
using Retrack.API.DTOs;
using OtpAttemptLimiter = Retrack.API.Helpers.OtpAttemptLimiter;
using Retrack.API.Services;
using Retrack.API.Services.Interfaces;
using IAuthService = Retrack.API.Services.IAuthService;
using Xunit;

namespace Retrack.API.Tests;

public class AuthCaptchaTests
{
    private static AuthController CreateController(IAuthService auth, IRecaptchaService recaptcha) =>
        new(auth, NullLogger<AuthController>.Instance, new OtpAttemptLimiter(), recaptcha);

    [Theory]
    [InlineData("employee@retrack.vn", "DEPOT_EMPLOYEE")]
    [InlineData("driver@retrack.vn", "DRIVER")]
    public async Task MobileStaffLoginWithoutCaptchaSucceeds(string email, string role)
    {
        var recaptcha = new StrictRecaptcha();
        var auth = new FakeAuthService(email, role, isMobileStaff: true);
        var controller = CreateController(auth, recaptcha);

        var result = await controller.Login(new LoginDto { Email = email, Password = "Password@123" });

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = Assert.IsType<ApiResponse<AuthResponseDto>>(ok.Value);
        Assert.True(payload.Success);
        Assert.Equal(role, payload.Data?.Role);
        Assert.Equal(0, recaptcha.Calls);
    }

    [Theory]
    [InlineData("seller@retrack.vn", "SELLER")]
    [InlineData("owner@retrack.vn", "DEPOT_OWNER")]
    [InlineData("factory@retrack.vn", "FACTORY")]
    [InlineData("admin@retrack.vn", "ADMIN")]
    public async Task WebRoleLoginWithoutCaptchaIsRejected(string email, string role)
    {
        var recaptcha = new StrictRecaptcha();
        var auth = new FakeAuthService(email, role, isMobileStaff: false);
        var controller = CreateController(auth, recaptcha);

        var result = await controller.Login(new LoginDto { Email = email, Password = "Password@123" });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(1, recaptcha.Calls);
    }

    [Fact]
    public async Task WebRoleLoginWithValidCaptchaSucceeds()
    {
        var recaptcha = new StrictRecaptcha();
        var auth = new FakeAuthService("seller@retrack.vn", "SELLER", isMobileStaff: false);
        var controller = CreateController(auth, recaptcha);

        var result = await controller.Login(new LoginDto
        {
            Email = "seller@retrack.vn",
            Password = "Password@123",
            CaptchaToken = "valid-token",
        });

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(1, recaptcha.Calls);
    }

    [Fact]
    public async Task RegisterWithoutCaptchaIsStillRejected()
    {
        var recaptcha = new StrictRecaptcha();
        var auth = new FakeAuthService("new@retrack.vn", "SELLER", isMobileStaff: false);
        var controller = CreateController(auth, recaptcha);

        var result = await controller.Register(new RegisterDto
        {
            Email = "new@retrack.vn",
            Password = "Password@123",
            FullName = "Người dùng mới",
            Phone = "0912345678",
            Role = "SELLER",
        });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(1, recaptcha.Calls);
    }

    private sealed class StrictRecaptcha : IRecaptchaService
    {
        public int Calls { get; private set; }

        public Task EnsureValidAsync(string? token, string? remoteIp = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (string.IsNullOrWhiteSpace(token))
                throw new ArgumentException("Vui lòng xác nhận bạn không phải là robot (CAPTCHA).");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAuthService(string email, string role, bool isMobileStaff) : IAuthService
    {
        public Task<AuthResponseDto?> LoginAsync(LoginDto dto) =>
            Task.FromResult<AuthResponseDto?>(new AuthResponseDto
            {
                Token = "jwt-token",
                Role = role,
                UserId = Guid.NewGuid(),
                FullName = "Test User",
                Email = email,
            });

        public Task<bool> IsMobileStaffAccountAsync(string? inputEmail) =>
            Task.FromResult(isMobileStaff && string.Equals(inputEmail?.Trim(), email, StringComparison.OrdinalIgnoreCase));

        public Task<AuthResponseDto> RegisterAsync(RegisterDto dto) =>
            Task.FromResult(new AuthResponseDto { Token = "jwt-token", Role = role, Email = dto.Email });

        public Task<AuthResponseDto> GoogleLoginAsync(string googleIdToken) => throw new NotImplementedException();
        public Task ForgotPasswordAsync(string e) => throw new NotImplementedException();
        public Task<bool> VerifyOtpAsync(string e, string otp) => throw new NotImplementedException();
        public Task ResetPasswordAsync(string e, string otp, string newPassword) => throw new NotImplementedException();
        public Task<bool> IsPhoneAvailableAsync(string phone) => throw new NotImplementedException();
        public Task<bool> IsEmailAvailableAsync(string e) => throw new NotImplementedException();
    }
}
