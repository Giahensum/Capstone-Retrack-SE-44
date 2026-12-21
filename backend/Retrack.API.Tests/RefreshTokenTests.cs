using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Services;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>Refresh token cookie HttpOnly: xoay vòng, phát hiện dùng lại, cửa sổ ân hạn cho hai tab, thu hồi, và JWT/JSON không lộ id/role.</summary>
public sealed class RefreshTokenPostgresTests : IAsyncLifetime
{
    private readonly string schema = "rt_" + Guid.NewGuid().ToString("N");
    private NpgsqlConnection admin = null!;
    private string connection = null!;
    private readonly Guid sellerId = Guid.NewGuid(), staffId = Guid.NewGuid();
    private static readonly IConfiguration Config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Jwt:Key"] = "unit-test-key-unit-test-key-unit-test-key-123456", ["Jwt:Issuer"] = "i", ["Jwt:Audience"] = "a",
    }).Build();

    public async Task InitializeAsync()
    {
        var source = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(source)) return;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(source).Database);
        admin = new(source); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        connection = new NpgsqlConnectionStringBuilder(source) { SearchPath = schema + ",public", Pooling = false }.ConnectionString;
        var sql = await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../db/bootstrap/retrack-system.sql")));
        await using (var setup = new NpgsqlConnection(connection))
        {
            await setup.OpenAsync();
            await using var command = new NpgsqlCommand(sql[..sql.IndexOf("-- RETRACK_SCHEMA_END", StringComparison.Ordinal)] + "\nCOMMIT;", setup) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync();
        }
        await using var db = Open();
        db.Users.AddRange(
            new User { Id = sellerId, Role = "SELLER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Seller", Phone = "0900000001" },
            new User { Id = staffId, Role = "DRIVER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Tài xế", Phone = "0900000002" });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (admin == null) return;
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin); await drop.ExecuteNonQueryAsync(); await admin.DisposeAsync();
    }

    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
    private async Task<T> With<T>(Func<RefreshTokenService, Task<T>> action) { await using var db = Open(); return await action(new RefreshTokenService(db, Config)); }

    [PostgresEsignFact]
    public async Task Rotation_issues_a_new_token_and_stores_only_the_hash()
    {
        var (first, _) = await With(s => s.IssueAsync(sellerId));
        await using (var db = Open())
        {
            var row = await db.RefreshTokens.AsNoTracking().SingleAsync();
            Assert.NotEqual(first, row.TokenHash); Assert.Equal(RefreshTokenService.Hash(first), row.TokenHash);
        }
        var next = await With(s => s.RotateAsync(first));
        Assert.Equal(RefreshOutcome.Rotated, next.Outcome); Assert.Equal(sellerId, next.UserId); Assert.NotEqual(first, next.NewToken);
        var again = await With(s => s.RotateAsync(next.NewToken));
        Assert.Equal(RefreshOutcome.Rotated, again.Outcome);
    }

    [PostgresEsignFact]
    public async Task Unknown_empty_and_expired_tokens_are_invalid()
    {
        Assert.Equal(RefreshOutcome.Invalid, (await With(s => s.RotateAsync(null))).Outcome);
        Assert.Equal(RefreshOutcome.Invalid, (await With(s => s.RotateAsync("không-có-thật"))).Outcome);
        var (raw, _) = await With(s => s.IssueAsync(sellerId));
        await using (var db = Open()) await db.RefreshTokens.ExecuteUpdateAsync(t => t.SetProperty(x => x.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        Assert.Equal(RefreshOutcome.Invalid, (await With(s => s.RotateAsync(raw))).Outcome);
    }

    [PostgresEsignFact]
    public async Task A_second_tab_refreshing_at_once_is_tolerated_but_a_stale_reuse_revokes_the_whole_session()
    {
        var (first, _) = await With(s => s.IssueAsync(sellerId));
        var winner = await With(s => s.RotateAsync(first));
        var tab2 = await With(s => s.RotateAsync(first)); // cùng token, ngay sau đó
        Assert.Equal(RefreshOutcome.Grace, tab2.Outcome); Assert.Null(tab2.NewToken);
        // token mới của tab thắng vẫn dùng được
        var good = await With(s => s.RotateAsync(winner.NewToken));
        Assert.Equal(RefreshOutcome.Rotated, good.Outcome);

        // Token cũ bị dùng lại sau cửa sổ ân hạn → coi như bị đánh cắp: thu hồi cả họ, kể cả token mới nhất.
        await using (var db = Open()) await db.RefreshTokens.Where(t => t.TokenHash == RefreshTokenService.Hash(first)).ExecuteUpdateAsync(t => t.SetProperty(x => x.RevokedAt, DateTime.UtcNow.AddMinutes(-5)));
        Assert.Equal(RefreshOutcome.Invalid, (await With(s => s.RotateAsync(first))).Outcome);
        Assert.Equal(RefreshOutcome.Invalid, (await With(s => s.RotateAsync(good.NewToken))).Outcome);
    }

    [PostgresEsignFact]
    public async Task Concurrent_rotation_of_one_token_yields_exactly_one_new_token()
    {
        var (raw, _) = await With(s => s.IssueAsync(sellerId));
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => With(s => s.RotateAsync(raw))));
        Assert.Equal(1, results.Count(r => r.Outcome == RefreshOutcome.Rotated));
        Assert.All(results.Where(r => r.Outcome != RefreshOutcome.Rotated), r => Assert.Equal(RefreshOutcome.Grace, r.Outcome));
    }

    [PostgresEsignFact]
    public async Task Logout_and_password_reset_revoke_sessions_and_disabled_accounts_cannot_refresh()
    {
        var (a, _) = await With(s => s.IssueAsync(sellerId));
        await With(async s => { await s.RevokeAsync(a); return 0; });
        Assert.Equal(RefreshOutcome.Invalid, (await With(s => s.RotateAsync(a))).Outcome);

        var (b, _) = await With(s => s.IssueAsync(sellerId));
        await using (var db = Open()) { var email = (await db.Users.SingleAsync(u => u.Id == sellerId)).Email; await With(async s => { await s.RevokeAllForEmailAsync(email); return 0; }); }
        Assert.Equal(RefreshOutcome.Invalid, (await With(s => s.RotateAsync(b))).Outcome);

        await using (var db = Open()) await db.Users.Where(u => u.Id == sellerId).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
        Assert.Null(await With(s => s.BuildSessionAsync(sellerId)));
        Assert.Null(await With(s => s.BuildSessionAsync(staffId))); // nhân viên/tài xế dùng app di động, không có phiên cookie
    }

    [Fact]
    public void Access_token_is_short_lived_for_web_roles_and_json_hides_id_and_role()
    {
        var web = new User { Id = Guid.NewGuid(), Role = "SELLER", Email = "a@b.c", FullName = "A" };
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(JwtTokenFactory.Create(Config, web));
        Assert.InRange(jwt.ValidTo - DateTime.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(16));
        var staff = new JwtSecurityTokenHandler().ReadJwtToken(JwtTokenFactory.Create(Config, new User { Id = Guid.NewGuid(), Role = "DRIVER", Email = "d@b.c", FullName = "D" }));
        Assert.True(staff.ValidTo - DateTime.UtcNow > TimeSpan.FromDays(6));

        var json = JsonSerializer.Serialize(new AuthResponseDto { Token = "t", Role = "SELLER", UserId = Guid.NewGuid(), FullName = "A", Email = "a@b.c" },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("role", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("userId", json, StringComparison.OrdinalIgnoreCase);
    }
}
