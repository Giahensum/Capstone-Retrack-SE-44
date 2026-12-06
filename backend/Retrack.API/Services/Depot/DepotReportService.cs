using RevenueReportDto = Retrack.API.DTOs.Depot.RevenueReportDto;
using RevenuePointDto = Retrack.API.DTOs.Depot.RevenuePointDto;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Services.Interfaces;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Services.Depot;

public sealed class DepotReportService(IDepotReportRepository reports, IDepotStaffRepository staffRepository, IDepotService scope, IInventoryService inventory) : IDepotReportService
{
    public async Task<StaffPerformanceSummaryDto> PerformanceSummaryAsync(Guid ownerId, Guid depotId, PeriodQuery period)
    {
        await scope.RequireOwnerAsync(ownerId, depotId); var (start, end) = period.Bounds();
        return await reports.PerformanceSummaryAsync(depotId, start, end);
    }
    public async Task<PagedResult<CostTransactionDto>> CostTransactionsAsync(Guid ownerId, Guid depotId, PeriodQuery period, DepotQuery query)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var (start, end) = period.Bounds();
        if (query.Page < 1 || query.Page > 1000000 || query.PageSize < 1 || query.PageSize > 100 || query.Search?.Length > 255 ||
            query.Status is not (null or "" or "COMPLETE" or "INCOMPLETE"))
            throw new ArgumentException("Bộ lọc hoặc phân trang báo cáo không hợp lệ.");
        return await reports.CostTransactionsAsync(depotId, start, end, query);
    }
    public async Task<CostReportDto> CostReportAsync(Guid ownerId, Guid depotId, PeriodQuery period)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var (start, end) = period.Bounds();
        var channels = await reports.CostChannelsAsync(depotId, start, end);
        return new(channels.Sum(x => x.TransactionCount), channels.Sum(x => x.IncompleteCount),
            channels.All(x => x.GrossRevenue.HasValue) ? channels.Sum(x => x.GrossRevenue) : null,
            channels.All(x => x.NetRevenue.HasValue) ? channels.Sum(x => x.NetRevenue) : null,
            channels.Sum(x => x.KnownCostOfGoods), channels.Sum(x => x.SellingCosts),
            channels.All(x => x.PretaxDifference.HasValue) ? channels.Sum(x => x.PretaxDifference) : null, channels,
            "Chênh lệch tiền hàng = tiền theo quyết toán − VAT đầu ra đã khai − giá vốn − chi phí bán. Giá vốn và chi phí theo số kho đã ghi, chưa tự tách VAT đầu vào hoặc tính thuế thu nhập. Giao dịch cũ/đồ cũ chưa khai VAT được hiển thị theo số đã lưu, cần đối chiếu chứng từ trước khi kết luận lãi sau thuế. Theo ngày quyết toán Factory hoặc ghi bán đồ cũ (giờ Việt Nam), chưa xác nhận tiền về ngân hàng. Vốn sau đối soát giữ lịch sử và snapshot gốc. Thiếu nguồn hoặc bút toán đối soát thì chưa kết luận chênh lệch.",
            channels.Sum(x => x.OutputVat),
            channels.All(x => x.SettlementAmount.HasValue) ? channels.Sum(x => x.SettlementAmount) : null,
            channels.Sum(x => x.TransactionCount) > 0 && channels.Sum(x => x.TransactionCount - x.IncompleteCount) == 0
                ? null : channels.Sum(x => x.DeterminedDifference ?? 0));
    }
    public async Task<RevenueReportDto> RevenueAsync(Guid ownerId, Guid depotId, PeriodQuery period)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var (start, end) = period.Bounds();
        var (revenue, costs) = await reports.DailyAmountsAsync(depotId, start, end);
        DateOnly Bucket(DateTime day) => period.GroupBy switch {
            "month" => new(day.Year, day.Month, 1),
            "week" => DateOnly.FromDateTime(day.AddDays(-((int)day.DayOfWeek + 6) % 7)),
            _ => DateOnly.FromDateTime(day)
        };
        var points = revenue.Select(r => new RevenuePointDto(Bucket(r.Date), r.Amount, 0))
            .Concat(costs.Select(r => new RevenuePointDto(Bucket(r.Date), 0, r.Amount)))
            .GroupBy(r => r.Date).OrderBy(g => g.Key).Select(g => new RevenuePointDto(g.Key, g.Sum(r => r.Revenue), g.Sum(r => r.PurchaseCost))).ToList();
        return new(revenue.Sum(r => r.Amount), costs.Sum(r => r.Amount), points);
    }
    public async Task<DashboardDto> DashboardAsync(Guid ownerId, Guid depotId)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var day = DateTime.UtcNow.AddHours(7).Date.AddHours(-7);
        var report = await RevenueAsync(ownerId, depotId, new());
        var counts = await reports.DashboardCountsAsync(depotId, day);
        return new(counts.NewRequests, (await inventory.GetAsync(ownerId, depotId)).Sum(i => i.AvailableKg),
            counts.OpenBatches, counts.AwaitingPayment, report.Revenue, report.PurchaseCost, counts.RejectedQualityBatches);
    }
    public async Task<PagedResult<StaffPerformanceDto>> PerformanceAsync(Guid ownerId, Guid depotId, PeriodQuery period, DepotQuery query)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var (start, end) = period.Bounds();
        return await reports.PerformanceAsync(depotId, start, end, query);
    }
    public async Task<PagedResult<StaffHistoryDto>> HistoryAsync(Guid ownerId, Guid depotId, Guid staffId, PeriodQuery period, DepotQuery query)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var (start, end) = period.Bounds();
        var staff = await staffRepository.FindAsync(depotId, staffId) ?? throw new KeyNotFoundException("Không tìm thấy nhân viên trong kho.");
        return await reports.HistoryAsync(depotId, staff, start, end, query);
    }
}
