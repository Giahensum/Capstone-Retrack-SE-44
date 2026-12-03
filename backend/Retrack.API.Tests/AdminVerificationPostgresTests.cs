using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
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
using Retrack.API.Controllers.Factory;
using Retrack.API.Data;
using Retrack.API.Middleware;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Factory;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Shared;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>
/// Trung tâm xác minh của Admin trên PostgreSQL thật (schema tạm từ retrack-system.sql trong Retrack_TV2_test, tự xóa).
/// Host HTTP chỉ tồn tại trong test, xác thực giả lập: kiểm tra phân quyền theo role, không kiểm tra chữ ký JWT.
/// </summary>
public sealed class AdminVerificationPostgresTests : IAsyncLifetime
{
    private readonly string schema = "adm_verify_" + Guid.NewGuid().ToString("N");
    private NpgsqlConnection? server;
    private string connection = null!;
    private WebApplication app = null!;
    private HttpClient client = null!;
    private readonly Guid admin = Guid.NewGuid(), disabledAdmin = Guid.NewGuid(), owner = Guid.NewGuid();
    private readonly Guid depot = Guid.NewGuid();
    private readonly Guid oldPending = Guid.NewGuid(), newPending = Guid.NewGuid(), approved = Guid.NewGuid(), rejected = Guid.NewGuid();
    private readonly Guid factoryOld = Guid.NewGuid(), factoryNew = Guid.NewGuid(), factoryApproved = Guid.NewGuid(), factoryDraft = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        var source = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(source)) return;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(source).Database);
        server = new(source); await server.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", server)) await create.ExecuteNonQueryAsync();
        connection = new NpgsqlConnectionStringBuilder(source) { SearchPath = schema + ",public", Pooling = false }.ConnectionString;
        var sql = await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../db/bootstrap/retrack-system.sql")));
        await using (var setup = new NpgsqlConnection(connection))
        {
            await setup.OpenAsync();
            await using var command = new NpgsqlCommand(sql[..sql.IndexOf("-- RETRACK_SCHEMA_END", StringComparison.Ordinal)] + "\nCOMMIT;", setup) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync();
        }
        await Seed();
        await StartHost();
    }

    private async Task Seed()
    {
        await using var db = Open();
        db.Users.AddRange(
            new User { Id = admin, Role = "ADMIN", Email = $"a-{admin:N}@test.invalid", FullName = "Admin Duyệt" },
            new User { Id = disabledAdmin, Role = "ADMIN", IsActive = false, Email = $"d-{disabledAdmin:N}@test.invalid", FullName = "Admin khóa" },
            new User { Id = owner, Role = "DEPOT_OWNER", Email = $"o-{owner:N}@test.invalid", FullName = "Chủ kho A" });
        db.Depots.Add(new Depot { Id = depot, OwnerId = owner, Name = "Kho Xanh", Address = "Đà Nẵng", ContactPhone = "0900000001", VerificationStatus = "SUBMITTED" });
        var now = DateTime.UtcNow;
        DepotVerificationSubmission Row(Guid id, string name, string tax, string status, double daysAgo) => new()
        {
            Id = id, DepotId = depot, DepotName = name, DepotAddress = "Đà Nẵng", TaxCode = tax, Status = status,
            SubmittedAt = now.AddDays(-daysAgo),
            ReviewedAt = status == "SUBMITTED" ? null : now.AddDays(-daysAgo + 0.5),
            ReviewedBy = status == "SUBMITTED" ? null : admin,
            ReviewReason = status == "SUBMITTED" ? null : "Kết quả " + status
        };
        db.DepotVerificationSubmissions.Add(Row(oldPending, "Kho Xanh 100%", "0101111111", "SUBMITTED", 5));
        db.DepotVerificationSubmissions.Add(Row(approved, "Kho Xanh 1000", "0102222222", "APPROVED", 20));
        db.DepotVerificationSubmissions.Add(Row(rejected, "Kho Xanh cũ", "0103333333", "REJECTED", 30));
        await db.SaveChangesAsync();
        // Mỗi kho chỉ có một hồ sơ chờ duyệt, nên lượt chờ thứ hai thuộc kho khác.
        var second = Guid.NewGuid();
        db.Depots.Add(new Depot { Id = second, OwnerId = owner, Name = "Vựa Vàng", Address = "Huế", VerificationStatus = "SUBMITTED" });
        var other = Row(newPending, "Vựa Vàng", "0309999999", "SUBMITTED", 1); other.DepotId = second;
        db.DepotVerificationSubmissions.Add(other);

        Factory Plant(Guid id, string name, string tax, string status, double? daysAgo)
        {
            var user = new User { Role = "FACTORY", Email = $"f-{id:N}@test.invalid", FullName = "Chủ " + name };
            db.Users.Add(user);
            var factory = new Factory
            {
                Id = id, OwnerId = user.Id, Name = name, Address = "Bình Dương", TaxCode = tax, VerificationStatus = status,
                VerificationSubmittedAt = daysAgo == null ? null : now.AddDays(-daysAgo.Value),
                VerificationReviewedAt = status == "APPROVED" ? now.AddDays(-1) : null,
                VerificationReviewedBy = status == "APPROVED" ? admin : null
            };
            db.Factories.Add(factory);
            return factory;
        }
        Plant(factoryOld, "Nhà máy A_B", "4001111111", "SUBMITTED", 6);
        Plant(factoryNew, "Nhà máy AxB", "4002222222", "SUBMITTED", 0.1);
        Plant(factoryApproved, "Nhà máy Cũ", "4003333333", "APPROVED", 40);
        Plant(factoryDraft, "Nhà máy Nháp", "4004444444", "UNVERIFIED", null);
        await db.SaveChangesAsync();
    }

    private async Task StartHost()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connection));
        builder.Services.AddScoped<IDepotVerificationRepository, DepotVerificationRepository>();
        builder.Services.AddScoped<IDepotUnitOfWork, DepotUnitOfWork>();
        builder.Services.AddScoped<IDepotService>(sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            return new DepotService(new DepotOwnerRepository(db), new DepotPaymentReadRepository(db));
        });
        builder.Services.AddSingleton<IVerificationFileScanner, UnusedScanner>();
        builder.Services.AddSingleton<IVerificationDocumentStorage, UnusedStorage>();
        builder.Services.AddScoped<DepotVerificationService>();
        builder.Services.AddScoped<FactoryAttachmentService>();
        builder.Services.AddScoped<FactoryVerificationService>();
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminFactoryVerificationController).Assembly);
        builder.Services.AddAuthentication("VerifyTest").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("VerifyTest", _ => { });
        builder.Services.AddAuthorization();
        app = builder.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        if (server == null) return;
        client?.Dispose();
        if (app != null) await app.DisposeAsync();
        await using (var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", server)) await drop.ExecuteNonQueryAsync();
        await server.DisposeAsync();
    }

    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);

    private async Task<HttpResponseMessage> Send(string path, string? role = "ADMIN", Guid? user = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (role != null)
        {
            request.Headers.Add("X-Fixture-Role", role);
            request.Headers.Add("X-Fixture-User", (user ?? admin).ToString());
        }
        return await client.SendAsync(request);
    }

    private async Task<JsonElement> Data(string path)
    {
        using var response = await Send(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("data").Clone();
    }

    private static Guid[] Ids(JsonElement data) => data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToArray();

    [PostgresVerifyFact]
    public async Task Admin_endpoints_challenge_anonymous_forbid_other_roles_and_reject_disabled_admin()
    {
        string[] paths =
        [
            "/api/admin/depot-verifications", "/api/admin/depot-verifications/summary", $"/api/admin/depot-verifications/{oldPending}/history",
            "/api/admin/factory-verifications", "/api/admin/factory-verifications/summary", $"/api/admin/factory-verifications/{factoryOld}/history"
        ];
        foreach (var path in paths)
        {
            using var anonymous = await Send(path, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            foreach (var role in new[] { "SELLER", "DEPOT_OWNER", "DEPOT_EMPLOYEE", "DRIVER", "FACTORY" })
            {
                using var forbidden = await Send(path, role, owner);
                Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            }
            using var allowed = await Send(path);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            // Token còn role ADMIN nhưng tài khoản đã khóa thì service vẫn từ chối.
            using var disabled = await Send(path, "ADMIN", disabledAdmin);
            Assert.False(disabled.IsSuccessStatusCode);
            Assert.NotEqual(HttpStatusCode.InternalServerError, disabled.StatusCode);
        }
    }

    [PostgresVerifyFact]
    public async Task Summaries_count_by_status_and_overdue_pending()
    {
        var depots = await Data("/api/admin/depot-verifications/summary");
        Assert.Equal((2, 1, 1, 4, 1), Counts(depots));
        // Nhà máy chưa nộp hồ sơ không được tính.
        var factories = await Data("/api/admin/factory-verifications/summary");
        Assert.Equal((2, 1, 0, 3, 1), Counts(factories));

        static (int, int, int, int, int) Counts(JsonElement x) => (x.GetProperty("pending").GetInt32(), x.GetProperty("approved").GetInt32(),
            x.GetProperty("rejected").GetInt32(), x.GetProperty("total").GetInt32(), x.GetProperty("overdue").GetInt32());
    }

    [PostgresVerifyFact]
    public async Task Depot_queue_searches_name_and_tax_code_literally_and_keeps_old_contract()
    {
        Assert.Equal([newPending, oldPending, approved, rejected], Ids(await Data("/api/admin/depot-verifications")));
        Assert.Equal([oldPending, newPending], Ids(await Data("/api/admin/depot-verifications?status=SUBMITTED&sort=oldest")));
        Assert.Equal([newPending], Ids(await Data("/api/admin/depot-verifications?search=" + Uri.EscapeDataString("vựa VÀNG"))));
        Assert.Equal([approved], Ids(await Data("/api/admin/depot-verifications?search=010222")));
        // "%" và "_" là ký tự thường, không phải đại diện.
        Assert.Equal([oldPending], Ids(await Data("/api/admin/depot-verifications?search=" + Uri.EscapeDataString("100%"))));
        Assert.Empty(Ids(await Data("/api/admin/depot-verifications?search=" + Uri.EscapeDataString("0101_11"))));
        Assert.Empty(Ids(await Data("/api/admin/depot-verifications?search=" + Uri.EscapeDataString("\\"))));
        Assert.Empty(Ids(await Data("/api/admin/depot-verifications?status=APPROVED&search=" + Uri.EscapeDataString("Vàng"))));

        var item = (await Data("/api/admin/depot-verifications?status=APPROVED")).GetProperty("items")[0];
        Assert.Equal("Admin Duyệt", item.GetProperty("reviewedByName").GetString());
        Assert.Equal("Chủ kho A", item.GetProperty("ownerName").GetString());
        Assert.Equal("0900000001", item.GetProperty("contactPhone").GetString());
        Assert.NotEqual(JsonValueKind.Null, item.GetProperty("reviewedAt").ValueKind);

        // Phía Chủ kho không nhận tên người duyệt.
        using var mine = await Send($"/api/depot/verifications?depotId={depot}&status=APPROVED", "DEPOT_OWNER", owner);
        var own = JsonDocument.Parse(await mine.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, own.GetProperty("reviewedByName").ValueKind);
    }

    [PostgresVerifyFact]
    public async Task Factory_queue_searches_literally_and_returns_reviewer()
    {
        Assert.Equal([factoryNew, factoryOld, factoryApproved], Ids(await Data("/api/admin/factory-verifications")));
        Assert.Equal([factoryOld, factoryNew], Ids(await Data("/api/admin/factory-verifications?status=SUBMITTED&sort=oldest")));
        Assert.Equal([factoryOld], Ids(await Data("/api/admin/factory-verifications?search=A_B")));
        Assert.Equal([factoryNew], Ids(await Data("/api/admin/factory-verifications?search=400222")));
        Assert.Empty(Ids(await Data("/api/admin/factory-verifications?search=" + Uri.EscapeDataString("%"))));
        Assert.Empty(Ids(await Data("/api/admin/factory-verifications?search=Nh%C3%A1p")));
        var item = (await Data("/api/admin/factory-verifications?status=APPROVED")).GetProperty("items")[0];
        Assert.Equal("Admin Duyệt", item.GetProperty("reviewedByName").GetString());
        Assert.Equal("Chủ Nhà máy Cũ", item.GetProperty("ownerName").GetString());
        foreach (var query in new[] { "?sort=name", "?pageSize=101", "?page=0", "?search=" + new string('a', 256) })
        {
            using var invalid = await Send("/api/admin/factory-verifications" + query);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
    }

    [PostgresVerifyFact]
    public async Task Pagination_is_stable_when_submitted_at_ties()
    {
        await using (var db = Open())
        {
            var moment = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            await db.DepotVerificationSubmissions.ExecuteUpdateAsync(s => s.SetProperty(x => x.SubmittedAt, moment));
            await db.Factories.ExecuteUpdateAsync(s => s.SetProperty(x => x.VerificationSubmittedAt, moment));
        }
        foreach (var (path, expected) in new[] { ("/api/admin/depot-verifications", 4), ("/api/admin/factory-verifications", 3) })
        {
            var all = Ids(await Data(path + "?pageSize=100"));
            var paged = new List<Guid>();
            for (var page = 1; page <= expected; page++) paged.AddRange(Ids(await Data($"{path}?page={page}&pageSize=1")));
            Assert.Equal(expected, paged.Distinct().Count());
            Assert.Equal(all, paged);
            var beyond = await Data(path + "?page=2147483647&pageSize=100");
            Assert.Empty(Ids(beyond));
            Assert.Equal(expected, beyond.GetProperty("totalCount").GetInt32());
        }
    }

    [PostgresVerifyFact]
    public async Task Depot_history_lists_decisions_of_same_depot()
    {
        var history = (await Data($"/api/admin/depot-verifications/{oldPending}/history")).EnumerateArray().ToArray();
        Assert.Equal([approved, rejected], history.Select(x => x.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal("Admin Duyệt", history[0].GetProperty("reviewedByName").GetString());
        Assert.Equal("Kết quả APPROVED", history[0].GetProperty("reason").GetString());
        Assert.Empty((await Data($"/api/admin/depot-verifications/{newPending}/history")).EnumerateArray());
        using var missing = await Send($"/api/admin/depot-verifications/{Guid.NewGuid()}/history");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [PostgresVerifyFact]
    public async Task Factory_history_comes_from_audit_log_and_survives_bad_data()
    {
        // Chưa có nhật ký: dùng thông tin duyệt còn lưu trên nhà máy.
        var fallback = Assert.Single((await Data($"/api/admin/factory-verifications/{factoryApproved}/history")).EnumerateArray().ToArray());
        Assert.Equal("APPROVED", fallback.GetProperty("status").GetString());
        Assert.Empty((await Data($"/api/admin/factory-verifications/{factoryOld}/history")).EnumerateArray());

        using (var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/factory-verifications/{factoryOld}"))
        {
            request.Headers.Add("X-Fixture-Role", "ADMIN"); request.Headers.Add("X-Fixture-User", admin.ToString());
            request.Content = JsonContent.Create(new { decision = "REJECTED", reason = "Thiếu giấy phép môi trường" });
            using var response = await client.SendAsync(request);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }
        var rows = (await Data($"/api/admin/factory-verifications/{factoryOld}/history")).EnumerateArray().ToArray();
        var decision = Assert.Single(rows);
        Assert.Equal("REJECTED", decision.GetProperty("status").GetString());
        Assert.Equal("Thiếu giấy phép môi trường", decision.GetProperty("reason").GetString());
        Assert.Equal("Admin Duyệt", decision.GetProperty("reviewedByName").GetString());

        await using (var db = Open())
        {
            db.AuditLogs.Add(new AuditLog { UserId = admin, Action = "REVIEW_FACTORY_VERIFICATION", EntityName = "Factory", EntityId = factoryOld, NewData = "không phải JSON" });
            await db.SaveChangesAsync();
        }
        var withBad = (await Data($"/api/admin/factory-verifications/{factoryOld}/history")).EnumerateArray().ToArray();
        Assert.Equal(2, withBad.Length);
        Assert.Contains(withBad, x => x.GetProperty("status").GetString() == "UNKNOWN");
        using var missing = await Send($"/api/admin/factory-verifications/{Guid.NewGuid()}/history");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private sealed class UnusedScanner : IVerificationFileScanner
    {
        public Retrack.API.DTOs.Depot.VerificationScanPolicy Policy => throw new NotSupportedException();
        public Task<bool> ScanAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class UnusedStorage : IVerificationDocumentStorage
    {
        public string Provider => "DATABASE";
        public Task<string> UploadAsync(Guid operationId, Guid documentId, byte[] content, string type, CancellationToken ct) => throw new NotSupportedException();
        public Task<byte[]> ReadAsync(string key, int size, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Fixture-Role", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, Request.Headers["X-Fixture-User"].ToString()), new Claim(ClaimTypes.Role, role.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}

public sealed class PostgresVerifyFactAttribute : FactAttribute
{
    public PostgresVerifyFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")))
            Skip = "Cần PostgreSQL test riêng (Retrack_TV2_test) để kiểm tra Trung tâm xác minh.";
    }
}
