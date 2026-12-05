using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Retrack.API.Controllers.Admin;
using Retrack.API.Data;
using Retrack.API.Middleware;
using Retrack.API.Models;
using Retrack.API.Services.Admin;
using Xunit;

namespace Retrack.API.Tests;

public sealed class AdminOrderControllerContractTests
{
    [Fact]
    public void Controller_is_admin_only_and_read_only()
    {
        var authorize = typeof(AdminOrderController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.Equal("ADMIN", authorize?.Roles);
        var actions = typeof(AdminOrderController).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.Equal(12, actions.Length);
        Assert.All(actions, method =>
        {
            Assert.IsType<HttpGetAttribute>(Assert.Single(method.GetCustomAttributes<HttpMethodAttribute>()));
            Assert.Null(method.GetCustomAttribute<AllowAnonymousAttribute>());
        });
    }
}

// HTTP, DI và PostgreSQL thật với schema bootstrap (có trigger updated_at) trong một schema riêng, dọn sau mỗi bài.
public sealed class AdminOrderOversightPostgresTests
{
    private const string Base = "/api/admin/orders";

    [PostgresPickupFact]
    public async Task Every_endpoint_requires_the_admin_role()
    {
        await using var f = await Fixture.CreateAsync();
        var paths = new[] { "pickups", "batches", "transport", "liquidations" }
            .SelectMany(x => new[] { $"{Base}/{x}", $"{Base}/{x}/summary", $"{Base}/{x}/{Guid.NewGuid()}" });
        foreach (var path in paths)
        {
            using var anonymous = await f.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            foreach (var role in new[] { "SELLER", "DEPOT_OWNER", "DEPOT_EMPLOYEE", "DRIVER", "FACTORY" })
                await f.Get(path, HttpStatusCode.Forbidden, role);
        }
        foreach (var x in new[] { "pickups", "batches", "transport", "liquidations" })
        {
            await f.Get($"{Base}/{x}");
            await f.Get($"{Base}/{x}/{Guid.NewGuid()}", HttpStatusCode.NotFound);
        }
    }

    [PostgresPickupFact]
    public async Task Pickups_filter_flag_stuck_orders_and_only_detail_exposes_phone()
    {
        await using var f = await Fixture.CreateAsync();
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now.AddHours(7));
        PickupRequest P(string status, int age, string address = "12 Lê Duẩn") => new()
        {
            SellerId = f.Seller.Id, TargetDepotId = f.Depot.Id, Status = status, Address = address,
            CreatedAt = now.AddDays(-age), UpdatedAt = now.AddDays(-age), GrossAmount = 150000, PlatformFeeAmount = 7777, PlatformFeePercentage = 5
        };
        var unpaid = P("AWAITING_PAYMENT", 6); unpaid.StockReceivedAt = now.AddDays(-4); unpaid.AcceptedCollectorId = f.Employee.Id;
        // Bàn giao mới 1 ngày: chưa kẹt dù đơn tạo lâu.
        var recent = P("AWAITING_PAYMENT", 9); recent.StockReceivedAt = now.AddDays(-1); recent.UpdatedAt = now.AddDays(-8);
        var sent = P("PAYMENT_SENT", 5);
        var done = P("DONE", 30);
        var overdue = P("PENDING", 1); overdue.CollectionDate = today.AddDays(-1);
        var future = P("PENDING", 10); future.CollectionDate = today.AddDays(1);
        var weighed = P("WEIGHED", 1);
        var literal = P("CANCELLED", 40, @"Hẻm 100%_a\b");
        var lookalike = P("CANCELLED", 40, "Hẻm 100xya-b");
        await f.Save(db =>
        {
            db.PickupRequests.AddRange(unpaid, recent, sent, done, overdue, future, weighed, literal, lookalike);
            db.PickupCheckIns.Add(new PickupCheckIn { PickupRequestId = unpaid.Id, EmployeeId = f.Employee.Id, ImageUrl = "https://example.test/a.jpg",
                Latitude = 16, Longitude = 108, CheckedInAt = now.AddDays(-5), PhotoTakenAt = now.AddDays(-5) });
            db.EmployeeCollectionEvents.Add(new EmployeeCollectionEvent { PickupRequestId = unpaid.Id, EmployeeId = f.Employee.Id, Kind = "HANDED_OVER",
                FromStatus = "SELLER_CONFIRMED", ToStatus = "AWAITING_PAYMENT", SnapshotJson = "{\"secret\":\"snapshot-raw\"}", CreatedAt = now.AddDays(-4) });
        });

