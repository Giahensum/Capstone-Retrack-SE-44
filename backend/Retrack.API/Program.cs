using System.Text;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Retrack.API.Services.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Retrack.API.Data;
using Retrack.API.Middleware;
using Retrack.API.Repositories;
using Retrack.API.Services;
using Retrack.API.Helpers;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    // EventLog trên Windows có thể từ chối ghi và che mất lỗi trả về từ API local.
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole();
    builder.Logging.AddDebug();
    Retrack.API.Helpers.LocalEnvironment.Load(Path.Combine(builder.Environment.ContentRootPath, ".env"));
    // Nạp lại biến môi trường sau .env; tham số dòng lệnh vẫn có ưu tiên cao nhất.
    builder.Configuration.AddEnvironmentVariables().AddCommandLine(args);
}

// ===== DATABASE =====
// Realtime (SignalR): interceptor phát tín hiệu "dữ liệu đã đổi" (đấu giá, thu gom, lô hàng, hợp đồng) sau khi commit.
builder.Services.AddRealtime();
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"))
        .AddInterceptors(sp.GetRequiredService<RealtimeChangeInterceptor>()));

builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotSubscriptionRepository, DepotSubscriptionRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotSubscriptionService, Retrack.API.Services.Depot.DepotSubscriptionService>();
builder.Services.AddHostedService<Retrack.API.Services.Depot.SubscriptionReconciliationWorker>();

// ===== AUTHENTICATION (JWT) =====
var jwtKey = builder.Configuration["Jwt:Key"]!;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                if (!Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
                {
                    context.Fail("Invalid identity.");
                    return;
                }
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, context.HttpContext.RequestAborted);
                var role = context.Principal?.FindFirstValue(ClaimTypes.Role);
                if (user == null || !user.IsActive || user.Role != role ||
                    ((role is "DEPOT_EMPLOYEE" or "DRIVER") && !await db.DepotStaffs.AnyAsync(
                        s => s.UserId == id && s.StaffType == role && s.IsActive, context.HttpContext.RequestAborted)))
                    context.Fail("Account or depot membership is inactive.");
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddOptions<Retrack.API.Services.Depot.DepotCapacityOptions>()
    .Bind(builder.Configuration.GetSection("DepotCapacity")).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddVerificationRateLimits();
builder.Services.AddSingleton<Retrack.API.Helpers.OtpAttemptLimiter>();
builder.Services.AddOptions<Retrack.API.Services.Depot.VerificationScannerOptions>()
    .Bind(builder.Configuration.GetSection("VerificationScanner"))
    .Validate(x => x.Mode is "Disabled" or "ClamAv", "VerificationScanner:Mode cần là Disabled hoặc ClamAv.")
    .Validate(x => x.Port is >= 1 and <= 65535 && x.TimeoutSeconds is >= 1 and <= 30
        && !string.IsNullOrWhiteSpace(x.Host) && x.Host.Length <= 253, "Cấu hình scanner không hợp lệ.")
    .ValidateOnStart();
builder.Services.AddSingleton<Retrack.API.Services.Interfaces.IVerificationFileScanner, Retrack.API.Services.Depot.VerificationFileScanner>();
builder.Services.AddOptions<Retrack.API.Services.Shared.VerificationStorageOptions>()
    .Bind(builder.Configuration.GetSection("VerificationStorage"))
    .Validate(x => x.Provider is "Database" or "Cloudinary", "VerificationStorage:Provider cần là Database hoặc Cloudinary.")
    .ValidateOnStart();
builder.Services.AddHttpClient(Retrack.API.Services.Shared.CloudinaryVerificationStorage.HttpClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddSingleton<Retrack.API.Services.Interfaces.IVerificationDocumentStorage, Retrack.API.Services.Shared.CloudinaryVerificationStorage>();

// ===== CORS =====
var configuredFrontendOrigins = (builder.Configuration["Frontend:Url"] ?? "http://localhost:5173")
    .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(o => o.TrimEnd('/'));
var allowedCorsOrigins = configuredFrontendOrigins
    .Concat(new[]
    {
        "http://localhost:5173",
        "http://127.0.0.1:5173",
        "https://retrack.ksource.online",
        "https://www.retrack.ksource.online",
    })
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
        policy.WithOrigins(allowedCorsOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());
});

