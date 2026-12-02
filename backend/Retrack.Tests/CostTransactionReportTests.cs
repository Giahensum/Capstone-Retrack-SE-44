using Microsoft.EntityFrameworkCore;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Depot;
using Xunit;

namespace Retrack.Tests;

public sealed partial class StockReceiptTests
{
    [Fact]
    public async Task Cost_transactions_match_totals_and_preserve_missing_cost_and_paging()
    {
        await using var db = Open();
        var receipt = await Posted(db, Input(5, 40000, true));
        await Stock(db).SellAsync(owner, depot, receipt.Lines.Single().Id,
            new(Guid.NewGuid(), 2, 60000, 10000, "Bán ngoài kiểm thử báo cáo"));
        var incompleteInput = Input(3, 10000, true); incompleteInput.CostsConfirmed = false;
        var incomplete = await Posted(db, incompleteInput);
        await Stock(db).SellAsync(owner, depot, incomplete.Lines.Single().Id,
            new(Guid.NewGuid(), 1, 15000, 0, "Thiếu vốn"));
        var service = Reports(db);
        var totals = await service.CostReportAsync(owner, depot, new());
        Assert.Null(totals.PretaxDifference);
        Assert.Equal(30000m, totals.DeterminedDifference);
        Assert.Equal(30000m, totals.Channels.Single(x => x.Channel == "REUSABLE").DeterminedDifference);
        var rows = await service.CostTransactionsAsync(owner, depot, new(), new());
        Assert.Equal(2, rows.TotalCount);
        Assert.Equal(totals.NetRevenue, rows.Items.Sum(x => x.NetRevenue));
        Assert.Equal(totals.KnownCostOfGoods, rows.Items.Sum(x => x.CostOfGoods ?? 0));
        Assert.Equal(totals.SellingCosts, rows.Items.Sum(x => x.SellingCosts));
        Assert.Equal(30000, rows.Items.Single(x => x.ReceiptId == receipt.Id).PretaxDifference);
        Assert.Null(rows.Items.Single(x => x.ReceiptId == incomplete.Id).PretaxDifference);
        var missing = await service.CostTransactionsAsync(owner, depot, new(), new() { Status = "INCOMPLETE" });
        Assert.Single(missing.Items);
        var one = await service.CostTransactionsAsync(owner, depot, new(), new() { PageSize = 1 });
        var two = await service.CostTransactionsAsync(owner, depot, new(), new() { PageSize = 1, Page = 2 });
        Assert.Equal(2, one.TotalCount); Assert.NotEqual(one.Items.Single().Id, two.Items.Single().Id);
        Assert.Empty((await service.CostTransactionsAsync(owner, depot, new(), new() { Search = "' OR 1=1 --" })).Items);
        Assert.Empty((await service.CostTransactionsAsync(owner, depot, new() { From = new(2020, 1, 1), To = new(2020, 1, 2) }, new())).Items);
        await Assert.ThrowsAsync<DepotForbiddenException>(() => service.CostTransactionsAsync(employee, depot, new(), new()));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => service.CostTransactionsAsync(Guid.NewGuid(), depot, new(), new()));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CostTransactionsAsync(owner, depot, new(), new() { PageSize = 101 }));
    }

    [Fact]
    public async Task Determined_difference_distinguishes_empty_unknown_and_negative_results()
    {
        await using var db = Open();
        var report = Reports(db);
        Assert.Equal(0m, (await report.CostReportAsync(owner, depot, new())).DeterminedDifference);
        var input = Input(3, 10000, true); input.CostsConfirmed = false;
        var unknown = await Posted(db, input);
        await Stock(db).SellAsync(owner, depot, unknown.Lines.Single().Id,
            new(Guid.NewGuid(), 1, 15000, 0, "Chưa đủ vốn"));
        var incomplete = await report.CostReportAsync(owner, depot, new());
        Assert.Null(incomplete.DeterminedDifference);
        Assert.Null(incomplete.PretaxDifference);
        var known = await Posted(db, Input(2, 40000, true));
        await Stock(db).SellAsync(owner, depot, known.Lines.Single().Id,
            new(Guid.NewGuid(), 1, 30000, 5000, "Bán lỗ"));
        var mixed = await report.CostReportAsync(owner, depot, new());
        Assert.Equal(-15000m, mixed.DeterminedDifference);
        Assert.Null(mixed.PretaxDifference);
        Assert.Equal(1, mixed.IncompleteCount);
    }

    [Fact]
    public async Task Cost_transactions_factory_uses_exported_fifo_cost_and_excludes_unconfirmed_and_returned()
    {
        await using var db = Open();
        await Posted(db, Input(100, 3000));
        var batch = await Batches(db).CreateAsync(owner, depot, new CreateDepotBatchDto { OperationId = Guid.NewGuid(), MaterialType = "IRON", WeightKg = 90 });
        var entity = await db.InventoryBatches.SingleAsync(x => x.Id == batch.Id);
        entity.Status = "PAID"; entity.SettledAt = DateTime.UtcNow;
        entity.GrossAmount = 450000; entity.NetAmount = 495000; entity.VatAmount = 45000;
        db.DepotBatchExpenses.Add(new DepotBatchExpense { Id = Guid.NewGuid(), BatchId = batch.Id, Amount = 20000, Description = "Giao hàng", CreatedBy = owner });
        await db.SaveChangesAsync();
        var row = Assert.Single((await Reports(db).CostTransactionsAsync(owner, depot, new(), new())).Items);
        Assert.Equal(270000, row.CostOfGoods); Assert.Equal(450000, row.NetRevenue); Assert.Equal(160000, row.PretaxDifference);
        Assert.Equal(batch.Id, row.BatchId); Assert.Equal(90, row.Quantity);
        Assert.Equal(160000m, (await Reports(db).CostReportAsync(owner, depot, new())).DeterminedDifference);
        entity.Status = "COMPLETED"; entity.SettlementWorkflowVersion = 1; await db.SaveChangesAsync();
        Assert.Empty((await Reports(db).CostTransactionsAsync(owner, depot, new(), new())).Items);
        Assert.Equal(0m, (await Reports(db).CostReportAsync(owner, depot, new())).DeterminedDifference);
        entity.Status = "RETURNED"; await db.SaveChangesAsync();
        Assert.Empty((await Reports(db).CostTransactionsAsync(owner, depot, new(), new())).Items);
    }
}