        var all = await f.Get($"{Base}/pickups?pageSize=100");
        Assert.Equal(9, all.GetProperty("totalCount").GetInt32());
        var codes = all.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetGuid(),
            x => x.GetProperty("stuckCode").GetString());
        Assert.Equal("AWAITING_PAYMENT", codes[unpaid.Id]);
        Assert.Equal("PAYMENT_CONFIRM", codes[sent.Id]);
        Assert.Equal("SCHEDULE_OVERDUE", codes[overdue.Id]);
        foreach (var ok in new[] { recent, done, future, weighed, literal }) Assert.Null(codes[ok.Id]);

        var stuck = await f.Get($"{Base}/pickups?stuckOnly=true");
        Assert.Equal(new[] { unpaid.Id, sent.Id, overdue.Id }.Order(), Ids(stuck).Order());
        Assert.All(stuck.GetProperty("items").EnumerateArray(), x => Assert.True(x.GetProperty("isStuck").GetBoolean()));
        var both = await f.Get($"{Base}/pickups?stuckOnly=true&status=awaiting_payment");
        Assert.Equal(unpaid.Id, Assert.Single(Ids(both)));

        var summary = await f.Get($"{Base}/pickups/summary?status=DONE&stuckOnly=true");
        Assert.Equal(9, summary.GetProperty("total").GetInt32());
        Assert.Equal(3, summary.GetProperty("stuck").GetInt32());
        var byStatus = summary.GetProperty("byStatus").EnumerateArray().ToDictionary(x => x.GetProperty("status").GetString()!, x => x.GetProperty("count").GetInt32());
        Assert.Equal(2, byStatus["AWAITING_PAYMENT"]);
        Assert.Equal(2, byStatus["PENDING"]);