// ===== DEPENDENCY INJECTION =====
// Repositories
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryRepository, Retrack.API.Repositories.FactoryRepository>();
builder.Services.AddScoped<IPickupRequestRepository, PickupRequestRepository>();
builder.Services.AddScoped<IMarketPriceRepository, MarketPriceRepository>();
builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.ISellerRepository, Retrack.API.Repositories.SellerRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IPasswordResetOtpRepository, Retrack.API.Repositories.PasswordResetOtpRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.ISellerService, Retrack.API.Services.Seller.SellerService>();
builder.Services.AddHttpClient<Retrack.API.Services.Interfaces.ISellerAiService, Retrack.API.Services.Seller.SellerAiService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotOwnerRepository, DepotOwnerRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotVerificationRepository, DepotVerificationRepository>();
builder.Services.AddScoped<Retrack.API.Services.Depot.DepotVerificationService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotOperationsRepository, DepotOperationsRepository>();
builder.Services.AddScoped<Retrack.API.Services.Depot.DepotOperationsService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotDispatchRepository, DepotDispatchRepository>();
builder.Services.AddScoped<Retrack.API.Services.Depot.DepotDispatchService>();

builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotPaymentReadRepository, DepotPaymentReadRepository>();

builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotUnitOfWork, DepotUnitOfWork>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotPaymentRepository, DepotPaymentRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotPaymentService, Retrack.API.Services.Depot.DepotPaymentService>();

builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotBatchRepository, DepotBatchRepository>();

builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotReportRepository, DepotReportRepository>();

builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotPartnershipRepository, DepotPartnershipRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotPartnershipService, Retrack.API.Services.Depot.DepotPartnershipService>();

Retrack.API.Services.Staff.StaffWorkflowRegistration.AddStaffWorkflows(builder.Services);

// Services - Admin
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IEmailService, Retrack.API.Services.Shared.EmailService>();
builder.Services.Configure<Retrack.API.Services.Shared.RecaptchaOptions>(builder.Configuration.GetSection("ReCaptcha"));
builder.Services.AddHttpClient<Retrack.API.Services.Interfaces.IRecaptchaService, Retrack.API.Services.Shared.RecaptchaService>((sp, c) =>
{
    var timeout = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Retrack.API.Services.Shared.RecaptchaOptions>>().Value.TimeoutSeconds;
    c.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeout, 3, 30));
});
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IStaffProfileRepository, StaffProfileRepository>();
builder.Services.AddScoped<Retrack.API.Services.Staff.IStaffProfileService, Retrack.API.Services.Staff.StaffProfileService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.ICloudinaryService, Retrack.API.Services.Shared.CloudinaryService>();
builder.Services.AddScoped<IPickupService, PickupService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotService, Retrack.API.Services.Depot.DepotService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IInventoryService, Retrack.API.Services.Depot.InventoryService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotInventoryRepository, DepotInventoryRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotBuyingPriceRepository, DepotBuyingPriceRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotBuyingPriceService, Retrack.API.Services.Depot.DepotBuyingPriceService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotStockRepository, DepotStockRepository>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<Retrack.API.Services.Liquidation.LiquidationClosingWorker>();
// Phiên thanh lý nhiều hạng mục (V2): một service phục vụ Chủ kho, Seller và Admin xử lý báo bỏ mua.
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.ILiquidationV2Repository, LiquidationV2Repository>();
builder.Services.AddScoped<Retrack.API.Services.Liquidation.LiquidationV2Service>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.ILiquidationV2Service>(sp => sp.GetRequiredService<Retrack.API.Services.Liquidation.LiquidationV2Service>());
builder.Services.AddScoped<Retrack.API.Services.Interfaces.ISellerLiquidationV2Service>(sp => sp.GetRequiredService<Retrack.API.Services.Liquidation.LiquidationV2Service>());
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IAdminLiquidationService>(sp => sp.GetRequiredService<Retrack.API.Services.Liquidation.LiquidationV2Service>());
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotStockService, Retrack.API.Services.Depot.DepotStockService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotProofService, Retrack.API.Services.Depot.DepotProofService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IBatchService, Retrack.API.Services.Depot.BatchService>();
builder.Services.AddScoped<Retrack.API.Services.Depot.BatchSettlementService>();
builder.Services.AddScoped<Retrack.API.Services.Depot.BatchReturnService>();
builder.Services.AddScoped<Retrack.API.Services.Factory.FactoryQualityResolutionService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IDepotStaffRepository, DepotStaffRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IStaffService, Retrack.API.Services.Depot.StaffService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IDepotReportService, Retrack.API.Services.Depot.DepotReportService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<IAdminOverviewService, AdminOverviewService>();
builder.Services.AddScoped<IAdminDirectoryService, AdminDirectoryService>();
builder.Services.AddScoped<Retrack.API.Services.Admin.IAdminOrderOversightService, Retrack.API.Services.Admin.AdminOrderOversightService>();
builder.Services.AddScoped<IAdminAuditService, AdminAuditService>();
// PayOS thanh toán phí nền tảng (cấu hình qua PayOS__* trong .env / biến môi trường)
builder.Services.Configure<Retrack.API.Services.Depot.PayOsOptions>(builder.Configuration.GetSection("PayOS"));
builder.Services.AddHttpClient<Retrack.API.Services.Depot.IPayOsClient, Retrack.API.Services.Depot.PayOsClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
// Hoàn tiền GÓI Depot tự động qua chi hộ (chỉ tiền gói; không thu chi tiền hàng). Nhà cung cấp do Admin chọn (payout.provider, mặc định SIMULATED).
// payOS kênh CHI có bộ khóa riêng PayOSPayout__*; chọn PAYOS mà thiếu khóa thì từ chối, không tự về mô phỏng.
builder.Services.Configure<Retrack.API.Services.Payout.PayOsPayoutOptions>(builder.Configuration.GetSection("PayOSPayout"));
builder.Services.AddHttpClient<Retrack.API.Services.Payout.IPayOsPayoutClient, Retrack.API.Services.Payout.PayOsPayoutClient>((sp, c) =>
    c.Timeout = TimeSpan.FromSeconds(Math.Clamp(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Retrack.API.Services.Payout.PayOsPayoutOptions>>().Value.TimeoutSeconds, 1, 120)));
