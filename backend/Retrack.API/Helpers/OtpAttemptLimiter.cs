using System.Threading.RateLimiting;

namespace Retrack.API.Helpers;

/// <summary>
/// Chặn dò mã OTP: tối đa <see cref="PermitLimit"/> lần thử cho mỗi email trong <see cref="Window"/>.
/// Đếm theo email vì API đứng sau reverse proxy nên địa chỉ IP không đáng tin.
/// Bộ đếm nằm trong bộ nhớ của một tiến trình API; chạy nhiều bản sao thì cần kho đếm dùng chung.
/// </summary>
public sealed class OtpAttemptLimiter : IDisposable
{
    public const int PermitLimit = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(email =>
        RateLimitPartition.GetSlidingWindowLimiter(email, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = PermitLimit, Window = Window, SegmentsPerWindow = 10,
            QueueLimit = 0, AutoReplenishment = true,
        }));

    public bool TryAcquire(string email)
    {
        using var lease = _limiter.AttemptAcquire(email.Trim().ToLowerInvariant());
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
