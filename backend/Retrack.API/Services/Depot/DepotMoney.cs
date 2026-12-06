namespace Retrack.API.Services.Depot;

/// <summary>Quy tắc nội bộ Depot: kg 3 số lẻ, vốn/đơn vị 9 số lẻ, thành tiền nguyên đồng.</summary>
public static class DepotMoney
{
    public static decimal Round(decimal amount, int digits = 0) => decimal.Round(amount, digits, MidpointRounding.AwayFromZero);
    public static decimal? UnitCost(decimal? total, decimal quantity) => total.HasValue ? Round(total.Value / quantity, 9) : null;

    // Ghi phần chênh giữa vốn cộng dồn và vốn đã ghi; lần lấy hết nhận đúng vốn còn lại.
    // Chặn âm khi hủy một phần các lần phân bổ cũ có phần dư làm tròn khác nhau.
    public static decimal? TakeCost(decimal? total, decimal quantity, decimal usedQuantity, decimal usedCost, decimal take)
    {
        if (quantity <= 0 || take <= 0 || usedQuantity < 0 || usedQuantity + take > quantity)
            throw new ArgumentException("Lượng phân bổ giá vốn không hợp lệ.");
        if (total is null) return null;
        var budget = Round(total.Value);
        var recorded = Round(usedCost);
        if (budget < 0 || recorded < 0 || recorded > budget)
            throw new DepotConflictException("Vốn đã phân bổ vượt vốn nguồn; cần đối soát trước khi xuất tiếp.");
        var cumulative = usedQuantity + take == quantity ? budget : Round(budget * (usedQuantity + take) / quantity);
        return Math.Clamp(cumulative - recorded, 0, budget - recorded);
    }
}
