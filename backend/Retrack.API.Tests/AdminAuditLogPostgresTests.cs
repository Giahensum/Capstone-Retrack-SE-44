using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Retrack.API.Controllers.Admin;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Middleware;
using Retrack.API.Models;
using Retrack.API.Services;
using Xunit;
using Retrack.API.Services.Admin;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Tests;

public sealed class PostgresAuditFactAttribute : FactAttribute
{
    public PostgresAuditFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")))
            Skip = "Cần RETRACK_TEST_POSTGRES trỏ tới Retrack_TV2_test.";
    }
}

/// <summary>
/// Audit logs trên PostgreSQL thật (schema tạm trong Retrack_TV2_test, tự xóa) qua host HTTP chỉ dùng cho test:
/// xác thực giả lập, [Authorize] và model binding thật; không kiểm tra chữ ký JWT.
/// </summary>
public sealed class AdminAuditLogPostgresTests : IAsyncLifetime
{
    private readonly string schema = "admin_audit_" + Guid.NewGuid().ToString("N");
    private NpgsqlConnection? admin;
    private string connection = null!;
    private WebApplication app = null!;
    private HttpClient client = null!;
    private readonly Guid adminUser = Guid.NewGuid(), owner = Guid.NewGuid();
    private readonly Guid created = Guid.NewGuid(), bank = Guid.NewGuid(), secret = Guid.NewGuid(), note = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        var source = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(source)) return;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(source).Database);
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")).Database);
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
        await using (var db = Open())
        {
            // Khối schema có thể chèn sẵn nhật ký cấu hình; test cần tập dữ liệu biết trước.
            await db.AuditLogs.ExecuteDeleteAsync();
            db.Users.AddRange(
                new User { Id = adminUser, Role = "ADMIN", Email = Guid.NewGuid() + "@test.invalid", FullName = "Quản trị viên" },
                new User { Id = owner, Role = "DEPOT_OWNER", Email = Guid.NewGuid() + "@test.invalid", FullName = "=Chủ kho" });
            db.AuditLogs.AddRange(
                // 2026-03-01 00:00 giờ Việt Nam = 2026-02-28 17:00 UTC.
                Log(created, adminUser, "CREATE", "User", new DateTime(2026, 2, 28, 17, 0, 0, DateTimeKind.Utc), null,
                    JsonSerializer.Serialize(new { FullName = "Đặng Thị Nguyễn", Role = "SELLER" })),
                Log(bank, owner, "OWNER_BANK_UPDATED", "users", new DateTime(2026, 2, 28, 16, 59, 59, DateTimeKind.Utc),
                    """{"account":"****1111"}""", """{"accountNumber":"9704009998887","status":"PENDING_VERIFICATION"}"""),
                Log(secret, adminUser, "UPDATE", "SystemConfig", new DateTime(2026, 3, 5, 3, 0, 0, DateTimeKind.Utc), null,
                    """{"apiKey":"sk_live_SieuBiMat42","passwordHash":"HashBiMat","label":"100%_chuan"}"""),
                Log(note, null, "SUBSCRIPTION_LATE_PAYMENT", "depot_subscriptions", new DateTime(2026, 3, 10, 3, 0, 0, DateTimeKind.Utc), null,
                    "=SUM(1) Tiền về cho đơn đã đóng; token=TokenBiMat99"));
            await db.SaveChangesAsync();
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
        builder.Services.AddScoped<IAdminAuditService, AdminAuditService>();
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminAuditLogController).Assembly);
        builder.Services.AddAuthentication("AuditTest").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("AuditTest", _ => { });
        builder.Services.AddAuthorization();
        app = builder.Build();
        app.UseExceptionHandling(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (app != null) await app.DisposeAsync();
        if (admin == null) return;
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin) { CommandTimeout = 120 };
        await drop.ExecuteNonQueryAsync(); await admin.DisposeAsync();
    }

    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);

    private static AuditLog Log(Guid id, Guid? user, string action, string entity, DateTime at, string? oldData, string? newData) =>
        new() { Id = id, UserId = user, Action = action, EntityName = entity, CreatedAt = at, OldData = oldData, NewData = newData };

    private async Task<HttpResponseMessage> Get(string path, string? role = "ADMIN")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/audit-logs" + path);
        if (role != null)
        {
            request.Headers.Add("X-Fixture-Role", role);
            request.Headers.Add("X-Fixture-User", adminUser.ToString());
        }
        return await client.SendAsync(request);
    }

    private async Task<JsonElement> Data(string path)
    {
        using var response = await Get(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("data").Clone();
    }

    private async Task<Guid[]> Ids(string query) =>
        (await Data(query)).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToArray();

    private static string Search(string term) => "?search=" + Uri.EscapeDataString(term);

    [PostgresAuditFact]
    public async Task OnlyAdminCanReadOptionsAndExport()
    {
        foreach (var path in new[] { "", "/entities", "/export" })
        {
            using var anonymous = await Get(path, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            foreach (var role in new[] { "SELLER", "DEPOT_OWNER", "DEPOT_EMPLOYEE", "DRIVER", "FACTORY" })
            {
                using var forbidden = await Get(path, role);
                Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            }
        }
        // Người không có quyền không làm phát sinh nhật ký xuất file.
        await using var db = Open();
        Assert.Equal(4, await db.AuditLogs.CountAsync());
    }

    [PostgresAuditFact]
    public async Task OptionsComeFromDistinctValuesInDatabase()
    {
        var data = await Data("/entities");
        Assert.Equal(new[] { "SystemConfig", "User", "depot_subscriptions", "users" },
            data.GetProperty("entities").EnumerateArray().Select(x => x.GetProperty("name").GetString()!).ToArray());
        Assert.Equal(new[] { "CREATE", "OWNER_BANK_UPDATED", "SUBSCRIPTION_LATE_PAYMENT", "UPDATE" },
            data.GetProperty("actions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        var actors = data.GetProperty("actors").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToHashSet();
        Assert.True(actors.SetEquals(new[] { adminUser, owner }));
        Assert.DoesNotContain("@test.invalid", data.GetRawText());
    }

    [PostgresAuditFact]
    public async Task EachFilterWorksAndCombines()
    {
        Assert.Equal(new[] { note, secret, created, bank }, await Ids(""));
        Assert.Equal(new[] { bank }, await Ids($"?userId={owner}"));
        Assert.Equal(new[] { secret }, await Ids("?action=UPDATE"));
        Assert.Equal(new[] { created }, await Ids("?entityName=User"));
        // Ranh giới ngày theo giờ Việt Nam, tính cả hai đầu.
        Assert.Equal(new[] { note, secret, created }, await Ids("?from=2026-03-01"));
        Assert.Equal(new[] { bank }, await Ids("?to=2026-02-28"));
        Assert.Equal(new[] { secret, created }, await Ids("?from=2026-03-01&to=2026-03-05"));
        Assert.Equal(new[] { secret }, await Ids($"?userId={adminUser}&action=UPDATE&entityName=SystemConfig&from=2026-03-01&search=chuan"));
        Assert.Empty(await Ids($"?userId={owner}&action=UPDATE"));
        foreach (var bad in new[] { "?from=2026-03-02&to=2026-03-01", "?from=abc", "?to=0001-01-01", "?userId=abc", Search(new string('a', 101)) })
        {
            using var response = await Get(bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [PostgresAuditFact]
    public async Task SearchHandlesVietnameseAndEscapesWildcards()
    {
        // Dữ liệu lưu dạng \uXXXX vẫn tìm được, kể cả gõ chữ thường.
        Assert.Equal(new[] { created }, await Ids(Search("Nguyễn")));
        Assert.Equal(new[] { created }, await Ids(Search("đặng thị")));
        Assert.Equal(new[] { secret }, await Ids(Search("100%_chuan")));
        Assert.Equal(new[] { secret }, await Ids(Search("%")));
        Assert.Empty(await Ids(Search("1_0")));
        Assert.Empty(await Ids(Search("\\")  + "&entityName=depot_subscriptions"));
    }

    [PostgresAuditFact]
    public async Task ResponsesAreRedactedAndSearchCannotProbeHiddenValues()
    {
        var all = (await Data("")).GetRawText();
        foreach (var hidden in new[] { "9704009998887", "SieuBiMat42", "HashBiMat", "TokenBiMat99" })
            Assert.DoesNotContain(hidden, all);
        Assert.Contains("****8887", all);

        foreach (var probe in new[] { "9704009998887", "970400999", "sk_live", "SieuBiMat42", "HashBiMat", "TokenBiMat" })
        {
            var data = await Data(Search(probe));
            Assert.Equal(0, data.GetProperty("totalCount").GetInt32());
            Assert.Empty(data.GetProperty("items").EnumerateArray());
        }
        // Phần còn hiển thị thì tìm được.
        Assert.Equal(new[] { bank }, await Ids(Search("8887")));
        Assert.Equal(new[] { secret }, await Ids(Search("apiKey")));
    }

    [PostgresAuditFact]
    public async Task PagingIsStableAndBounded()
    {
        var same = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = Open())
        {
            db.AuditLogs.AddRange(Enumerable.Range(0, 130).Select(i => Log(Guid.NewGuid(), adminUser, "BULK", "Bulk", same, null, $$"""{"n":{{i}},"tag":"hang-loat"}""")));
            await db.SaveChangesAsync();
        }
        foreach (var filter in new[] { "action=BULK", "search=hang-loat" })
        {
            var seen = new List<Guid>();
            for (var page = 1; page <= 3; page++) seen.AddRange(await Ids($"?{filter}&page={page}&pageSize=50"));
            Assert.Equal(130, seen.Distinct().Count());
            Assert.Equal(130, seen.Count);
            Assert.Equal(seen.Take(50), await Ids($"?{filter}&page=1&pageSize=50"));
            var capped = await Data($"?{filter}&page=-3&pageSize=100000");
            Assert.Equal(100, capped.GetProperty("pageSize").GetInt32());
            Assert.Equal(1, capped.GetProperty("page").GetInt32());
            Assert.Equal(130, capped.GetProperty("totalCount").GetInt32());
            Assert.False(capped.GetProperty("searchTruncated").GetBoolean());
            Assert.Empty(await Ids($"?{filter}&page=2147483647&pageSize=100"));
        }

        await using var scoped = Open();
        var limited = await new AdminAuditService(scoped, 100).SearchAsync(new AuditLogFilterDto { Search = "hang-loat" }, 1, 20);
        Assert.True(limited.SearchTruncated);
        Assert.Equal(100, limited.TotalCount);
    }

    [PostgresAuditFact]
    public async Task ExportReturnsRedactedSafeCsvAndWritesAuditRow()
    {
        using var response = await Get("/export?from=2026-02-01&to=2026-03-31");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.EndsWith(".csv", response.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Equal("4", response.Headers.GetValues("X-Audit-Row-Count").Single());
        Assert.Equal("false", response.Headers.GetValues("X-Audit-Truncated").Single());
        var csv = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('﻿');
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.Equal(string.Join(',', AdminAuditCsv.Headers.Select(h => $"\"{h}\"")), lines[0]);
        foreach (var hidden in new[] { "9704009998887", "SieuBiMat42", "HashBiMat", "TokenBiMat99" })
            Assert.DoesNotContain(hidden, csv);
        Assert.Contains("\"'=SUM(1)", csv);
        Assert.Contains("\"'=Chủ kho\"", csv);

        await using var db = Open();
        var entry = await db.AuditLogs.SingleAsync(a => a.Action == "AUDIT_EXPORT");
        Assert.Equal(adminUser, entry.UserId);
        Assert.Equal("AuditLog", entry.EntityName);
        var detail = JsonDocument.Parse(entry.NewData!).RootElement;
        Assert.Equal(4, detail.GetProperty("rowCount").GetInt32());
        Assert.Equal("2026-02-01", detail.GetProperty("filters").GetProperty("from").GetString());
        Assert.Equal("2026-03-31", detail.GetProperty("filters").GetProperty("to").GetString());
    }

    [PostgresAuditFact]
    public async Task ExportAppliesSearchWithoutProbingAndMasksLoggedTerm()
    {
        using var response = await Get("/export" + Search("9704009998887"));
        Assert.Equal("0", response.Headers.GetValues("X-Audit-Row-Count").Single());
        var csv = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
        Assert.Single(csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        await using var db = Open();
        var entry = await db.AuditLogs.SingleAsync(a => a.Action == "AUDIT_EXPORT");
        Assert.DoesNotContain("9704009998887", entry.NewData);
        Assert.Contains("****8887", entry.NewData);

        using var visible = await Get("/export?search=chuan&action=UPDATE");
        Assert.Equal("1", visible.Headers.GetValues("X-Audit-Row-Count").Single());
    }

    [PostgresAuditFact]
    public async Task ExportIsCappedAtFiveThousandNewestRows()
    {
        var start = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = Open())
        {
            db.AuditLogs.AddRange(Enumerable.Range(0, AdminAuditService.MaxExportRows + 3)
                .Select(i => Log(Guid.NewGuid(), adminUser, "MASS", "Mass", start.AddSeconds(i), null, $$"""{"n":"dong-{{i}}."}""")));
            await db.SaveChangesAsync();
        }
        foreach (var filter in new[] { "action=MASS", "search=dong-" })
        {
            using var response = await Get("/export?" + filter);
            Assert.Equal("5000", response.Headers.GetValues("X-Audit-Row-Count").Single());
            Assert.Equal("true", response.Headers.GetValues("X-Audit-Truncated").Single());
            var csv = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
            Assert.Equal(5001, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Contains("dong-5002.", csv);
            Assert.DoesNotContain("dong-2.", csv);
        }
    }

    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Fixture-Role", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, Request.Headers["X-Fixture-User"].ToString()),
                new Claim(ClaimTypes.Role, role.ToString())
            }, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