builder.Services.AddSingleton(new Retrack.API.Services.Payout.SimulatedPayoutOptions
{
    Delay = TimeSpan.FromSeconds(builder.Configuration.GetValue("Payout:SimulatedDelaySeconds", 5)),
    InitialBalance = builder.Configuration.GetValue("Payout:SimulatedBalance", 100_000_000m),
});
builder.Services.AddSingleton<Retrack.API.Services.Payout.SimulatedPayoutProvider>();
builder.Services.AddTransient<Retrack.API.Services.Payout.PayOsPayoutProvider>();
builder.Services.AddScoped<Retrack.API.Services.Payout.PayoutConfigReader>();
builder.Services.AddScoped<Retrack.API.Services.Payout.IPayoutProviderResolver, Retrack.API.Services.Payout.PayoutProviderResolver>();
builder.Services.AddScoped<Retrack.API.Services.Payout.PayoutAdminService>();
builder.Services.AddScoped<Retrack.API.Services.Payout.OwnerBankService>();
builder.Services.AddScoped<Retrack.API.Services.Depot.SubscriptionRefundPayoutService>();
builder.Services.Configure<Retrack.API.Services.Payout.PayoutWorkerOptions>(builder.Configuration.GetSection("Payout:Worker"));
builder.Services.AddHostedService<Retrack.API.Services.Depot.SubscriptionRefundPayoutWorker>();
// Ký điện tử hợp đồng bằng DocuSign sandbox (cấu hình qua DocuSign__* trong .env / biến môi trường; để trống thì tắt tính năng)
builder.Services.Configure<Retrack.API.Services.ESign.DocuSignOptions>(builder.Configuration.GetSection("DocuSign"));
builder.Services.AddHttpClient<Retrack.API.Services.ESign.IDocuSignClient, Retrack.API.Services.ESign.DocuSignClient>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<Retrack.API.Services.ESign.IContractEsignService, Retrack.API.Services.ESign.ContractEsignService>();
// Ký hợp đồng mua bán hạng mục thanh lý V2 (Seller – Chủ kho thắng); khi chưa cấu hình DocuSign thì luồng thanh lý không bị chặn.
builder.Services.AddScoped<Retrack.API.Services.ESign.ILiquidationEsignService, Retrack.API.Services.ESign.LiquidationEsignService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.INotificationRepository, Retrack.API.Repositories.NotificationRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.INotificationService, Retrack.API.Services.Shared.NotificationService>();


