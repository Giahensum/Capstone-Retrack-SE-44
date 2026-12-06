using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Services.Admin
{
    public interface IAdminOverviewService
    {
        Task<AdminOverviewDto> GetOverviewAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// Tổng quan cho Admin: chỉ đọc, mọi phép đếm và tổng hợp chạy trong database.
    /// Huy hiệu menu gọi lại mỗi 60 giây nên không tải entity về bộ nhớ.
    /// </summary>
    public sealed class AdminOverviewService(AppDbContext db, TimeProvider clock) : IAdminOverviewService
    {
        public async Task<AdminOverviewDto> GetOverviewAsync(CancellationToken ct = default)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var weekAgo = now.AddDays(-7);
            var twoWeeksAgo = now.AddDays(-14);
            // Đầu tháng theo giờ Việt Nam, cùng quy tắc với số liệu doanh thu gói hiện có.
            var local = now.AddHours(7);
            var monthStart = new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);

            var queue = new AdminQueueDto(
                DepotVerifications: await db.DepotVerificationSubmissions.CountAsync(x => x.Status == "SUBMITTED", ct),
                FactoryVerifications: await db.Factories.CountAsync(x => x.VerificationStatus == "SUBMITTED", ct),
                // Chỉ đơn đã gửi chứng từ mới cần Admin đối soát; đơn PENDING chưa có chứng từ đang chờ chủ kho.
                SubscriptionOrders: await db.DepotSubscriptionOrders.CountAsync(x => x.Status == "PENDING" && x.ProofUrl != null, ct),
                RefundsRequested: await db.DepotSubscriptionRefunds.CountAsync(x => x.Status == "REQUESTED", ct),
                // APPROVED: đã duyệt nhưng tiền chưa được ghi nhận là đã chuyển (REFUNDED).
                RefundsAwaitingTransfer: await db.DepotSubscriptionRefunds.CountAsync(x => x.Status == "APPROVED", ct),
                // Cùng điều kiện với danh sách "Chờ xử lý" của trang báo bỏ mua.
                LiquidationDisputes: await db.LiquidationAgreements.CountAsync(
                    x => x.FormatVersion == 2 && x.AbandonReportedAt != null && x.Resolution == null, ct));

            var pickups = await db.PickupRequests.GroupBy(x => x.Status)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            var batches = await db.InventoryBatches.GroupBy(x => x.Status)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            var lots = await db.LiquidationLots.GroupBy(x => x.Status)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

            var kpi = new AdminOverviewKpiDto(
                NewUsersLast7Days: await db.Users.CountAsync(x => x.CreatedAt >= weekAgo && x.CreatedAt <= now, ct),
                NewUsersPrevious7Days: await db.Users.CountAsync(x => x.CreatedAt >= twoWeeksAgo && x.CreatedAt < weekAgo, ct),
                VerifiedDepots: await db.Depots.CountAsync(x => x.VerificationStatus == "APPROVED", ct),
                TotalDepots: await db.Depots.CountAsync(ct),
                // NULL là nhà máy cũ, các luồng giao dịch đang coi là đã xác minh.
                VerifiedFactories: await db.Factories.CountAsync(x => x.VerificationStatus == null || x.VerificationStatus == "APPROVED", ct),
                TotalFactories: await db.Factories.CountAsync(ct),
                SubscriptionRevenueThisMonth: await db.DepotSubscriptionOrders
                    .Where(x => x.Status == "PAID" && x.PaidAt >= monthStart).SumAsync(x => (decimal?)x.Amount, ct) ?? 0,
                PickupsByStatus: pickups,
                BatchesByStatus: batches,
                LiquidationLotsByStatus: lots);

            return new AdminOverviewDto(now, queue, kpi);
        }
    }
}
