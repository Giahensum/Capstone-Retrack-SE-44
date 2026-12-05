namespace Retrack.API.Services.Interfaces;

public interface IRecaptchaService
{
    Task EnsureValidAsync(string? token, string? remoteIp = null, CancellationToken cancellationToken = default);
}

