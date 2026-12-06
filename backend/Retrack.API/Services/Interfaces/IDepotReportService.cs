using Retrack.API.DTOs;
using RevenueReportDto = Retrack.API.DTOs.Depot.RevenueReportDto;
using Retrack.API.DTOs.Depot;
using Retrack.API.DTOs.Admin;
namespace Retrack.API.Services.Interfaces;
public interface IDepotReportService
{
    Task<StaffPerformanceSummaryDto> PerformanceSummaryAsync(Guid ownerId, Guid depotId, PeriodQuery period);
    Task<PagedResult<CostTransactionDto>> CostTransactionsAsync(Guid ownerId, Guid depotId, PeriodQuery period, DepotQuery query);
    Task<CostReportDto> CostReportAsync(Guid ownerId, Guid depotId, PeriodQuery period);
    Task<DashboardDto> DashboardAsync(Guid ownerId, Guid depotId);
    Task<RevenueReportDto> RevenueAsync(Guid ownerId, Guid depotId, PeriodQuery period);
    Task<PagedResult<StaffPerformanceDto>> PerformanceAsync(Guid ownerId, Guid depotId, PeriodQuery period, DepotQuery query);
    Task<PagedResult<StaffHistoryDto>> HistoryAsync(Guid ownerId, Guid depotId, Guid staffId, PeriodQuery period, DepotQuery query);
}
