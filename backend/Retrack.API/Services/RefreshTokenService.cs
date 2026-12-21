using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.Models;

namespace Retrack.API.Services
{
    public enum RefreshOutcome { Rotated, Grace, Invalid }

    /// <summary>Kết quả làm mới: Rotated = đã cấp token mới (phải đặt lại cookie); Grace = tab khác vừa làm mới xong, chỉ cấp access token.</summary>
    public sealed record RefreshResult(RefreshOutcome Outcome, Guid UserId = default, string? NewToken = null, DateTime ExpiresAt = default);

    /// <summary>Cấp, xoay vòng và thu hồi refresh token. Token thô không bao giờ được lưu hay ghi log.</summary>
    public sealed class RefreshTokenService(AppDbContext db, IConfiguration config)
    {
        public const string CookieName = "retrack_rt";
        /// <summary>Hai tab cùng làm mới một lúc: token vừa bị xoay trong khoảng này không bị coi là bị đánh cắp.</summary>
        public static readonly TimeSpan GraceWindow = TimeSpan.FromSeconds(10);

        private TimeSpan Lifetime => TimeSpan.FromDays(int.TryParse(config["Auth:RefreshDays"], out var d) && d is > 0 and <= 30 ? d : 7);

        public static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();

        private static string NewRaw() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

        /// <summary>Mở một phiên mới (đăng nhập) với họ token mới.</summary>
        public async Task<(string Token, DateTime ExpiresAt)> IssueAsync(Guid userId, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            // Dọn token đã hết hạn của chính tài khoản này để bảng không phình dần.
            await db.RefreshTokens.Where(t => t.UserId == userId && t.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
            return await CreateAsync(userId, Guid.NewGuid(), now, ct);
        }

        private async Task<(string Token, DateTime ExpiresAt)> CreateAsync(Guid userId, Guid family, DateTime now, CancellationToken ct)
        {
            var raw = NewRaw();
            var expires = now.Add(Lifetime);
            db.RefreshTokens.Add(new RefreshToken { UserId = userId, FamilyId = family, TokenHash = Hash(raw), CreatedAt = now, ExpiresAt = expires });
            await db.SaveChangesAsync(ct);
            return (raw, expires);
        }

        public async Task<RefreshResult> RotateAsync(string? raw, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 128) return new(RefreshOutcome.Invalid);
            var hash = Hash(raw);
            var now = DateTime.UtcNow;
            var token = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (token == null || token.ExpiresAt <= now) return new(RefreshOutcome.Invalid);

            if (token.RevokedAt == null)
            {
                // Thu hồi token cũ và cấp token mới trong CÙNG một transaction: request thua phải chờ khóa dòng,
                // nên khi nó đọc lại thì token mới đã tồn tại (không bị nhầm là dùng lại token đã bị đánh cắp).
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var won = await db.RefreshTokens.Where(t => t.Id == token.Id && t.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
                if (won == 1)
                {
                    var next = await CreateAsync(token.UserId, token.FamilyId, now, ct);
                    await tx.CommitAsync(ct);
                    return new(RefreshOutcome.Rotated, token.UserId, next.Token, next.ExpiresAt);
                }
                await tx.RollbackAsync(ct);
                token = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == token.Id, ct);
            }

            if (token.RevokedAt is { } revokedAt && now - revokedAt <= GraceWindow
                && await db.RefreshTokens.AnyAsync(t => t.FamilyId == token.FamilyId && t.RevokedAt == null, ct))
                return new(RefreshOutcome.Grace, token.UserId);

            // Dùng lại token đã thu hồi quá lâu → nghi bị đánh cắp: thu hồi cả họ token.
            await RevokeFamilyAsync(token.FamilyId, now, ct);
            return new(RefreshOutcome.Invalid);
        }

        private Task RevokeFamilyAsync(Guid family, DateTime now, CancellationToken ct) =>
            db.RefreshTokens.Where(t => t.FamilyId == family && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);

        /// <summary>Đăng xuất: thu hồi cả họ token của phiên hiện tại.</summary>
        public async Task RevokeAsync(string? raw, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 128) return;
            var hash = Hash(raw);
            var family = await db.RefreshTokens.Where(t => t.TokenHash == hash).Select(t => (Guid?)t.FamilyId).SingleOrDefaultAsync(ct);
            if (family != null) await RevokeFamilyAsync(family.Value, DateTime.UtcNow, ct);
        }

        public Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default) =>
            db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);

        /// <summary>Tạo lại phản hồi đăng nhập từ tài khoản hiện tại; null nếu tài khoản đã bị khóa hoặc không còn.</summary>
        public async Task<DTOs.AuthResponseDto?> BuildSessionAsync(Guid userId, CancellationToken ct = default)
        {
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
            if (user == null || !user.IsActive || JwtTokenFactory.IsMobileStaff(user.Role)) return null;
            return new DTOs.AuthResponseDto { Token = JwtTokenFactory.Create(config, user), Role = user.Role, UserId = user.Id, FullName = user.FullName, Email = user.Email };
        }

        /// <summary>Đặt lại mật khẩu: đăng xuất mọi thiết bị của tài khoản.</summary>
        public async Task RevokeAllForEmailAsync(string email, CancellationToken ct = default)
        {
            var normalized = email.Trim().ToLowerInvariant();
            var id = await db.Users.AsNoTracking().Where(u => u.Email == normalized).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (id != null) await RevokeAllForUserAsync(id.Value, ct);
        }
    }
}
