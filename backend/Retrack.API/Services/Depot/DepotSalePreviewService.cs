using Retrack.API.DTOs.Depot;
using Retrack.API.Services.Shared;

namespace Retrack.API.Services.Depot;

public sealed partial class DepotStockService
{
    public async Task<BatchPriceEstimateDto> EstimateBatchPriceAsync(Guid ownerId, Guid depotId, Guid batchId, BatchPriceEstimateInput dto)
    {
        if (dto.FeePercent < 0 || dto.MarginPercent < 0 || dto.FeePercent >= 100 || dto.MarginPercent >= 100 || dto.FeePercent+dto.MarginPercent >= 100 ||
            DepotMoney.Round(dto.FeePercent,2)!=dto.FeePercent || DepotMoney.Round(dto.MarginPercent,2)!=dto.MarginPercent)
            throw new ArgumentException("Tỷ lệ tối đa 2 số lẻ, không âm và tổng phải dưới 100%.");
        var costs=await BatchCostsAsync(ownerId,depotId,batchId,1,1);
        var batch=await repository.FindBatchAsync(depotId,batchId) ?? throw new KeyNotFoundException("Không tìm thấy lô.");
        return new(costs.HasCompleteCost && !costs.NeedsCostReconciliation
            ? decimal.Ceiling(((costs.AdjustedCostOfGoods ?? costs.CostOfGoods)!.Value+costs.SellingCosts)
                / (1-(dto.FeePercent+dto.MarginPercent)/100) / batch.DeclaredWeightKg) : null);
    }
    public async Task<ReuseSalePreviewDto> PreviewReuseSaleAsync(Guid ownerId, Guid depotId, Guid lineId, ReuseSalePreviewInput dto)
    {
        await scope.RequireOwnerAsync(ownerId,depotId);
        if (dto.Quantity<=0 || dto.Quantity>1_000_000_000 || decimal.Truncate(dto.Quantity)!=dto.Quantity)
            throw new ArgumentException("Số lượng bán phải nguyên dương, tối đa một tỷ đơn vị.");
        Money(dto.UnitPrice); Money(dto.SellingCost); Money(dto.Quantity*dto.UnitPrice);
        var line=await repository.FindLineAsync(depotId,lineId) ?? throw new KeyNotFoundException("Không tìm thấy món đồ.");
        var usage=await repository.ReuseCostUsageAsync(lineId);
        if (line.Kind!="REUSABLE" || line.Receipt.Status!="POSTED" || dto.Quantity<=0 || dto.Quantity>line.Quantity-usage.Quantity || decimal.Truncate(dto.Quantity)!=dto.Quantity)
            throw new ArgumentException("Số lượng bán phải nguyên dương và không vượt đồ còn lại.");
        var cost=DepotMoney.TakeCost(await repository.CurrentLineCostAsync(lineId),line.Quantity,usage.Quantity,usage.Cost,dto.Quantity);
        return new(cost,dto.Quantity*dto.UnitPrice,dto.Quantity*dto.UnitPrice-dto.SellingCost-cost);
    }
    public async Task<BatchSalePreviewDto> PreviewSaleAsync(Guid ownerId, Guid depotId, BatchSalePreviewInput dto)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var material = MaterialCatalog.RequireCode(dto.MaterialType);
        if (dto.WeightKg <= 0 || dto.WeightKg > 1_000_000_000 || decimal.Round(dto.WeightKg, 3) != dto.WeightKg ||
            dto.PricePerKg is < 0 or > 1_000_000_000 || dto.PricePerKg.HasValue && decimal.Round(dto.PricePerKg.Value, 2) != dto.PricePerKg)
            throw new ArgumentException("Cần khối lượng dương tối đa 3 số lẻ và giá dự kiến không âm tối đa 2 số lẻ.");
        Money(dto.SellingCost);
        var layers = await repository.AvailableLayersAsync(depotId, material);
        // Cùng nguồn FIFO và làm tròn snapshot như lúc giữ hàng, nhưng xem trước không ghi/giữ tồn.
        var takes = DepotCosting.Take(dto.WeightKg, layers.Select(x => new CostingSource(x.Id, x.Quantity, x.UnitCost)).ToArray());
        var byId = layers.ToDictionary(x => x.Id);
        var amounts = takes.Select(x => { var s = byId[x.Id]; return DepotMoney.TakeCost(s.TotalCost, s.TotalQuantity, s.UsedQuantity, s.UsedCost, x.Quantity); }).ToArray();
        var complete = amounts.All(x => x.HasValue);
        decimal? cost = complete ? amounts.Sum(x => x!.Value) : null;
        decimal? revenue = dto.PricePerKg.HasValue ? DepotMoney.Round(dto.WeightKg * dto.PricePerKg.Value) : null;
        if (revenue > 1_000_000_000_000) throw new ArgumentException("Giá trị dự kiến vượt mức 1.000 tỷ đồng; kiểm tra giá và khối lượng.");
        return new(dto.WeightKg, complete, cost, dto.SellingCost, revenue, revenue - cost - dto.SellingCost,
            complete ? decimal.Ceiling((cost!.Value + dto.SellingCost) / dto.WeightKg * 100) / 100 : null, takes.Count);
    }
}
