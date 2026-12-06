using Microsoft.EntityFrameworkCore;
using Retrack.API.DTOs.Depot;
using Retrack.API.Services.Depot;
using Xunit;

namespace Retrack.Tests;

public sealed partial class StockReceiptTests
{
    private static CreateStockReceiptDto FractionalInput(bool reusable=false)
    {
        var input=Input(reusable ? 3 : 3.333m,1,reusable);
        input.PurchaseCost=100000;
        return input;
    }

    [Fact]
    public async Task Fractional_fifo_preserves_every_dong_across_preview_save_reload_and_report()
    {
        await using var db=Open(); await Posted(db,FractionalInput());
        var expected=new decimal[]{33333,33334,33333};
        foreach(var cost in expected)
        {
            var preview=await Stock(db).PreviewSaleAsync(owner,depot,new("IRON",1.111m,50000));
            var input=new CreateDepotBatchDto {OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=1.111m};
            var batch=await Batches(db).CreateAsync(owner,depot,input);
            await Batches(db).CreateAsync(owner,depot,input);
            Assert.Equal(cost,preview.CostOfGoods);
            var source=await db.DepotBatchCostSources.SingleAsync(x=>x.BatchId==batch.Id);
            Assert.Equal(cost,source.CostAmount);
            await using var reload=Open(); Assert.Equal(cost,(await Stock(reload).BatchCostsAsync(owner,depot,batch.Id)).CostOfGoods);
            var entity=await db.InventoryBatches.SingleAsync(x=>x.Id==batch.Id);
            entity.Status="PAID";entity.SettledAt=DateTime.UtcNow;entity.GrossAmount=55550;entity.NetAmount=55550;
            await db.SaveChangesAsync();
        }
        var report=await Reports(db).CostReportAsync(owner,depot,new());
        Assert.Equal(100000,report.KnownCostOfGoods);
        Assert.Equal("100000",report.Amounts["knownCostOfGoods"]);
        Assert.Equal(3,await db.DepotBatchCostSources.CountAsync(x=>x.Batch.DepotId==depot));
    }

    [Fact]
    public async Task Cancelled_fractional_reservation_releases_budget_without_changing_other_snapshots()
    {
        await using var db=Open();await Posted(db,FractionalInput());
        var first=await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=1.111m});
        var second=await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=1.111m});
        await Batches(db).CancelAsync(owner,depot,first.Id);
        var third=await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=0.001m});
        var last=await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=2.221m});
        Assert.Equal(33334,(await Stock(db).BatchCostsAsync(owner,depot,second.Id)).CostOfGoods);
        Assert.Equal(100000,await db.DepotBatchCostSources.Where(x=>x.Batch.DepotId==depot&&x.Batch.Status!="CANCELLED").SumAsync(x=>x.CostAmount));
        Assert.NotEqual(first.Id,third.Id);Assert.NotEqual(first.Id,last.Id);
    }

    [Fact]
    public async Task Cost_adjustments_preserve_original_snapshots_and_reconcile_the_exact_total()
    {
        await using var db=Open();var receipt=await Posted(db,FractionalInput());
        var first=await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=1.111m});
        var adjustment=new CreateStockAdjustmentDto(Guid.NewGuid(),receipt.Lines[0].Id,"ADDITIONAL_COST",50001,"Bổ sung phí đưa hàng về");
        await Stock(db).AddAdjustmentAsync(owner,depot,receipt.Id,adjustment);
        await Stock(db).AddAdjustmentAsync(owner,depot,receipt.Id,adjustment);
        var second=await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=1.111m});
        var third=await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=1.111m});
        var costs=await Stock(db).BatchCostsAsync(owner,depot,first.Id);
        Assert.Equal(33333,costs.CostOfGoods);Assert.Equal(50000,costs.AdjustedCostOfGoods);
        Assert.Equal(150001,costs.AdjustedCostOfGoods+(await Stock(db).BatchCostsAsync(owner,depot,second.Id)).CostOfGoods+(await Stock(db).BatchCostsAsync(owner,depot,third.Id)).CostOfGoods);
        Assert.Single(await db.DepotStockCostAdjustments.Where(x=>x.LineId==receipt.Lines[0].Id).ToListAsync());
    }

    [Fact]
    public async Task Reuse_sales_use_the_same_budget_and_backend_preview()
    {
        await using var db=Open();var receipt=await Posted(db,FractionalInput(true));var line=receipt.Lines[0].Id;
        foreach(var expected in new decimal[]{33333,33334,33333})
        {
            var preview=await Stock(db).PreviewReuseSaleAsync(owner,depot,line,new(1,50000,1000));
            var result=await Stock(db).SellAsync(owner,depot,line,new(Guid.NewGuid(),1,50000,1000,"Đã giao và nhận tiền"));
            Assert.Equal(expected,result.CostOfGoods);Assert.Equal(preview.CostOfGoods,result.CostOfGoods);
            Assert.Equal(preview.Difference,result.PretaxDifference);
        }
        Assert.Equal(100000,(await Reports(db).CostReportAsync(owner,depot,new())).KnownCostOfGoods);
        await Assert.ThrowsAsync<ArgumentException>(()=>Stock(db).PreviewReuseSaleAsync(owner,depot,line,new(1.001m,50000,0)));
        await Assert.ThrowsAsync<DepotForbiddenException>(()=>Stock(db).PreviewReuseSaleAsync(employee,depot,line,new(1,50000,0)));
    }

    [Fact]
    public async Task Concurrent_fractional_exports_preserve_one_shared_cost_budget()
    {
        await using(var db=Open())await Posted(db,FractionalInput());
        async Task Create(){await using var db=Open();await Batches(db).CreateAsync(owner,depot,new(){OperationId=Guid.NewGuid(),MaterialType="IRON",WeightKg=1.111m});}
        await Task.WhenAll(Create(),Create(),Create());
        await using var verify=Open();var amounts=await verify.DepotBatchCostSources.Where(x=>x.Batch.DepotId==depot).Select(x=>x.CostAmount).ToListAsync();
        Assert.Equal(3,amounts.Count);Assert.Equal(100000,amounts.Sum());Assert.Equal(new decimal?[]{33333,33333,33334},amounts.Order().ToArray());
    }

    [Theory]
    [InlineData(2.5,3)] [InlineData(-2.5,-3)] [InlineData(2.499,2)]
    public void Rounding_is_explicit_half_away_from_zero(decimal input,decimal expected)=>Assert.Equal(expected,DepotMoney.Round(input));

    [Fact]
    public void Cumulative_cost_handles_tiny_quantities_and_many_splits_without_losing_money()
    {
        decimal usedQuantity=0,usedCost=0;
        for(var i=0;i<1000;i++){
            var amount=DepotMoney.TakeCost(7,1,usedQuantity,usedCost,0.001m)!.Value;
            Assert.True(amount>=0);usedCost+=amount;usedQuantity+=0.001m;
        }
        Assert.Equal(7,usedCost);
        Assert.Null(DepotMoney.TakeCost(null,1,0,0,0.001m));
        Assert.Throws<DepotConflictException>(()=>DepotMoney.TakeCost(1,10,5,2,1));
    }
}