// Services - Factory
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryOrderReadRepository, Retrack.API.Repositories.FactoryOrderReadRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryReportRepository, Retrack.API.Repositories.FactoryReportRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryDemandRepository, Retrack.API.Repositories.FactoryDemandRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryMarketRepository, Retrack.API.Repositories.FactoryMarketRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryPartnershipReadRepository, Retrack.API.Repositories.FactoryPartnershipReadRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryProfileReadRepository, Retrack.API.Repositories.FactoryProfileReadRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryProfileRepository, Retrack.API.Repositories.FactoryProfileRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryAttachmentRepository, Retrack.API.Repositories.FactoryAttachmentRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryWorkflowRepository, Retrack.API.Repositories.FactoryWorkflowRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryOrderRepository, Retrack.API.Repositories.FactoryOrderRepository>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryUnitOfWork, Retrack.API.Repositories.FactoryUnitOfWork>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryPartnershipRepository, Retrack.API.Repositories.FactoryPartnershipRepository>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IFactoryDashboardService, Retrack.API.Services.Factory.FactoryDashboardService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IFactoryDemandService, Retrack.API.Services.Factory.FactoryDemandService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IFactoryMarketService, Retrack.API.Services.Factory.FactoryMarketService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IFactoryOrderService, Retrack.API.Services.Factory.FactoryOrderService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IFactoryPartnerService, Retrack.API.Services.Factory.FactoryPartnerService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IFactoryProfileService, Retrack.API.Services.Factory.FactoryProfileService>();
builder.Services.AddScoped<Retrack.API.Services.Interfaces.IQCService, Retrack.API.Services.Factory.FactoryQCService>();
builder.Services.AddScoped<Retrack.API.Services.Factory.FactoryAttachmentService>();
builder.Services.AddScoped<Retrack.API.Services.Factory.FactoryVerificationService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IFactoryNotificationRepository, Retrack.API.Repositories.FactoryNotificationRepository>();
builder.Services.AddScoped<Retrack.API.Services.Factory.FactoryNotificationService>();
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.ISellerNotificationRepository, Retrack.API.Repositories.SellerNotificationRepository>();
builder.Services.AddScoped<Retrack.API.Services.Seller.SellerNotificationService>();

// Vận chuyển ngoài chỉ Ahamove Staging hoặc Demo theo cấu hình; không tự chuyển chế độ.
builder.Services.AddOptions<Retrack.API.Services.Shipping.ShippingOptions>()
    .Bind(builder.Configuration.GetSection("Shipping"))
    .Validate(o => o.Mode is "Disabled" or "Demo" or "AhamoveSandbox", "Shipping:Mode không hợp lệ.")
    .Validate(o => o.InternalFactor is > 0 and <= 1 && o.MaxWeightKg is > 0 and <= 5000, "Hệ số/tải trọng vận chuyển không hợp lệ.")
    .ValidateOnStart();
builder.Services.AddSingleton<Retrack.API.Services.Shipping.AhamoveTokenCache>();
builder.Services.AddHttpClient<Retrack.API.Services.Shipping.AhamoveSandboxProvider>(c => c.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddScoped<Retrack.API.Services.Shipping.DemoShippingProvider>();
builder.Services.AddScoped<Retrack.API.Services.Shipping.IShippingProvider>(sp =>
    sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Retrack.API.Services.Shipping.ShippingOptions>>().Value.Mode == "AhamoveSandbox"
        ? sp.GetRequiredService<Retrack.API.Services.Shipping.AhamoveSandboxProvider>()
        : sp.GetRequiredService<Retrack.API.Services.Shipping.DemoShippingProvider>());
builder.Services.AddScoped<Retrack.API.Repositories.Interfaces.IShippingRepository, Retrack.API.Repositories.ShippingRepository>();
builder.Services.AddScoped<Retrack.API.Services.Shipping.ShippingWebhookService>();
builder.Services.AddScoped<Retrack.API.Services.Shipping.ShippingService>();
if (builder.Configuration["Shipping:Mode"] is "Demo" or "AhamoveSandbox")
    builder.Services.AddHostedService<Retrack.API.Services.Shipping.ShippingWorker>();

// ===== CONTROLLERS & SWAGGER =====
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ReTrack API",
        Version = "v1",
        Description = "ReTrack — Recycling Tracking Platform API"
    });

    // JWT Auth in Swagger
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Nhập JWT token: Bearer {token}"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
    // Resolve duplicate action conflicts (e.g. same route registered twice)
    c.ResolveConflictingActions(apiDescriptions => apiDescriptions.First());
    c.CustomOperationIds(e =>
    {
        // Minimal API (ví dụ /health/live) không có route value controller/action.
        e.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller);
        e.ActionDescriptor.RouteValues.TryGetValue("action", out var action);
        return $"{controller ?? "Minimal"}_{action ?? e.RelativePath?.Replace('/', '_')}_{e.HttpMethod}";
    });
});

