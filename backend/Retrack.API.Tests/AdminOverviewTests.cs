using System.Net;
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
using Retrack.API.Controllers.Admin;
using Retrack.API.Data;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services;
using Xunit;
using Retrack.API.Services.Admin;

namespace Retrack.API.Tests;

/// <summary>Dữ liệu dựng chung cho tổng quan Admin; dòng hợp lệ cả với ràng buộc PostgreSQL.</summary>
internal static class AdminOverviewFixture
{
    // 03:00 UTC ngày 15/06: đầu tháng giờ Việt Nam là 17:00 UTC ngày 31/05.
    public static readonly DateTime Now = new(2026, 6, 15, 3, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime MonthStart = new(2026, 5, 31, 17, 0, 0, DateTimeKind.Utc);

    public sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private static User NewUser(string role, double daysAgo) => new()
    {
        Role = role, Email = $"{Guid.NewGuid():N}@test.invalid", FullName = "Tài khoản kiểm thử",
        CreatedAt = Now.AddDays(-daysAgo), UpdatedAt = Now.AddDays(-daysAgo)
    };

    public static async Task SeedAsync(AppDbContext db)
    {
        // 3 người mới trong 7 ngày, 2 người trong 7 ngày trước đó, còn lại cũ hơn.
        var admin = NewUser("ADMIN", 100);
        var seller = NewUser("SELLER", 1);
        var owner = NewUser("DEPOT_OWNER", 3);
        var factoryA = NewUser("FACTORY", 6.9);
        var factoryB = NewUser("FACTORY", 7.1);
        var factoryC = NewUser("FACTORY", 13.9);
        var old = NewUser("SELLER", 14.1);
        db.Users.AddRange(admin, seller, owner, factoryA, factoryB, factoryC, old);

        Depot NewDepot(string status) => new() { Id = Guid.NewGuid(), OwnerId = owner.Id, Name = "Kho " + status, Address = "Đà Nẵng", VerificationStatus = status };
        var d1 = NewDepot("APPROVED");
        var d2 = NewDepot("APPROVED");
        var d3 = NewDepot("SUBMITTED");
        var d4 = NewDepot("SUBMITTED");
        var d5 = NewDepot("UNVERIFIED");
        db.Depots.AddRange(d1, d2, d3, d4, d5);

        DepotVerificationSubmission Submission(Depot d, string status) => new()
        {
            DepotId = d.Id, Status = status, DepotName = d.Name, DepotAddress = d.Address, SubmittedAt = Now.AddDays(-1),
            ReviewedAt = status == "SUBMITTED" ? null : Now, ReviewedBy = status == "SUBMITTED" ? null : admin.Id
        };
        db.DepotVerificationSubmissions.AddRange(Submission(d1, "APPROVED"), Submission(d3, "SUBMITTED"), Submission(d4, "SUBMITTED"), Submission(d5, "REJECTED"));

        db.Factories.AddRange(
            new Retrack.API.Models.Factory { OwnerId = factoryA.Id, Name = "NM A", Address = "A", VerificationStatus = "APPROVED" },
            new Retrack.API.Models.Factory { OwnerId = factoryB.Id, Name = "NM B", Address = "B", VerificationStatus = "SUBMITTED" },
            new Retrack.API.Models.Factory { OwnerId = factoryC.Id, Name = "NM C", Address = "C", VerificationStatus = "REJECTED" });

        long code = 1000;
        DepotSubscriptionOrder Order(Depot d, string status, decimal amount, string? proof = null, DateTime? paidAt = null) => new()
        {
            Id = Guid.NewGuid(), DepotId = d.Id, PayerId = owner.Id, Amount = amount, Status = status, OrderCode = ++code, ProofUrl = proof,
            CreatedAt = Now.AddDays(-40), PaidAt = paidAt, PeriodStart = paidAt, PeriodEnd = paidAt?.AddMonths(1)
        };
        var paidThisMonth = Order(d3, "PAID", 200_000, paidAt: MonthStart);
        db.DepotSubscriptionOrders.AddRange(
            Order(d1, "PENDING", 199_000, "https://example.test/ck.png"),
            Order(d2, "PENDING", 199_000),                                   // chưa gửi chứng từ: chưa phải việc của Admin
            Order(d4, "CANCELLED", 199_000, "https://example.test/cu.png"),
            paidThisMonth,
            Order(d3, "PAID", 300_000, paidAt: Now.AddDays(-1)),
            Order(d3, "PAID", 999_000, paidAt: MonthStart.AddSeconds(-1)));  // thuộc tháng trước theo giờ Việt Nam

        DepotSubscriptionRefund Refund(string status) => new()
        {
            Id = Guid.NewGuid(), OrderId = paidThisMonth.Id, DepotId = d3.Id, Kind = "SERVICE_ERROR", Status = status,
            RequestedBy = owner.Id, RequestedAt = Now.AddDays(-2), RequestedAmount = 10_000, Reason = "Lý do hoàn tiền kiểm thử",
            ApprovedAmount = status is "APPROVED" or "REFUNDED" ? 10_000 : null,
            DecidedBy = status == "REQUESTED" ? null : admin.Id, DecidedAt = status == "REQUESTED" ? null : Now.AddDays(-1),
            DecisionNote = status == "REQUESTED" ? null : "Đã xem xét",
            RefundedBy = status == "REFUNDED" ? admin.Id : null, RefundedAt = status == "REFUNDED" ? Now : null,
            RefundReference = status == "REFUNDED" ? "CK-01" : null
        };
        db.DepotSubscriptionRefunds.AddRange(Refund("REQUESTED"), Refund("APPROVED"), Refund("APPROVED"), Refund("REJECTED"), Refund("REFUNDED"));

        PickupRequest Pickup(string status) => new() { SellerId = seller.Id, TargetDepotId = d1.Id, Address = "Đà Nẵng", Status = status };
        db.PickupRequests.AddRange(Pickup("PENDING"), Pickup("PENDING"), Pickup("DONE"));
        InventoryBatch Batch(string status) => new() { DepotId = d1.Id, MaterialType = "PET", DeclaredWeightKg = 10, Status = status };
        db.InventoryBatches.AddRange(Batch("PAID"), Batch("PAID"), Batch("LISTED"));

        LiquidationLot Lot(string status) => new()
        {
            Id = Guid.NewGuid(), SellerId = seller.Id, Title = "Phiên kiểm thử", Description = "Mô tả", ScopeDetails = "Phạm vi",
            CollectionTerms = "Điều khoản", PublicArea = "Đà Nẵng", Address = "Đà Nẵng", ContactPhone = "0900000000",
            SurveyStart = Now.AddDays(-10), SurveyEnd = Now.AddDays(-9), BiddingStart = Now.AddDays(-8), OriginalEnd = Now.AddDays(-7),
            BiddingEnd = Now.AddDays(-7), CollectionDeadline = Now.AddDays(7), StartingPrice = 1000, BidIncrement = 100,
            Status = status, RequestHash = "hash", FormatVersion = 2, CollectionWindowHours = 48
        };
        var published = Lot("PUBLISHED");
        var awarded = Lot("AWARDED");
        var awarded2 = Lot("AWARDED");
        db.LiquidationLots.AddRange(published, awarded, awarded2);
        await db.SaveChangesAsync();

        LiquidationAgreement Agreement(LiquidationLot lot, Depot d, bool reported, bool resolved) => new()
        {
            LotId = lot.Id, DepotId = d.Id, BuyerId = owner.Id, Amount = 5000, FormatVersion = 2,
            AbandonReportedAt = reported ? Now.AddDays(-1) : null, AbandonReportedBy = reported ? seller.Id : null,
            AbandonReason = reported ? "Bên mua không đến lấy hàng" : null,
            Resolution = resolved ? "CONTINUE" : null, ResolvedAt = resolved ? Now : null, ResolvedBy = resolved ? admin.Id : null,
            ResolutionNote = resolved ? "Tiếp tục" : null
        };
        db.LiquidationAgreements.AddRange(Agreement(awarded, d1, true, false), Agreement(awarded, d2, true, true), Agreement(awarded2, d1, false, false));
        await db.SaveChangesAsync();
    }

    /// <summary>Số liệu đúng cho dữ liệu trên; verifiedFactories/totalFactories thay đổi khi test thêm nhà máy cũ.</summary>
    public static async Task AssertAsync(AppDbContext db, int verifiedFactories = 1, int totalFactories = 3)
    {
        var result = await new AdminOverviewService(db, new Clock()).GetOverviewAsync();
        var queue = result.Queue;
        Assert.Equal(2, queue.DepotVerifications);
        Assert.Equal(1, queue.FactoryVerifications);
        Assert.Equal(1, queue.SubscriptionOrders);
        Assert.Equal(1, queue.RefundsRequested);
        Assert.Equal(2, queue.RefundsAwaitingTransfer);
        Assert.Equal(1, queue.LiquidationDisputes);
        Assert.Equal(8, queue.Total);

        var kpi = result.Kpi;
        Assert.Equal(3, kpi.NewUsersLast7Days);
        Assert.Equal(2, kpi.NewUsersPrevious7Days);
        Assert.Equal(2, kpi.VerifiedDepots);
        Assert.Equal(5, kpi.TotalDepots);
        Assert.Equal(verifiedFactories, kpi.VerifiedFactories);
        Assert.Equal(totalFactories, kpi.TotalFactories);
        Assert.Equal(500_000, kpi.SubscriptionRevenueThisMonth);
        Assert.Equal(new Dictionary<string, int> { ["PENDING"] = 2, ["DONE"] = 1 }, kpi.PickupsByStatus);
        Assert.Equal(new Dictionary<string, int> { ["PAID"] = 2, ["LISTED"] = 1 }, kpi.BatchesByStatus);
        Assert.Equal(new Dictionary<string, int> { ["PUBLISHED"] = 1, ["AWARDED"] = 2 }, kpi.LiquidationLotsByStatus);
    }
}

public sealed class AdminOverviewServiceTests
{
    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task Empty_system_returns_zero_counts_and_empty_groups()
    {
        await using var db = NewDb();
        var result = await new AdminOverviewService(db, new AdminOverviewFixture.Clock()).GetOverviewAsync();
        Assert.Equal(0, result.Queue.Total);
        Assert.Equal(0, result.Kpi.SubscriptionRevenueThisMonth);
        Assert.Empty(result.Kpi.PickupsByStatus);
        Assert.Empty(result.Kpi.BatchesByStatus);
        Assert.Empty(result.Kpi.LiquidationLotsByStatus);
    }

