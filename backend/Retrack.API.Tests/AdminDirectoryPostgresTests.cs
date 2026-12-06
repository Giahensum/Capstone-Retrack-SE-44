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
using Retrack.API.Controllers.Admin;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Middleware;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services;
using Xunit;
using Retrack.API.Services.Admin;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Tests;

// Tìm kiếm dùng ILike nên chạy trên PostgreSQL thật, mỗi test một schema riêng.
public sealed class AdminDirectoryPostgresTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 3, 0, 0, DateTimeKind.Utc);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string schema = "admindir_" + Guid.NewGuid().ToString("N");
        private string baseConnection = "";
        public string Connection { get; private set; } = "";
        public Guid Admin { get; } = Guid.NewGuid();

        public AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Connection).Options);

        public static AdminDirectoryService Service(AppDbContext db) => new(db,
            new AdminService(new UserRepository(db), new MarketPriceRepository(db), new AuditLogRepository(db), db, new DepotStaffRepository(db)),
            new Clock());

        public static async Task<Fixture> CreateAsync()
        {
            var f = new Fixture();
            f.baseConnection = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")!;
            var other = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION");
            if (new NpgsqlConnectionStringBuilder(f.baseConnection).Database != "Retrack_TV2_test" || string.IsNullOrWhiteSpace(other)
                || new NpgsqlConnectionStringBuilder(other).Database != "Retrack_TV2_test")
                throw new InvalidOperationException("Chỉ chạy trên Retrack_TV2_test với đủ hai biến kiểm thử.");
            await using var server = new NpgsqlConnection(f.baseConnection); await server.OpenAsync();
            await using (var create = new NpgsqlCommand($"CREATE SCHEMA {f.schema}", server)) await create.ExecuteNonQueryAsync();
            f.Connection = new NpgsqlConnectionStringBuilder(f.baseConnection) { SearchPath = f.schema, Pooling = false }.ConnectionString;
            await using var db = f.Db();
            await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
            db.Users.Add(NewUser("ADMIN", "Quản trị", f.Admin));
            await db.SaveChangesAsync();
            return f;
        }

        public async ValueTask DisposeAsync()
        {
            await using var server = new NpgsqlConnection(baseConnection); await server.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {schema} CASCADE", server); await drop.ExecuteNonQueryAsync();
        }
    }

    private static User NewUser(string role, string name, Guid? id = null, bool active = true, string phone = "0900000000")
    {
        var key = id ?? Guid.NewGuid();
        return new User
        {
            Id = key, Role = role, FullName = name, Email = $"{key:N}@test.invalid", Phone = phone, IsActive = active,
            PasswordHash = "SECRET-PASSWORD-HASH", BankAccountNumber = "SECRET-BANK-ACCOUNT"
        };
    }

    private static Depot NewDepot(AppDbContext db, string name, string verification = "APPROVED", bool ownerActive = true,
        string ownerName = "Chủ kho", string phone = "0900000000", User? owner = null)
    {
        if (owner == null) { owner = NewUser("DEPOT_OWNER", ownerName, active: ownerActive, phone: phone); db.Users.Add(owner); }
        var depot = new Depot { OwnerId = owner.Id, Name = name, Address = "Đà Nẵng", VerificationStatus = verification };
        db.Depots.Add(depot);
        return depot;
    }

    private static Factory NewFactory(AppDbContext db, string name, string? verification = "APPROVED", bool ownerActive = true, string ownerName = "Chủ nhà máy")
    {
        var owner = NewUser("FACTORY", ownerName, active: ownerActive);
        db.Users.Add(owner);
        var factory = new Factory
        {
            OwnerId = owner.Id, Name = name, Address = "Quảng Nam", VerificationStatus = verification, AcceptedMaterialsCsv = "PET, HDPE",
            CapacityKgPerMonth = 5000, MinimumPurityPercent = 90, BusinessLicenseUrl = "https://secret.invalid/license"
        };
        db.Factories.Add(factory);
        return factory;
    }

    private static void Subscribe(AppDbContext db, Depot depot, DateTime? paidUntil = null, DateTime? trialEnds = null) =>
        db.DepotSubscriptions.Add(new DepotSubscription
        {
            DepotId = depot.Id, PaidUntil = paidUntil, TrialEndsAt = trialEnds, TrialStartedAt = trialEnds?.AddDays(-14)
        });

    private static InventoryBatch Batch(Depot depot, string status, DateTime created, Guid? factory = null, int workflow = 0) => new()
    {
        DepotId = depot.Id, TargetFactoryId = factory, MaterialType = "PET", DeclaredWeightKg = 10, Status = status,
        CreatedAt = created, SettlementWorkflowVersion = workflow
    };

    [PostgresPickupFact]
    public async Task DepotListFiltersInDatabaseAndSummaryMatches()
    {
        await using var f = await Fixture.CreateAsync();
        await using (var db = f.Db())
        {
            Subscribe(db, NewDepot(db, "Kho An", ownerName: "Nguyễn Văn An", phone: "0911222333"), paidUntil: Now.AddDays(30));
            Subscribe(db, NewDepot(db, "Kho Bình", "SUBMITTED", ownerActive: false), paidUntil: Now.AddDays(3));
            Subscribe(db, NewDepot(db, "Kho Cường 100%_mới", "REJECTED"), trialEnds: Now.AddDays(-1));
            NewDepot(db, "Kho Dũng", "UNVERIFIED");
            Subscribe(db, NewDepot(db, "Kho Em"), trialEnds: Now);                                   // đúng hạn: đã hết
            Subscribe(db, NewDepot(db, "Kho Giang"), trialEnds: Now.AddDays(7));                     // đúng 7 ngày: sắp hết
            Subscribe(db, NewDepot(db, "Kho Hà"), paidUntil: Now.AddDays(-2), trialEnds: Now.AddDays(10)); // lấy hạn xa nhất
            await db.SaveChangesAsync();
        }
        await using var read = f.Db();
        var service = Fixture.Service(read);
        async Task<string[]> Names(AdminDirectoryQuery q) => (await service.DepotsAsync(q)).Items.Select(x => x.Name).ToArray();

        Assert.Equal(["Kho An", "Kho Hà"], await Names(new() { Subscription = "ACTIVE" }));
        Assert.Equal(["Kho Bình", "Kho Giang"], await Names(new() { Subscription = "EXPIRING" }));
        Assert.Equal(["Kho Cường 100%_mới", "Kho Em"], await Names(new() { Subscription = "EXPIRED" }));
        Assert.Equal(["Kho Dũng"], await Names(new() { Subscription = "NONE" }));
        Assert.Equal(["Kho Bình"], await Names(new() { OwnerStatus = "LOCKED" }));
        Assert.Equal(6, (await Names(new() { OwnerStatus = "ACTIVE" })).Length);
        Assert.Equal(["Kho Bình"], await Names(new() { Verification = "SUBMITTED", Subscription = "EXPIRING", OwnerStatus = "LOCKED" }));
        Assert.Equal(["Kho An"], await Names(new() { Search = "văn an" }));
        Assert.Equal(["Kho An"], await Names(new() { Search = "0911222" }));
        // Ký tự đại diện được hiểu là ký tự thường.
        Assert.Equal(["Kho Cường 100%_mới"], await Names(new() { Search = "%" }));
        Assert.Equal(["Kho Cường 100%_mới"], await Names(new() { Search = "_" }));
        Assert.Empty(await Names(new() { Search = "\\" }));

        var all = (await service.DepotsAsync(new())).Items;
        foreach (var state in new[] { "ACTIVE", "EXPIRING", "EXPIRED", "NONE" })
            Assert.Equal(all.Where(x => x.SubscriptionStatus == state).Select(x => x.Id), (await service.DepotsAsync(new() { Subscription = state })).Items.Select(x => x.Id));

        var summary = await service.DepotSummaryAsync();
        Assert.Equal((7, 4, 1, 1), (summary.Total, summary.Verified, summary.PendingVerification, summary.LockedOwner));
        Assert.Equal((2, 2, 2, 1), (summary.SubscriptionActive, summary.SubscriptionExpiring, summary.SubscriptionExpired, summary.SubscriptionNone));
        Assert.False(summary.SubscriptionEnabled);

        foreach (var bad in new AdminDirectoryQuery[]
        {
            new() { Page = 0 }, new() { PageSize = 101 }, new() { PageSize = 0 }, new() { Page = int.MaxValue, PageSize = 100 },
            new() { Verification = "x" }, new() { Subscription = "x" }, new() { OwnerStatus = "x" }, new() { Search = new string('a', 101) }
        })
            await Assert.ThrowsAsync<ArgumentException>(() => service.DepotsAsync(bad));
        await Assert.ThrowsAsync<ArgumentException>(() => service.FactoriesAsync(new() { Subscription = "ACTIVE" }));
    }

    [PostgresPickupFact]
    public async Task PaginationIsStableWhenNamesAreEqual()
    {
        await using var f = await Fixture.CreateAsync();
        await using (var db = f.Db())
        {
            for (var i = 0; i < 23; i++) { NewDepot(db, "Kho trùng tên"); NewFactory(db, "Nhà máy trùng tên"); }
            await db.SaveChangesAsync();
        }
        await using var read = f.Db();
        var service = Fixture.Service(read);
        var depots = new List<Guid>(); var factories = new List<Guid>();
        for (var page = 1; page <= 3; page++)
        {
            var d = await service.DepotsAsync(new() { Page = page, PageSize = 10 });
            var m = await service.FactoriesAsync(new() { Page = page, PageSize = 10 });
            Assert.Equal((23, 23), (d.TotalCount, m.TotalCount));
            depots.AddRange(d.Items.Select(x => x.Id)); factories.AddRange(m.Items.Select(x => x.Id));
        }
        Assert.Equal(23, depots.Distinct().Count());
        Assert.Equal(23, factories.Distinct().Count());
        Assert.Equal(depots.Take(10), (await service.DepotsAsync(new() { PageSize = 10 })).Items.Select(x => x.Id));
    }

    [PostgresPickupFact]
    public async Task DetailsCountInDatabaseAndDoNotLeakSensitiveData()
    {
        await using var f = await Fixture.CreateAsync();
        Guid depotId, factoryId, legacyId;
        await using (var db = f.Db())
        {
            var depot = NewDepot(db, "Kho chính");
            var owner = db.Users.Local.Single(u => u.Id == depot.OwnerId);
            var second = NewDepot(db, "Kho phụ", owner: owner);
            var factory = NewFactory(db, "Nhà máy Một");
            var factory2 = NewFactory(db, "Nhà máy Hai", "SUBMITTED", ownerActive: false);
            var factory3 = NewFactory(db, "Nhà máy Ba", null, ownerName: "Trần Thị Ba");
            depotId = depot.Id; factoryId = factory.Id; legacyId = factory3.Id;

            void Staff(string type, bool membership = true, bool account = true)
            {
                var user = NewUser(type, "Nhân sự", active: account);
                db.Users.Add(user);
                db.DepotStaffs.Add(new DepotStaff { DepotId = depot.Id, UserId = user.Id, StaffType = type, IsActive = membership });
            }
            Staff("DEPOT_EMPLOYEE"); Staff("DEPOT_EMPLOYEE"); Staff("DRIVER"); Staff("DRIVER", membership: false); Staff("DEPOT_EMPLOYEE", account: false);

            db.FactoryDepotPartnerships.AddRange(
                new FactoryDepotPartnership { DepotId = depot.Id, FactoryId = factory.Id, Status = "APPROVED", ContractStatus = "ACTIVE", ContractExpiresAt = Now.AddDays(1) },
                new FactoryDepotPartnership { DepotId = second.Id, FactoryId = factory.Id, Status = "APPROVED", ContractStatus = "ACTIVE", ContractExpiresAt = Now.AddDays(-1) },
                new FactoryDepotPartnership { DepotId = depot.Id, FactoryId = factory2.Id, Status = "APPROVED", ContractStatus = "ACTIVE", BlockedByFactory = true },
                new FactoryDepotPartnership { DepotId = depot.Id, FactoryId = factory3.Id, Status = "PENDING" });

            var seller = NewUser("SELLER", "Người bán"); db.Users.Add(seller);
            PickupRequest Pickup(string status, int daysAgo) => new() { SellerId = seller.Id, TargetDepotId = depot.Id, Address = "x", Status = status, CreatedAt = Now.AddDays(-daysAgo) };
            db.PickupRequests.AddRange(Pickup("PENDING", 1), Pickup("DONE", 2), Pickup("CANCELLED", 3), Pickup("AWAITING_PAYMENT", 40), Pickup("DONE", 41));
            db.InventoryBatches.AddRange(
                Batch(depot, "IN_TRANSIT", Now.AddDays(-1), factory.Id), Batch(depot, "DRAFT", Now.AddDays(-1)),
                Batch(depot, "PAID", Now.AddDays(-50), factory.Id), Batch(depot, "COMPLETED", Now.AddDays(-50), factory.Id),
                Batch(depot, "COMPLETED", Now.AddDays(-50), factory.Id, workflow: 1));

            var reviewer = f.Admin;
            db.DepotVerificationSubmissions.AddRange(
                new DepotVerificationSubmission { DepotId = depot.Id, Status = "REJECTED", SubmittedAt = Now.AddDays(-9), ReviewReason = "cũ" },
                new DepotVerificationSubmission { DepotId = depot.Id, Status = "APPROVED", SubmittedAt = Now.AddDays(-5), ReviewedAt = Now.AddDays(-4), ReviewedBy = reviewer, ReviewReason = "Đủ giấy tờ" });
            Subscribe(db, depot, paidUntil: Now.AddDays(20));
            db.DepotSubscriptionOrders.Add(new DepotSubscriptionOrder { Id = Guid.NewGuid(), DepotId = depot.Id, PayerId = depot.OwnerId, Amount = 199000,
                Status = "PAID", OrderCode = 1, PeriodStart = Now.AddDays(-10), PeriodEnd = Now.AddDays(20), CheckoutUrl = "https://secret.invalid/pay" });
            db.SystemConfigs.Add(new SystemConfig { ConfigKey = "BUSINESS_MODEL", ConfigValue = "DEPOT_SUBSCRIPTION" });
            await db.SaveChangesAsync();
        }
        await using var read = f.Db();
        var service = Fixture.Service(read);

        var d = await service.DepotAsync(depotId);
        Assert.Equal((2, 1, 1, 1), (d.ActiveEmployeeCount, d.ActiveDriverCount, d.FactoryPartnerCount, d.ActiveContractCount));
        Assert.Equal((3, 2, 2, 2), (d.RecentPickupCount, d.RecentBatchCount, d.OpenPickupCount, d.OpenBatchCount));
        Assert.Equal(("Quản trị", "Đủ giấy tờ"), (d.Verification.ReviewedByName, d.Verification.Reason));
        Assert.Equal(("ACTIVE", false, true), (d.Subscription.Status, d.Subscription.IsTrial, d.Subscription.Enabled));
        Assert.Equal((Now.AddDays(-10), Now.AddDays(20)), (d.Subscription.PeriodStart, d.Subscription.PeriodEnd));
        Assert.Equal("Kho phụ", Assert.Single(d.OtherSites).Name);

        var m = await service.FactoryAsync(factoryId);
        Assert.Equal((2, 1, 1, 2), (m.DepotPartnerCount, m.ActiveContractCount, m.RecentBatchCount, m.OpenBatchCount));
        Assert.Equal(["PET", "HDPE"], m.AcceptedMaterials);
        Assert.True(m.HasBusinessLicense); Assert.False(m.HasEnvironmentalLicense);
        Assert.Equal("APPROVED", (await service.FactoryAsync(legacyId)).Verification.Status);

        var list = await service.FactoriesAsync(new() { Verification = "APPROVED" });
        Assert.Equal(["Nhà máy Ba", "Nhà máy Một"], list.Items.Select(x => x.Name));
        Assert.Equal((2, 1), (list.Items[1].DepotPartnerCount, list.Items[1].ActiveContractCount));
        Assert.Equal("Nhà máy Hai", Assert.Single((await service.FactoriesAsync(new() { OwnerStatus = "LOCKED", Verification = "SUBMITTED" })).Items).Name);
        Assert.Equal("Nhà máy Ba", Assert.Single((await service.FactoriesAsync(new() { Search = "thị ba" })).Items).Name);
        var summary = await service.FactorySummaryAsync();
        Assert.Equal((3, 2, 1, 1, 1), (summary.Total, summary.Verified, summary.PendingVerification, summary.LockedOwner, summary.ActiveContracts));

        var json = JsonSerializer.Serialize(new object[] { d, m, list, await service.DepotsAsync(new()) });
        foreach (var secret in new[] { "SECRET", "secret.invalid", "PasswordHash", "BankAccount", "CheckoutUrl", "LicenseUrl", "Token" })
            Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.DepotAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.FactoryAsync(Guid.NewGuid()));
    }

    [PostgresPickupFact]
    public async Task LockAndUnlockGoThroughUserStatusAndWriteAuditOnce()
    {
        await using var f = await Fixture.CreateAsync();
        Depot depot, second, broken; Factory factory;
        await using (var db = f.Db())
        {
            depot = NewDepot(db, "Kho khóa");
            second = NewDepot(db, "Kho cùng chủ", owner: db.Users.Local.Single(u => u.Id == depot.OwnerId));
            factory = NewFactory(db, "Nhà máy khóa");
            var wrong = NewUser("SELLER", "Sai vai trò"); db.Users.Add(wrong);
            broken = NewDepot(db, "Kho sai liên kết", owner: wrong);
            await db.SaveChangesAsync();
        }
        async Task<T> Run<T>(Func<AdminDirectoryService, Task<T>> action) { await using var db = f.Db(); return await action(Fixture.Service(db)); }

        Assert.False((await Run(s => s.SetDepotOwnerActiveAsync(depot.Id, false, f.Admin))).Owner.IsActive);
        await Run(s => s.SetDepotOwnerActiveAsync(depot.Id, false, f.Admin));           // gửi lại
        Assert.False((await Run(s => s.DepotAsync(second.Id))).Owner.IsActive);          // ảnh hưởng mọi kho cùng chủ
        Assert.True((await Run(s => s.SetDepotOwnerActiveAsync(second.Id, true, f.Admin))).Owner.IsActive);
        Assert.False((await Run(s => s.SetFactoryOwnerActiveAsync(factory.Id, false, f.Admin))).Owner.IsActive);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(s => s.SetDepotOwnerActiveAsync(broken.Id, false, f.Admin)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Run(s => s.SetDepotOwnerActiveAsync(Guid.NewGuid(), false, f.Admin)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Run(s => s.SetFactoryOwnerActiveAsync(Guid.NewGuid(), false, f.Admin)));

        await using var check = f.Db();
        var logs = await check.AuditLogs.OrderBy(a => a.CreatedAt).ToListAsync();
        Assert.Equal(["DEACTIVATE", "ACTIVATE", "DEACTIVATE"], logs.Select(a => a.Action));
        Assert.All(logs, a => Assert.Equal((f.Admin, "User"), (a.UserId!.Value, a.EntityName)));
        Assert.Equal(new Guid?[] { depot.OwnerId, depot.OwnerId, factory.OwnerId }, logs.Select(a => a.EntityId));
        Assert.True((await check.Users.SingleAsync(u => u.Id == broken.OwnerId)).IsActive);
    }

    [PostgresPickupFact]
    public async Task EveryEndpointRequiresAdminAndMapsErrors()
    {
        await using var f = await Fixture.CreateAsync();
        Guid depotId, factoryId;
        await using (var db = f.Db())
        {
            depotId = NewDepot(db, "Kho HTTP").Id;
            factoryId = NewFactory(db, "Nhà máy HTTP").Id;
            await db.SaveChangesAsync();
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(f.Connection));
        builder.Services.AddSingleton<TimeProvider>(new Clock());
        builder.Services.AddScoped<IUserRepository, UserRepository>();
        builder.Services.AddScoped<IMarketPriceRepository, MarketPriceRepository>();
        builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotStaffRepository, DepotStaffRepository>();
        builder.Services.AddScoped<IAdminService, AdminService>();
        builder.Services.AddScoped<IAdminDirectoryService, AdminDirectoryService>();
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminDirectoryController).Assembly);
        builder.Services.AddAuthentication("DirectoryTest").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("DirectoryTest", _ => { });
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseExceptionHandling(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };

        async Task<HttpStatusCode> Send(string verb, string path, string? role, object? body = null)
        {
            using var request = new HttpRequestMessage(new HttpMethod(verb), "/api/admin/" + path);
            if (role != null) { request.Headers.Add("X-Fixture-Role", role); request.Headers.Add("X-Fixture-User", f.Admin.ToString()); }
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        var endpoints = new (string Verb, string Path)[]
        {
            ("GET", "depots"), ("GET", "depots/summary"), ("GET", $"depots/{depotId}"), ("PATCH", $"depots/{depotId}/owner-status"),
            ("GET", "factories"), ("GET", "factories/summary"), ("GET", $"factories/{factoryId}"), ("PATCH", $"factories/{factoryId}/owner-status")
        };
        foreach (var (verb, path) in endpoints)
        {
            object? body = verb == "PATCH" ? new { isActive = true } : null;
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(verb, path, null, body));
            foreach (var role in new[] { "SELLER", "DEPOT_OWNER", "DEPOT_EMPLOYEE", "DRIVER", "FACTORY" })
                Assert.Equal(HttpStatusCode.Forbidden, await Send(verb, path, role, body));
            Assert.Equal(HttpStatusCode.OK, await Send(verb, path, "ADMIN", body));
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Send("PATCH", $"depots/{depotId}/owner-status", "ADMIN", new { }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send("GET", "depots?pageSize=500", "ADMIN"));
        Assert.Equal(HttpStatusCode.OK, await Send("GET", "depots?search=http&verification=APPROVED&ownerStatus=ACTIVE&subscription=NONE", "ADMIN"));
        Assert.Equal(HttpStatusCode.NotFound, await Send("GET", $"depots/{Guid.NewGuid()}", "ADMIN"));
        Assert.Equal(HttpStatusCode.NotFound, await Send("GET", $"factories/{Guid.NewGuid()}", "ADMIN"));
        await using var check = f.Db();
        Assert.True(await check.Users.AllAsync(u => u.IsActive));
        Assert.Empty(await check.AuditLogs.ToListAsync());
    }

    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Fixture-Role", out var role)) return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, Request.Headers["X-Fixture-User"].ToString()), new Claim(ClaimTypes.Role, role.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