// ===== BUILD =====
builder.Services.AddHostedService<Retrack.API.Services.Employee.EmployeeDispatchWorker>();
var app = builder.Build();

// ===== MIDDLEWARE PIPELINE =====
app.UseExceptionHandling(); // Global exception handler

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "ReTrack API v1");
        c.RoutePrefix = "swagger";
    });
}

if (!app.Environment.IsDevelopment()) app.UseHttpsRedirection();
app.UseCors("AllowFrontend");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
// Health check cho Docker/CD: ShortCircuit để bỏ qua HTTPS redirect, CORS, auth (cổng 8080 chỉ nghe HTTP).
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).ShortCircuit();
app.MapControllers();
app.MapRealtime();

// ===== DB-FIRST: app KHÔNG tự migrate; schema/seed nằm ở db/bootstrap/retrack-system.sql =====
// Tạo/cập nhật schema bằng script SQL đã review trước khi khởi động ứng dụng.
// Chỉ seed dữ liệu khi chủ động bật Database__Initialize trong Development.
if (app.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Database:Initialize"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DataSeeder.SeedAsync(db);
}

if (app.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Database:Initialize"))
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    try {
        var ownerId = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var additionalDepots = new[]
        {
            new Retrack.API.Models.Depot { Id = Guid.Parse("00000000-0000-0000-0000-000000000101"), OwnerId = ownerId, Name = "Vựa Phế Liệu FPT City", Address = "Khu vực quảng trường FPT City, phường Ngũ Hành Sơn, Đà Nẵng (địa điểm demo)", Latitude = 15.98144m, Longitude = 108.26106m, Rating = 4.8m },
            new Retrack.API.Models.Depot { Id = Guid.Parse("00000000-0000-0000-0000-000000000102"), OwnerId = ownerId, Name = "Kho Thu Mua Hòa Hải", Address = "Khu đô thị FPT, phường Ngũ Hành Sơn, Đà Nẵng (địa điểm demo)", Latitude = 15.9832468m, Longitude = 108.2520905m, Rating = 4.2m },
            new Retrack.API.Models.Depot { Id = Guid.Parse("00000000-0000-0000-0000-000000000103"), OwnerId = ownerId, Name = "Điểm Thu Gom Ngũ Hành Sơn", Address = "Khu vực đường Huyền Trân Công Chúa, phường Ngũ Hành Sơn, Đà Nẵng (địa điểm demo)", Latitude = 16.0043044m, Longitude = 108.2635270m, Rating = 4.5m },
            new Retrack.API.Models.Depot { Id = Guid.Parse("00000000-0000-0000-0000-000000000104"), OwnerId = ownerId, Name = "Kho Phế Liệu Mỹ An", Address = "Khu vực Mỹ An, phường Ngũ Hành Sơn, Đà Nẵng (địa điểm demo)", Latitude = 16.0250950m, Longitude = 108.2595335m, Rating = 4.9m }
        };
        var demoIds = additionalDepots.Select(d => d.Id).ToArray();
        var existingIds = await db.Depots.Where(d => demoIds.Contains(d.Id)).Select(d => d.Id).ToListAsync();
        var missingDepots = additionalDepots.Where(d => !existingIds.Contains(d.Id)).ToArray();
        if (missingDepots.Length > 0)
        {
            db.Depots.AddRange(missingDepots);
            await db.SaveChangesAsync();
            app.Logger.LogInformation("Đã thêm {Count} kho demo tại Đà Nẵng", missingDepots.Length);
        }
    }
    catch (Exception ex) {
        app.Logger.LogError(ex, "SEED MORE DEPOTS FAILED");
    }
}

app.Run();