        // Ký tự đại diện của ILIKE phải được hiểu theo nghĩa đen.
        Assert.Equal(literal.Id, Assert.Single(Ids(await f.Get($"{Base}/pickups?search={Uri.EscapeDataString(@"100%_a\b")}"))));
        Assert.Equal(unpaid.Id, Assert.Single(Ids(await f.Get($"{Base}/pickups?search={Uri.EscapeDataString("#" + unpaid.Id.ToString()[..8].ToUpper())}"))));
        Assert.Equal(9, (await f.Get($"{Base}/pickups?search={f.Seller.Phone}")).GetProperty("totalCount").GetInt32());

        var list = all.GetRawText();
        Assert.DoesNotContain(f.Seller.Phone!, list);
        var detail = await f.Get($"{Base}/pickups/{unpaid.Id}");
        var raw = detail.GetRawText();
        Assert.Contains(f.Seller.Phone!, raw);
        foreach (var secret in new[] { "hash-bi-mat", "passwordHash", f.Seller.Email, "snapshot-raw", "7777", "platformFee", "a.jpg" })
        {
            Assert.DoesNotContain(secret, raw);
            Assert.DoesNotContain(secret, list);
        }
        var timeline = detail.GetProperty("timeline").EnumerateArray().Select(x => x.GetProperty("code").GetString()).ToList();
        Assert.Equal(["CREATED", "CHECK_IN", "HANDED_OVER"], timeline);
        Assert.Equal("AWAITING_PAYMENT", detail.GetProperty("summary").GetProperty("stuckCode").GetString());
    }

    [PostgresPickupFact]
    public async Task Paging_is_stable_bounded_and_dates_use_vietnam_days()
    {
        await using var f = await Fixture.CreateAsync();
        var same = new DateTime(2026, 1, 10, 17, 30, 0, DateTimeKind.Utc); // 00:30 ngày 11 giờ Việt Nam.
        var rows = Enumerable.Range(0, 7).Select(_ => new PickupRequest { SellerId = f.Seller.Id, Address = "A", Status = "DONE", CreatedAt = same, UpdatedAt = same }).ToList();
        var before = new PickupRequest { SellerId = f.Seller.Id, Address = "A", Status = "DONE", CreatedAt = same.AddHours(-1), UpdatedAt = same };
        await f.Save(db => db.PickupRequests.AddRange(rows.Append(before)));

        var paged = new List<Guid>();
        for (var page = 1; page <= 4; page++) paged.AddRange(Ids(await f.Get($"{Base}/pickups?from=2026-01-11&to=2026-01-11&pageSize=2&page={page}")));
        Assert.Equal(7, paged.Count);
        Assert.Equal(rows.Select(x => x.Id).Order(), paged.Order());
        Assert.Equal(paged, Ids(await f.Get($"{Base}/pickups?from=2026-01-11&pageSize=100")));
        Assert.Equal(before.Id, Assert.Single(Ids(await f.Get($"{Base}/pickups?to=2026-01-10"))));
        Assert.Empty(Ids(await f.Get($"{Base}/pickups?page=2147483647&pageSize=100")));
        foreach (var bad in new[] { "page=0", "pageSize=0", "pageSize=101", "from=2026-02-01&to=2026-01-01", "from=0001-01-01", "search=" + new string('a', 101) })
            await f.Get($"{Base}/pickups?{bad}", HttpStatusCode.BadRequest);
    }

    [PostgresPickupFact]
    public async Task Batches_and_transport_flags_follow_real_workflow_states()
    {
        await using var f = await Fixture.CreateAsync();
        var now = DateTime.UtcNow;
        InventoryBatch B(string status, int age, int version = 1) => new()
        {
            DepotId = f.Depot.Id, TargetFactoryId = f.Factory.Id, Status = status, MaterialType = "PET", DeclaredWeightKg = 100,
            SettlementWorkflowVersion = version, CreatedAt = now.AddDays(-age), UpdatedAt = now.AddDays(-age), Code = "LO-" + Guid.NewGuid().ToString("N")[..10]
        };
        var late = B("SETTLEMENT_PENDING", 1); late.SettlementProposedAt = now.AddDays(-8);
        var waiting = B("SETTLEMENT_PENDING", 10); waiting.SettlementProposedAt = now.AddDays(-6);
        var unconfirmed = B("COMPLETED", 4);
        var legacy = B("COMPLETED", 90, 0);
        var market = B("MARKETPLACE", 90); market.TargetFactoryId = null;
        var noDriver = B("TRANSPORT_READY", 5);
        var incident = B("IN_TRANSIT", 0);
        var received = B("RECEIVED", 0); received.FactoryReceivedAt = now;
        var external = B("TRANSPORT_READY", 0); external.ShippingMethod = "EXTERNAL";
        TransportJob J(InventoryBatch batch, string status, int age, Guid? driver = null) => new()
            { BatchId = batch.Id, Status = status, DriverId = driver, CreatedAt = now.AddDays(-age), UpdatedAt = now.AddDays(-age) };
        var pendingJob = J(noDriver, "PENDING", 3);
        var incidentJob = J(incident, "IN_TRANSIT", 0, f.Driver.Id);
        var deliveredJob = J(received, "DELIVERED", 20, f.Driver.Id);
        var externalJob = J(external, "EXTERNAL_WAITING", 0);
        var quote = new ShippingQuote { OwnerId = f.Owner.Id, DepotId = f.Depot.Id, FactoryId = f.Factory.Id, MaterialType = "PET", WeightKg = 100,
            Method = "EXTERNAL", Provider = "DEMO", Factor = 1, ExpiresAt = now.AddHours(1) };
        var shipment = new ExternalShipment { BatchId = external.Id, QuoteId = quote.Id, OperationId = Guid.NewGuid(), Provider = "DEMO", Status = "UNKNOWN",
            ContactJson = "{\"phone\":\"contact-raw\"}" };
        await f.Save(db =>
        {
            db.InventoryBatches.AddRange(late, waiting, unconfirmed, legacy, market, noDriver, incident, received, external);
            db.TransportJobs.AddRange(pendingJob, incidentJob, deliveredJob, externalJob);
            db.ShippingQuotes.Add(quote); db.ExternalShipments.Add(shipment);
            db.ShippingEvents.Add(new ShippingEvent { ShipmentId = shipment.Id, Status = "BOOKING", Source = "OWNER", CreatedAt = now.AddMinutes(-3) });
            db.DriverDeliveryEvents.Add(new DriverDeliveryEvent { JobId = incidentJob.Id, DriverId = f.Driver.Id, OperationId = Guid.NewGuid(),
                Action = "incident", Reason = "Xe hỏng giữa đường cần hỗ trợ" });
            db.BatchWorkflowEvents.Add(new BatchWorkflowEvent { BatchId = late.Id, ActorId = f.FactoryOwner.Id, Action = "PRICE_PROPOSED",
                FromStatus = "VERIFIED", ToStatus = "SETTLEMENT_PENDING", Revision = 1, SnapshotJson = "{\"raw\":\"workflow-raw\"}", CreatedAt = now.AddDays(-8) });
            db.PlatformTransactions.Add(new PlatformTransaction { SourceType = "BATCH_ORDER", SourceId = unconfirmed.Id, TransactionAmount = 500000, FeeAmount = 0 });
        });

        var stuckBatches = await f.Get($"{Base}/batches?stuckOnly=true&pageSize=100");
        Assert.Equal(new[] { late.Id, unconfirmed.Id, noDriver.Id }.Order(), Ids(stuckBatches).Order());
        Assert.Equal(2, (await f.Get($"{Base}/batches?status=SETTLEMENT_PENDING")).GetProperty("totalCount").GetInt32());
        Assert.Equal(late.Id, Assert.Single(Ids(await f.Get($"{Base}/batches?search={late.Code}"))));
        Assert.Equal(3, (await f.Get($"{Base}/batches/summary")).GetProperty("stuck").GetInt32());

        var batch = await f.Get($"{Base}/batches/{late.Id}");
        Assert.Equal("SETTLEMENT_PENDING", batch.GetProperty("summary").GetProperty("stuckCode").GetString());
        Assert.Contains(batch.GetProperty("timeline").EnumerateArray(), x => x.GetProperty("code").GetString() == "PRICE_PROPOSED"
            && x.GetProperty("actorName").GetString() == f.FactoryOwner.FullName);
        Assert.DoesNotContain("workflow-raw", batch.GetRawText());
        Assert.DoesNotContain("hash-bi-mat", batch.GetRawText());
        var paid = await f.Get($"{Base}/batches/{unconfirmed.Id}");
        Assert.Equal(500000m, paid.GetProperty("recordedPayment").GetProperty("amount").GetDecimal());

        var jobs = await f.Get($"{Base}/transport?pageSize=100");
        var codes = jobs.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetGuid(), x => x.GetProperty("stuckCode").GetString());
        Assert.Equal("NO_DRIVER", codes[pendingJob.Id]);
        Assert.Equal("INCIDENT", codes[incidentJob.Id]);
        Assert.Equal("CARRIER_UNKNOWN", codes[externalJob.Id]);
        Assert.Null(codes[deliveredJob.Id]);
        Assert.Equal(3, (await f.Get($"{Base}/transport?stuckOnly=true")).GetProperty("totalCount").GetInt32());
        Assert.Equal(3, (await f.Get($"{Base}/transport/summary")).GetProperty("stuck").GetInt32());
        Assert.Equal(2, (await f.Get($"{Base}/transport?search={f.Driver.Phone}")).GetProperty("totalCount").GetInt32());
        Assert.DoesNotContain(f.Driver.Phone!, jobs.GetRawText());

        var job = await f.Get($"{Base}/transport/{incidentJob.Id}");
        Assert.Contains(f.Driver.Phone!, job.GetRawText());
        Assert.Contains(job.GetProperty("timeline").EnumerateArray(), x => x.GetProperty("code").GetString() == "DRIVER_INCIDENT");
        var carrier = await f.Get($"{Base}/transport/{externalJob.Id}");
        Assert.Equal("UNKNOWN", carrier.GetProperty("carrier").GetProperty("status").GetString());
        Assert.Contains(carrier.GetProperty("timeline").EnumerateArray(), x => x.GetProperty("code").GetString() == "CARRIER_BOOKING");
        Assert.DoesNotContain("contact-raw", carrier.GetRawText());
    }

    [PostgresPickupFact]
    public async Task Liquidation_lots_report_overdue_disputed_and_unclosed_sessions()
    {
        await using var f = await Fixture.CreateAsync();
        var now = DateTime.UtcNow;
        LiquidationLot L(string title, string status, DateTime end, DateTime deadline, short version = 2) => new()
        {
            Id = Guid.NewGuid(), SellerId = f.Seller.Id, Title = title, Description = "Mô tả", ScopeDetails = "Phạm vi", CollectionTerms = "Điều kiện",
            PublicArea = "Hải Châu", Address = "Địa chỉ riêng", ContactPhone = "0900000999", Status = status, FormatVersion = version,
            SurveyStart = end.AddDays(-3), SurveyEnd = end.AddDays(-2), BiddingStart = end.AddDays(-1), OriginalEnd = end, BiddingEnd = end,
            CollectionDeadline = deadline, StartingPrice = 1000, BidIncrement = 1000, RequestHash = Guid.NewGuid().ToString("N"),
            CreatedAt = end.AddDays(-4)
        };
        var unclosed = L("Chưa chốt", "PUBLISHED", now.AddHours(-3), now.AddDays(3));
        var open = L("Đang mở", "PUBLISHED", now.AddDays(1), now.AddDays(3));
        var overdue = L("Quá hạn", "AWARDED", now.AddDays(-5), now.AddDays(-1));
        var completed = L("Hoàn tất", "AWARDED", now.AddDays(-9), now.AddDays(-7));
        var disputed = L("Tranh chấp", "AWARDED", now.AddDays(-5), now.AddDays(-1));
        var legacy = L("Phiên V1", "PUBLISHED", now.AddDays(-3), now.AddDays(3), 1);
        LiquidationAgreement A(LiquidationLot lot) => new()
            { LotId = lot.Id, DepotId = f.Depot.Id, BuyerId = f.Owner.Id, Amount = 200000, FormatVersion = 2, CreatedAt = lot.BiddingEnd };
        var late = A(overdue);
        var finished = A(completed);
        finished.PaymentReference = "REF"; finished.PaymentReportedAt = now.AddDays(-8); finished.PaymentConfirmedAt = now.AddDays(-8);
        finished.SellerHandedOverAt = now.AddDays(-8); finished.OwnerCollectedAt = now.AddDays(-8);
        var abandon = A(disputed);
        abandon.AbandonReportedAt = now.AddDays(-3); abandon.AbandonReportedBy = f.Seller.Id; abandon.AbandonReason = "Kho không đến lấy hàng";
        await f.Save(db =>
        {
            db.LiquidationLots.AddRange(unclosed, open, overdue, completed, disputed, legacy);
            db.LiquidationAgreements.AddRange(late, finished, abandon);
        });

        var list = await f.Get($"{Base}/liquidations?pageSize=100");
        Assert.Equal(5, list.GetProperty("totalCount").GetInt32());
        var codes = list.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetGuid(), x => x.GetProperty("stuckCode").GetString());
        Assert.Equal("NOT_CLOSED", codes[unclosed.Id]);
        Assert.Equal("COLLECTION_OVERDUE", codes[overdue.Id]);
        Assert.Equal("DISPUTE", codes[disputed.Id]);
        Assert.Null(codes[open.Id]);
        Assert.Null(codes[completed.Id]);
        Assert.Equal(3, (await f.Get($"{Base}/liquidations?stuckOnly=true")).GetProperty("totalCount").GetInt32());
        var summary = await f.Get($"{Base}/liquidations/summary");
        Assert.Equal(5, summary.GetProperty("total").GetInt32());
        Assert.Equal(3, summary.GetProperty("stuck").GetInt32());
        Assert.Equal(3, (await f.Get($"{Base}/liquidations?status=AWARDED")).GetProperty("totalCount").GetInt32());
        Assert.Equal(disputed.Id, Assert.Single(Ids(await f.Get($"{Base}/liquidations?search={Uri.EscapeDataString("Tranh chấp")}"))));
        Assert.DoesNotContain("0900000999", list.GetRawText());
        Assert.DoesNotContain("Địa chỉ riêng", list.GetRawText());
        await f.Get($"{Base}/liquidations/{legacy.Id}", HttpStatusCode.NotFound);

        var detail = await f.Get($"{Base}/liquidations/{disputed.Id}");
        Assert.Equal("DISPUTED", detail.GetProperty("agreements")[0].GetProperty("stage").GetString());
        Assert.Contains(f.Owner.Phone!, detail.GetRawText());
        Assert.Contains(detail.GetProperty("timeline").EnumerateArray(), x => x.GetProperty("code").GetString() == "ABANDON_REPORTED");
        Assert.DoesNotContain("hash-bi-mat", detail.GetRawText());
        Assert.DoesNotContain("requestHash", detail.GetRawText());
    }

    private static List<Guid> Ids(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();

    private sealed class Fixture : IAsyncDisposable
    {
        private NpgsqlConnection admin = null!;
        private WebApplication app = null!;
        private string schema = "", scoped = "";
        public HttpClient Client { get; private set; } = null!;
        public User Seller = UserFor("SELLER", "0901000001"), Owner = UserFor("DEPOT_OWNER", "0901000002"),
            Employee = UserFor("DEPOT_EMPLOYEE", "0901000003"), Driver = UserFor("DRIVER", "0901000004"), FactoryOwner = UserFor("FACTORY", "0901000005");
        public Depot Depot = null!;
        public Factory Factory = null!;

        private static User UserFor(string role, string phone) => new()
            { Role = role, Phone = phone, Email = $"{Guid.NewGuid():N}@test.invalid", FullName = "Người " + role, PasswordHash = "hash-bi-mat" };

        private AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(scoped).Options);

        public static async Task<Fixture> CreateAsync()
        {
            var f = new Fixture();
            var connection = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")!;
            Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(connection).Database);
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "db", "bootstrap"))) root = root.Parent;
            var sql = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "db", "bootstrap", "retrack-system.sql"));
            sql = sql[..sql.IndexOf("-- RETRACK_SCHEMA_END", StringComparison.Ordinal)]
                .Replace("SET LOCAL retrack.seed_demo = 'on';", "SET LOCAL retrack.seed_demo = 'off';") + "\nCOMMIT;";
            f.schema = "adm_orders_" + Guid.NewGuid().ToString("N");
            f.admin = new NpgsqlConnection(connection);
            await f.admin.OpenAsync();
            await using (var create = new NpgsqlCommand($"CREATE SCHEMA {f.schema}", f.admin)) await create.ExecuteNonQueryAsync();
            f.scoped = new NpgsqlConnectionStringBuilder(connection) { SearchPath = f.schema, Pooling = false, CommandTimeout = 120 }.ConnectionString;
            await using (var target = new NpgsqlConnection(f.scoped))
            {
                await target.OpenAsync();
                await using var command = new NpgsqlCommand(sql, target) { CommandTimeout = 180 };
                await command.ExecuteNonQueryAsync();
            }

            f.Depot = new Depot { OwnerId = f.Owner.Id, Name = "Kho Giám Sát", Address = "Địa chỉ kho", VerificationStatus = "APPROVED" };
            f.Factory = new Factory { OwnerId = f.FactoryOwner.Id, Name = "Nhà máy Giám Sát", Address = "Địa chỉ nhà máy", VerificationStatus = "APPROVED" };
            await f.Save(db =>
            {
                db.Users.AddRange(f.Seller, f.Owner, f.Employee, f.Driver, f.FactoryOwner);
                db.Depots.Add(f.Depot); db.Factories.Add(f.Factory);
            });

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(f.scoped));
            builder.Services.AddScoped<IAdminOrderOversightService, AdminOrderOversightService>();
            builder.Services.AddControllers().AddApplicationPart(typeof(AdminOrderController).Assembly);
            builder.Services.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions, Auth>("Fixture", _ => { });
            builder.Services.AddAuthorization();
            f.app = builder.Build();
            f.app.UseExceptionHandling(); f.app.UseAuthentication(); f.app.UseAuthorization(); f.app.MapControllers();
            await f.app.StartAsync();
            f.Client = new HttpClient { BaseAddress = new Uri(f.app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            return f;
        }

        public async Task Save(Action<AppDbContext> change)
        {
            await using var db = Context();
            change(db);
            await db.SaveChangesAsync();
        }

        // Trả phần data của ApiResponse.
        public async Task<JsonElement> Get(string path, HttpStatusCode expected = HttpStatusCode.OK, string role = "ADMIN")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Fixture-Role", role);
            using var response = await Client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"GET {path}: {(int)response.StatusCode} {body}");
            if (expected != HttpStatusCode.OK) return default;
            // Giải mã lại để so chuỗi tiếng Việt, không bị escape \uXXXX.
            using var json = JsonDocument.Parse(body);
            var plain = JsonSerializer.Serialize(json.RootElement.GetProperty("data"),
                new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            return JsonDocument.Parse(plain).RootElement.Clone();
        }

        public async ValueTask DisposeAsync()
        {
            Client?.Dispose();
            if (app != null) await app.DisposeAsync();
            await using (var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin) { CommandTimeout = 120 }) await drop.ExecuteNonQueryAsync();
            await admin.DisposeAsync();
        }
    }

    private sealed class Auth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Fixture-Role", out var role)) return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, role.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
