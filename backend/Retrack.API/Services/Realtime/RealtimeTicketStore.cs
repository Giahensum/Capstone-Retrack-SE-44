using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;

namespace Retrack.API.Services.Realtime;

public sealed record RealtimeIdentity(Guid UserId, string Role);

/// <summary>
/// Vé mở kết nối realtime: dùng một lần, sống rất ngắn. WebSocket của trình duyệt chỉ gửi được thông tin xác thực trên URL,
/// nên không đưa JWT lên URL (tránh lọt vào log) mà đổi JWT lấy vé qua API đã đăng nhập.
/// Vé nằm trong bộ nhớ của một tiến trình API; chạy nhiều bản sao thì cần kho dùng chung.
/// </summary>
public sealed class RealtimeTicketStore(TimeProvider? time = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    public const int MaxPendingPerUser = 5;

    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (RealtimeIdentity Identity, DateTimeOffset ExpiresAt)> tickets = new();

    public string Issue(RealtimeIdentity identity)
    {
        var now = clock.GetUtcNow();
        foreach (var pair in tickets)
            if (pair.Value.ExpiresAt <= now) tickets.TryRemove(pair.Key, out _);
        // Giới hạn số vé chưa dùng của một người để không phình bộ nhớ khi bị gọi liên tục.
        var pending = tickets.Where(p => p.Value.Identity.UserId == identity.UserId).OrderBy(p => p.Value.ExpiresAt).Select(p => p.Key).ToList();
        foreach (var old in pending.Take(Math.Max(0, pending.Count - MaxPendingPerUser + 1))) tickets.TryRemove(old, out _);

        var ticket = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        tickets[ticket] = (identity, now.Add(Lifetime));
        return ticket;
    }

    public RealtimeIdentity? Consume(string? ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket) || !tickets.TryRemove(ticket, out var entry)) return null;
        return entry.ExpiresAt > clock.GetUtcNow() ? entry.Identity : null;
    }
}
