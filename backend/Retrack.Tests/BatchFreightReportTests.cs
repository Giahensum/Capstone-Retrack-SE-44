using Microsoft.EntityFrameworkCore;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Services.Depot;
using Xunit;

namespace Retrack.Tests;

public sealed partial class StockReceiptTests
{
    [Fact]
    public async Task External_freight_flows_once_into_batch_and_reports_and_ignores_cancelled_quote()
    {
        await using var db = Open(); await Posted(db, Input(100, 3000));
        var batch = await Batches(db).CreateAsync(owner, depot, new() { OperationId = Guid.NewGuid(), MaterialType = "IRON", WeightKg = 20 });
        var entity = await db.InventoryBatches.SingleAsync(x => x.Id == batch.Id);
        entity.ShippingMethod = "EXTERNAL"; entity.Status = "PAID"; entity.SettledAt = DateTime.UtcNow; entity.GrossAmount = 260000; entity.NetAmount = 260000;
        var factoryId = Guid.NewGuid();
        (await db.Users.SingleAsync(x => x.Id == bulkSeller)).Role = "FACTORY";
        db.Factories.Add(new Factory { Id = factoryId, OwnerId = bulkSeller, Name = "Factory cước test", Address = "Đà Nẵng" });
        var quote = new ShippingQuote { OwnerId = owner, DepotId = depot, FactoryId = factoryId, MaterialType = "IRON", WeightKg = 20, Method = "EXTERNAL", Amount = 50000, EstimatedCost = 50000, Factor = 1, ExpiresAt = DateTime.UtcNow.AddHours(1) };
        db.ShippingQuotes.Add(quote); entity.ShippingQuoteId = quote.Id;
        var shipment = new ExternalShipment { BatchId = batch.Id, QuoteId = quote.Id, OperationId = Guid.NewGuid(), Amount = 45000, Status = "ASSIGNING_DRIVER" };
        db.ExternalShipments.Add(shipment); await db.SaveChangesAsync();
        var pending = await Stock(db).BatchCostsAsync(owner, depot, batch.Id);
        Assert.Equal(0, pending.SellingCosts); Assert.Null(pending.PretaxDifference); Assert.True(pending.Freight!.IsPending);
        Assert.Null((await Reports(db).CostReportAsync(owner, depot, new())).PretaxDifference);
        Assert.Null((await Reports(db).CostReportAsync(owner, depot, new())).DeterminedDifference);
        shipment.Status = "COMPLETED"; await db.SaveChangesAsync();
        for (var retry = 0; retry < 2; retry++)
        {
            var costs = await Stock(db).BatchCostsAsync(owner, depot, batch.Id, 1, 1);
            Assert.Equal(45000, costs.SellingCosts); Assert.Equal(155000, costs.PretaxDifference);
            Assert.Single(costs.Expenses); Assert.Equal(45000, costs.Freight!.RecordedCost);
            Assert.Equal(45000, (await Reports(db).CostReportAsync(owner, depot, new())).SellingCosts);
            Assert.Equal(155000, (await Reports(db).CostReportAsync(owner, depot, new())).DeterminedDifference);
            Assert.Equal(155000, (await Reports(db).CostTransactionsAsync(owner, depot, new(), new())).Items.Single().PretaxDifference);
        }
        var cancelled = new ExternalShipment { BatchId = batch.Id, QuoteId = quote.Id, OperationId = Guid.NewGuid(), Amount = 99999, Status = "CANCELED" };
        // Chuyến hủy dùng quote riêng vì một báo giá không được đặt hai lần.
        var quote2 = new ShippingQuote { OwnerId = owner, DepotId = depot, FactoryId = quote.FactoryId, MaterialType = "IRON", WeightKg = 20, Factor = 1 };
        db.ShippingQuotes.Add(quote2); cancelled.QuoteId = quote2.Id; db.ExternalShipments.Add(cancelled); await db.SaveChangesAsync();
        Assert.Equal(45000, (await Stock(db).BatchCostsAsync(owner, depot, batch.Id)).SellingCosts);
        await Assert.ThrowsAsync<DepotConflictException>(() => Stock(db).AddBatchExpenseAsync(owner, depot, batch.Id, new(Guid.NewGuid(), "Xe kho", 50000, "INTERNAL_SHIPPING")));
        await db.ExternalShipments.Where(x => x.BatchId == batch.Id).ExecuteDeleteAsync(); entity.ShippingQuoteId = null; await db.SaveChangesAsync();
        await db.ShippingQuotes.Where(x => x.Id == quote.Id || x.Id == quote2.Id).ExecuteDeleteAsync();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40000)]
    public async Task Internal_freight_requires_confirmation_and_retry_or_concurrent_calls_do_not_duplicate(decimal actual)
    {
        await using var db = Open(); await Posted(db, Input(100, 3000));
        var batch = await Batches(db).CreateAsync(owner, depot, new() { OperationId = Guid.NewGuid(), MaterialType = "IRON", WeightKg = 20 });
        var entity = await db.InventoryBatches.SingleAsync(x => x.Id == batch.Id);
        var factoryId = Guid.NewGuid();
        (await db.Users.SingleAsync(x => x.Id == bulkSeller)).Role = "FACTORY";
        db.Factories.Add(new Factory { Id = factoryId, OwnerId = bulkSeller, Name = "Factory cước test", Address = "Đà Nẵng" });
        var quote = new ShippingQuote { OwnerId = owner, DepotId = depot, FactoryId = factoryId, MaterialType = "IRON", WeightKg = 20, Method = "INTERNAL", Amount = 50000, Factor = .9m, EstimatedCost = 45000 };
        db.ShippingQuotes.Add(quote); entity.ShippingQuoteId = quote.Id; entity.Status = "PAID"; entity.SettledAt = DateTime.UtcNow; entity.GrossAmount = 260000; entity.NetAmount = 260000; await db.SaveChangesAsync();
        Assert.Null((await Stock(db).BatchCostsAsync(owner, depot, batch.Id)).PretaxDifference);
        Assert.Null((await Reports(db).CostReportAsync(owner, depot, new())).PretaxDifference);
        var input = new CreateBatchExpenseDto(Guid.NewGuid(), "Xe kho", actual, "INTERNAL_SHIPPING");
        async Task Save() { await using var concurrent = Open(); await Stock(concurrent).AddBatchExpenseAsync(owner, depot, batch.Id, input with { OperationId = Guid.NewGuid() }); }
        await Task.WhenAll(Save(), Save());
        db.ChangeTracker.Clear();
        var costs = await Stock(db).BatchCostsAsync(owner, depot, batch.Id);
        Assert.Equal(actual, costs.SellingCosts); Assert.Equal(200000-actual, costs.PretaxDifference); Assert.True(costs.Freight!.InternalConfirmed);
        Assert.Single(costs.Expenses); Assert.Equal(actual, (await Reports(db).CostReportAsync(owner, depot, new())).SellingCosts);
        Assert.Equal(200000-actual, (await Reports(db).CostReportAsync(owner, depot, new())).PretaxDifference);
        await Assert.ThrowsAsync<DepotConflictException>(() => Stock(db).AddBatchExpenseAsync(owner, depot, batch.Id, input with { Amount = 50000 }));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Stock(db).AddBatchExpenseAsync(employee, depot, batch.Id, input));
        await db.InventoryBatches.Where(x => x.Id == batch.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.ShippingQuoteId, (Guid?)null));
        await db.ShippingQuotes.Where(x => x.Id == quote.Id).ExecuteDeleteAsync();
    }
}