    [Fact]
    public async Task Counts_only_actionable_items_and_legacy_rules()
    {
        await using var db = NewDb();
        await AdminOverviewFixture.SeedAsync(db);
        await AdminOverviewFixture.AssertAsync(db);

        // Nhà máy cũ (NULL) được tính là đã xác minh; báo bỏ mua của thỏa thuận V1 không thuộc hàng đợi V2.
        db.Factories.Add(new Retrack.API.Models.Factory { OwnerId = Guid.NewGuid(), Name = "NM cũ", Address = "C", VerificationStatus = null });
        db.LiquidationAgreements.Add(new LiquidationAgreement { LotId = Guid.NewGuid(), DepotId = Guid.NewGuid(), BuyerId = Guid.NewGuid(), Amount = 1, FormatVersion = 1, AbandonReportedAt = AdminOverviewFixture.Now });
        await db.SaveChangesAsync();
        await AdminOverviewFixture.AssertAsync(db, verifiedFactories: 2, totalFactories: 4);
    }
}

/// <summary>Chạy cùng dữ liệu trên PostgreSQL thật (schema tạm trong Retrack_TV2_test) để chắc truy vấn dịch được.</summary>
public sealed class AdminOverviewPostgresTests
{
    [AdminOverviewPostgresFact]
    public async Task Counts_match_on_postgres()
    {
        var source = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")!;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(source).Database);
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")).Database);
        var schema = "admin_overview_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(source);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(source) { SearchPath = schema + ",public", Pooling = false }.ConnectionString;
            var sql = await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../db/bootstrap/retrack-system.sql")));
            await using (var setup = new NpgsqlConnection(connection))
            {
                await setup.OpenAsync();
                await using var command = new NpgsqlCommand(sql[..sql.IndexOf("-- RETRACK_SCHEMA_END", StringComparison.Ordinal)] + "\nCOMMIT;", setup) { CommandTimeout = 180 };
                await command.ExecuteNonQueryAsync();
            }
            AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
            await using (var db = Open()) await AdminOverviewFixture.SeedAsync(db);
            await using (var db = Open()) await AdminOverviewFixture.AssertAsync(db);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}

public sealed class AdminOverviewPostgresFactAttribute : FactAttribute
{
    public AdminOverviewPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")))
            Skip = "Cần PostgreSQL test riêng (Retrack_TV2_test) để kiểm tra tổng quan Admin.";
    }
}

// Host HTTP chỉ trong test: xác thực giả lập, policy ADMIN và routing thật. Không kiểm tra chữ ký JWT.
public sealed class AdminOverviewHttpTests : IAsyncLifetime
{
    private WebApplication app = null!;
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        var name = Guid.NewGuid().ToString();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(name));
        builder.Services.AddSingleton<TimeProvider>(new AdminOverviewFixture.Clock());
        builder.Services.AddScoped<IUserRepository, UserRepository>();
        builder.Services.AddScoped<IMarketPriceRepository, MarketPriceRepository>();
        builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotStaffRepository, DepotStaffRepository>();
        builder.Services.AddScoped<IAdminService, AdminService>();
        builder.Services.AddScoped<IAdminOverviewService, AdminOverviewService>();
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminDashboardController).Assembly);
        builder.Services.AddAuthentication("OverviewTest").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("OverviewTest", _ => { });
        builder.Services.AddAuthorization();
        app = builder.Build();
        app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        using (var scope = app.Services.CreateScope())
            await AdminOverviewFixture.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (app != null) await app.DisposeAsync();
    }

    private async Task<HttpResponseMessage> Get(string? role)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/dashboard/overview");
        if (role != null) request.Headers.Add("X-Fixture-Role", role);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Overview_challenges_anonymous_and_forbids_every_other_role()
    {
        using var anonymous = await Get(null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        foreach (var role in new[] { "SELLER", "DEPOT_OWNER", "DEPOT_EMPLOYEE", "DRIVER", "FACTORY" })
        {
            using var forbidden = await Get(role);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
    }

    [Fact]
    public async Task Admin_receives_counts_only_with_stable_field_names()
    {
        using var response = await Get("ADMIN");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(text);
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(8, data.GetProperty("queue").GetProperty("total").GetInt32());
        Assert.Equal(2, data.GetProperty("queue").GetProperty("refundsAwaitingTransfer").GetInt32());
        // Khóa trạng thái giữ nguyên chữ hoa, không bị đổi sang camelCase.
        Assert.Equal(2, data.GetProperty("kpi").GetProperty("pickupsByStatus").GetProperty("PENDING").GetInt32());
        Assert.Equal(500_000, data.GetProperty("kpi").GetProperty("subscriptionRevenueThisMonth").GetDecimal());
        // Chỉ có số đếm: không lộ email, số điện thoại hay băm mật khẩu.
        foreach (var leaked in new[] { "@test.invalid", "0900000000", "passwordHash", "proofUrl" })
            Assert.DoesNotContain(leaked, text, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Fixture-Role"].ToString();
            if (string.IsNullOrEmpty(role)) return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, role)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
