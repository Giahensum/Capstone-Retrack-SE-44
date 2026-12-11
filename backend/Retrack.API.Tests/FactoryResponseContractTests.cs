using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Controllers.Shared;
using Retrack.API.Data;
using Retrack.API.DTOs.Factory;
using Retrack.API.Models;
using Retrack.API.Services.Factory;
using Retrack.API.Services.Shared;
using Xunit;

namespace Retrack.API.Tests;

public class FactoryResponseContractTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("READY_FOR_PICKUP", "IN_PROGRESS", "IN_TRANSIT")]
    [InlineData("TRANSPORT_READY", "DELIVERED", "DELIVERED")]
    [InlineData("PENDING_FACTORY", null, "PENDING_APPROVAL")]
    [InlineData("PENDING_APPROVAL", null, "PENDING_APPROVAL")]
    [InlineData("COMPLETED", null, "SETTLEMENT_RECORDED")]
    [InlineData("CANCELLED", null, "REJECTED")]
    [InlineData("WEIGHED", null, "WEIGHED")]
    public void OrderMappingPreservesPublicStatuses(string batchStatus, string? transportStatus, string expected)
    {
        var batch = new InventoryBatch
        {
            Status = batchStatus,
            Depot = new Depot(),
            TransportJob = transportStatus is null ? null : new TransportJob { Status = transportStatus }
        };

        Assert.Equal(expected, FactoryOrderMapper.Map(batch).Status);
    }

    [Fact]
    public void OrderResponsePreservesJsonFieldsAndOptionalSections()
    {
        var batch = new InventoryBatch
        {
            Status = "WEIGHED", Code = "LO-2610-007", MaterialType = "PET", DeclaredWeightKg = 100,
            Depot = new Depot { Name = "Depot", Address = "Address", Owner = new User { Phone = "123" } },
            QualityCheck = new BatchQualityCheck
            {
                Grade = "PENDING", ActualWeightKg = 95, GrossWeightKg = 105, TareWeightKg = 10,
                DifferencePercentage = -5, QualityNote = "Checked", TicketNumber = "T-001"
            }
        };
        var response = FactoryOrderMapper.Map(batch);
        Assert.Equal("LO-2610-007", response.BatchCode);
        var json = JsonSerializer.SerializeToElement(response, JsonOptions);
        AssertFields(json, "id", "batchId", "batchCode", "materialType", "estimatedWeightKg", "actualWeightKg",
            "depotId", "depotName", "depotAddress", "depotPhone", "depotBank", "paymentAccountRevision", "paymentAccountNote", "agreedPrice", "totalAmount", "status",
            "vatTreatment", "vatPercentage", "vatAmount", "invoiceTotalAmount",
            "priceIncludesVat", "invoiceDate", "sellerTaxCode", "vatLegalBasis",
            "receivedAt", "decidedAt", "rejectionReason", "settledAt", "netPayableAmount",
            "paymentReference", "paymentProofUrl", "paymentMethod", "depotPaymentConfirmedAt", "settlementWorkflowVersion", "settlementRevision",
            "settlementProposedAt", "settlementApprovedAt", "settlementDecisionReason", "return", "createdAt", "transport", "weightVerification", "weightTicket", "invoice");
        Assert.Equal(0, json.GetProperty("settlementWorkflowVersion").GetInt32());
        Assert.Equal(0, json.GetProperty("settlementRevision").GetInt32());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("settlementProposedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("settlementApprovedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("settlementDecisionReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("transport").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("invoice").ValueKind);
        var verification = json.GetProperty("weightVerification");
        AssertFields(verification, "depotWeightKg", "factoryWeightKg", "differencePercentage", "isVerified",
            "purityPercent", "moisturePercent", "contaminationPercent", "grade", "qualityNote", "note", "resolution");
        Assert.Equal(JsonValueKind.Null, verification.GetProperty("grade").ValueKind);
        Assert.Equal("Checked", verification.GetProperty("note").GetString());
        Assert.Equal(95m, verification.GetProperty("factoryWeightKg").GetDecimal());
        AssertFields(json.GetProperty("weightTicket"), "ticketNumber", "grossWeightKg", "tareWeightKg", "netWeightKg", "ticketImageUrl");

        batch.QualityCheck.InvoiceNumber = "INV-001";
        batch.QualityCheck.InvoiceFileUrl = "invoice.pdf";
        batch.QualityCheck.InvoiceStatus = "UPLOADED";
        json = JsonSerializer.SerializeToElement(FactoryOrderMapper.Map(batch), JsonOptions);
        AssertFields(json.GetProperty("invoice"), "invoiceNumber", "invoiceFileUrl", "status");
        Assert.Equal("invoice.pdf", json.GetProperty("invoice").GetProperty("invoiceFileUrl").GetString());

        batch.QualityCheck = null;
        json = JsonSerializer.SerializeToElement(FactoryOrderMapper.Map(batch), JsonOptions);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("weightVerification").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("weightTicket").ValueKind);
    }

    [Theory]
    [InlineData("VERIFIED", "VERIFIED", true, false)]
    [InlineData("SETTLEMENT_ACCEPTED", "PENDING_VERIFICATION", true, false)]
    [InlineData("SETTLEMENT_ACCEPTED", "VERIFIED", false, false)]
    [InlineData("SETTLEMENT_ACCEPTED", "VERIFIED", true, true)]
    public void OrderRevealsVerifiedDepotBankOnlyAfterPriceAcceptance(string batchStatus, string bankStatus, bool ownerActive, bool visible)
    {
        var batch = new InventoryBatch
        {
            Status = batchStatus,
            Depot = new Depot { Owner = new User
            {
                IsActive = ownerActive, BankStatus = bankStatus, BankName = "Ngân hàng A",
                BankAccountNumber = "123456789", BankAccountName = "CHU KHO"
            } }
        };

        var account = FactoryOrderMapper.Map(batch).DepotBank;
        Assert.Equal(visible, account is not null);
        if (visible) Assert.Equal("123456789", account!.AccountNumber);
    }

    [Fact]
    public async Task SharedOrderQueryScopesFactoryAndLoadsDetailsForListAndDashboard()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var factory = new Factory { Owner = new User { Role = "FACTORY" } };
        var otherFactory = new Factory { Owner = new User { Role = "FACTORY" } };
        var depot = new Depot { Name = "Depot", Owner = new User { Phone = "123" } };
        var included = new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "ACCEPTED" };
        included.TransportJob = new TransportJob { Batch = included, Status = "IN_TRANSIT" };
        db.InventoryBatches.AddRange(included,
            new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "DRAFT" },
            new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "MARKETPLACE" },
            new InventoryBatch { TargetFactory = otherFactory, Depot = depot, Status = "ACCEPTED" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var orders = await new FactoryOrderService(db).ListAsync(factory.OwnerId, new OrderQuery(), default);
        Assert.NotNull(orders.Data);
        var order = Assert.Single(orders.Data.Items);
        Assert.Equal(included.Id, order.Id);
        Assert.Equal("IN_TRANSIT", order.Status);
        Assert.Equal("123", order.DepotPhone);
        Assert.NotNull(order.Transport);
        Assert.Equal(1, orders.Data.TotalCount);
        var page = JsonSerializer.SerializeToElement(orders.Data, JsonOptions);
        AssertFields(page, "items", "totalCount", "page", "pageSize", "totalPages");

        var dashboard = await new FactoryDashboardService(db).GetAsync(factory.OwnerId, default);
        Assert.NotNull(dashboard.Data);
        Assert.Equal(1, dashboard.Data.OrderCount);
        Assert.Equal(order, Assert.Single(dashboard.Data.RecentOrders));
    }

    [Fact]
    public async Task OrderReadRepositoryKeepsFilteredPagingAndFactoryOwnership()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var factory = new Factory { Owner = new User { Role = "FACTORY", IsActive = true } };
        var otherFactory = new Factory { Owner = new User { Role = "FACTORY", IsActive = true } };
        var depot = new Depot { Name = "Kho A", Owner = new User { Role = "DEPOT_OWNER" } };
        var created = DateTime.UtcNow;
        var newest = new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "VERIFIED", Code = "PET-A", CreatedAt = created };
        var older = new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "VERIFIED", Code = "PET-B", CreatedAt = created.AddMinutes(-1) };
        db.InventoryBatches.AddRange(newest, older,
            new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "RECEIVED", Code = "PET-C" },
            new InventoryBatch { TargetFactory = otherFactory, Depot = depot, Status = "VERIFIED", Code = "PET-D" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new FactoryOrderService(db);
        var first = (await service.ListAsync(factory.OwnerId,
            new OrderQuery { Stage = "settlements", DisplayStatus = "VERIFIED", Search = "PET", PageSize = 1 }, default)).Data!;
        var second = (await service.ListAsync(factory.OwnerId,
            new OrderQuery { Stage = "settlements", DisplayStatus = "VERIFIED", Search = "PET", Page = 2, PageSize = 1 }, default)).Data!;
        Assert.Equal(2, first.TotalCount);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(newest.Id, Assert.Single(first.Items).Id);
        Assert.Equal(older.Id, Assert.Single(second.Items).Id);
        Assert.Equal(ServiceOutcome.NotFound, (await service.GetAsync(factory.OwnerId, db.InventoryBatches.Single(x => x.Code == "PET-D").Id, default)).Outcome);
    }

    [Fact]
    public async Task QcHistoryFilterFindsRejectedChecksAfterStatusChanges()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var factory = new Factory { Owner = new User { Role = "FACTORY", IsActive = true } };
        var otherFactory = new Factory { Owner = new User { Role = "FACTORY", IsActive = true } };
        var depot = new Depot { Name = "Kho A", Owner = new User { Role = "DEPOT_OWNER" } };
        InventoryBatch Batch(Factory owner, string status, bool accepted, string code) => new()
        {
            TargetFactory = owner, Depot = depot, Status = status, Code = code,
            QualityCheck = new BatchQualityCheck { FactoryId = owner.Id, Grade = "B", IsAccepted = accepted }
        };
        var negotiating = Batch(factory, "NEGOTIATING", false, "QC-1");
        var paid = Batch(factory, "PAID", false, "QC-2");
        db.InventoryBatches.AddRange(negotiating, paid,
            Batch(factory, "PAID", true, "QC-3"), Batch(otherFactory, "PAID", false, "QC-4"));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = (await new FactoryOrderService(db).ListAsync(factory.OwnerId,
            new OrderQuery { Stage = "qc", DisplayStatus = "QC_REJECTED_HISTORY" }, default)).Data!;

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(new[] { negotiating.Id, paid.Id }.Order(), result.Items.Select(x => x.Id).Order());

        var all = (await new FactoryOrderService(db).ListAsync(factory.OwnerId,
            new OrderQuery { Stage = "qc" }, default)).Data!;
        Assert.Contains(all.Items, x => x.Id == paid.Id);
    }

    [Fact]
    public async Task DashboardAggregatesFactoryMetricsAndKeepsTheExistingScope()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var owner = new User { Role = "FACTORY", FullName = "Factory owner" };
        var factory = new Factory { Owner = owner };
        var depot = new Depot { Name = "Depot", Owner = new User { Role = "DEPOT_OWNER" } };
        // Giao dịch thuộc tháng hiện tại kể cả khi test chạy vào ngày đầu tháng.
        var settledAt = DateTime.UtcNow;
        var settled = new InventoryBatch
        {
            TargetFactory = factory,
            Depot = depot,
            Status = "COMPLETED",
            MaterialType = "PET",
            DeclaredWeightKg = 100,
            ActualWeightKg = 80,
            GrossAmount = 1_000,
            PlatformFeeAmount = 50,
            NetAmount = 950,
            SettledAt = settledAt
        };
        var awaitingSettlement = new InventoryBatch
        {
            TargetFactory = factory, Depot = depot, Status = "VERIFIED", MaterialType = "PET", DeclaredWeightKg = 25
        };
        var deliveredForQc = new InventoryBatch
        {
            TargetFactory = factory, Depot = depot, Status = "ACCEPTED", MaterialType = "PET", DeclaredWeightKg = 50
        };
        deliveredForQc.TransportJob = new TransportJob { Batch = deliveredForQc, Status = "DELIVERED" };
        db.InventoryBatches.AddRange(settled, awaitingSettlement, deliveredForQc,
            new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "DRAFT", MaterialType = "PET", DeclaredWeightKg = 10 });
        db.FactoryDemands.Add(new FactoryDemand
        {
            Factory = factory, MaterialType = "PET", RequiredWeightKg = 100, Deadline = DateTime.UtcNow.AddDays(7), IsActive = true
        });
        db.FactoryDepotPartnerships.Add(new FactoryDepotPartnership { Factory = factory, Depot = depot, Status = "PENDING" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await new FactoryDashboardService(db).GetAsync(owner.Id, default);

        Assert.NotNull(result.Data);
        Assert.Equal(3, result.Data.OrderCount);
        Assert.Equal(1, result.Data.ActiveDemandCount);
        Assert.Equal(1, result.Data.PartnerCount);
        Assert.Equal(1, result.Data.PendingQcCount);
        Assert.Equal(1, result.Data.PendingSettlementCount);
        Assert.Equal(80m, result.Data.MonthlyPurchasedKg);
        Assert.Equal(950m, result.Data.MonthlyNetPayment);
        Assert.Equal(80m, result.Data.PeriodPurchasedKg);
        Assert.Equal(1_000m, result.Data.PeriodGrossAmount);
        Assert.Equal(950m, result.Data.PeriodNetPayment);
        Assert.Equal(new MaterialVolumeResponse("PET", 80m), Assert.Single(result.Data.MaterialVolumes));
        Assert.Equal(new MonthlyPaymentResponse(settledAt.Year, settledAt.Month, 950m), Assert.Single(result.Data.SixMonthPayments));
        Assert.Equal(2, result.Data.PriorityOrders.Count);
        Assert.Equal(3, result.Data.RecentOrders.Count);
    }

    [Fact]
    public async Task PartnerListReturnsAggregatesWithoutChangingCountsOrLatestReview()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var owner = new User { Role = "FACTORY", FullName = "Factory owner" };
        var factory = new Factory { Owner = owner };
        var depot = new Depot { Name = "Depot", Address = "Address", Owner = new User { Phone = "0900000000" } };
        var partner = new FactoryDepotPartnership { Factory = factory, Depot = depot, Status = "APPROVED" };
        db.FactoryDepotPartnerships.Add(partner);
        db.FactoryDepotReviews.AddRange(
            new FactoryDepotReview
            {
                Factory = factory, Depot = depot, Batch = new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "COMPLETED" },
                Rating = 5, Comment = "Đánh giá cũ", CreatedAt = DateTime.UtcNow.AddDays(-1)
            },
            new FactoryDepotReview
            {
                Factory = factory, Depot = depot, Batch = new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "COMPLETED" },
                Rating = 3, Comment = "Đánh giá mới", CreatedAt = DateTime.UtcNow
            });
        db.InventoryBatches.AddRange(
            new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "COMPLETED", MaterialType = "PET", DeclaredWeightKg = 10 },
            new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "ACCEPTED", MaterialType = "PET", DeclaredWeightKg = 20 },
            new InventoryBatch { TargetFactory = factory, Depot = depot, Status = "MARKETPLACE", MaterialType = "PET", DeclaredWeightKg = 30 });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await new FactoryPartnerService(db).ListAsync(owner.Id, new PageQuery(), default);

        Assert.NotNull(result.Data);
        var item = Assert.Single(result.Data.Items);
        Assert.Equal(2, item.ReviewCount);
        Assert.Equal(3, item.LatestRating);
        Assert.Equal("Đánh giá mới", item.LatestComment);
        Assert.Equal(4, item.OrderCount);
        Assert.Equal(3, item.CompletedOrderCount);
    }

    [Fact]
    public void TypedFailurePreservesErrorEnvelopeWithoutDataOrCreatedLocation()
    {
        var controller = new TestController();
        var result = controller.ToActionResult(ServiceResult<OrderResponse>.NotFound("Missing"), id => $"/orders/{id}");
        var response = Assert.IsType<NotFoundObjectResult>(result);
        var json = JsonSerializer.SerializeToElement(response.Value, JsonOptions);
        AssertFields(json, "success", "message");
        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("Missing", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task AttachmentUploadChecksFileSignatureAndKeepsOnlyAUrlInTheContract()
    {
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"retrack-factory-attachment-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);
        try
        {
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var service = new FactoryAttachmentService(db, new TestEnvironment(temporaryRoot));
            var ownerId = Guid.NewGuid();
            var pngBytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3 };
            var upload = new FormFile(new MemoryStream(pngBytes), 0, pngBytes.Length, "file", "evidence.png");

            var url = await service.UploadAsync(ownerId, upload, default);

            Assert.StartsWith($"/api/factory/attachments/{ownerId:N}/", url);
            Assert.True(service.IsOwnedUrl(url, ownerId));
            var id = Guid.ParseExact(url.Split('/').Last(), "N");
            var opened = await service.OpenAsync(ownerId, "FACTORY", ownerId, id, default);
            Assert.Equal("image/png", opened.ContentType);
            Assert.True(File.Exists(opened.Path));

            var fake = new FormFile(new MemoryStream("not an image"u8.ToArray()), 0, 12, "file", "fake.png");
            await Assert.ThrowsAsync<ArgumentException>(() => service.UploadAsync(ownerId, fake, default));
        }
        finally
        {
            if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, true);
        }
    }

    private static void AssertFields(JsonElement json, params string[] names)
        => Assert.Equal(names.OrderBy(x => x), json.EnumerateObject().Select(x => x.Name).OrderBy(x => x));

    private sealed class TestController : ControllerBase;

    private sealed class TestEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Retrack.API.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new PhysicalFileProvider(contentRootPath);
    }
}
