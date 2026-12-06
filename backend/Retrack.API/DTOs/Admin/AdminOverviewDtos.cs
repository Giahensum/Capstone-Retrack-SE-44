namespace Retrack.API.DTOs.Admin
{
    // ===== DASHBOARD ADMIN: hàng đợi "Cần xử lý ngay" và KPI =====

    /// <summary>Số việc đang chờ Admin. Total là tổng các mục, tính ở máy chủ.</summary>
    public sealed record AdminQueueDto(
        int DepotVerifications,
        int FactoryVerifications,
        int SubscriptionOrders,
        int RefundsRequested,
        int RefundsAwaitingTransfer,
        int LiquidationDisputes)
    {
        public int Total => DepotVerifications + FactoryVerifications + SubscriptionOrders
            + RefundsRequested + RefundsAwaitingTransfer + LiquidationDisputes;
    }

    public sealed record AdminOverviewKpiDto(
        int NewUsersLast7Days,
        int NewUsersPrevious7Days,
        int VerifiedDepots,
        int TotalDepots,
        int VerifiedFactories,
        int TotalFactories,
        decimal SubscriptionRevenueThisMonth,
        Dictionary<string, int> PickupsByStatus,
        Dictionary<string, int> BatchesByStatus,
        Dictionary<string, int> LiquidationLotsByStatus);

    public sealed record AdminOverviewDto(DateTime GeneratedAt, AdminQueueDto Queue, AdminOverviewKpiDto Kpi);
}
