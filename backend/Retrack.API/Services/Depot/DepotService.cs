using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Services.Interfaces;

namespace Retrack.API.Services.Depot;

public sealed partial class DepotService(Retrack.API.Repositories.Interfaces.IDepotOwnerRepository owners, Retrack.API.Repositories.Interfaces.IDepotPaymentReadRepository payments,
    IDepotSubscriptionService? subscriptions = null) : IDepotService
{
    public async Task<List<DepotSummaryDto>> GetDepotsAsync(Guid ownerId)
    {
        await RequireActiveOwnerAsync(ownerId);
        return await owners.ListAsync(ownerId);
    }

    private async Task RequireActiveOwnerAsync(Guid ownerId)
    {
        if (!await owners.IsActiveOwnerAsync(ownerId))
            throw new DepotForbiddenException();
    }

    public async Task RequireOwnerAsync(Guid ownerId, Guid depotId)
    {
        await RequireActiveOwnerAsync(ownerId);
        if (!await owners.OwnsAsync(ownerId, depotId))
            throw new DepotForbiddenException();
    }

    public async Task RequireTradingAsync(Guid ownerId, Guid depotId)
    {
        await RequireOwnerAsync(ownerId, depotId);
        if ((await owners.FindAsync(depotId)).VerificationStatus != "APPROVED")
            throw new DepotConflictException("Kho chưa được Admin xác minh hồ sơ. Vui lòng nộp hồ sơ và chờ duyệt trước khi tạo giao dịch mới.");
        if (subscriptions != null) await subscriptions.RequireAccessAsync(depotId);
    }

    public async Task<PagedResult<DepotPaymentDto>> GetPaymentsAsync(Guid ownerId, Guid depotId, DepotQuery query)
    {
        await RequireOwnerAsync(ownerId, depotId);
        if (!string.IsNullOrEmpty(query.Status) && query.Status is not ("SELLER_CONFIRMED" or "AWAITING_PAYMENT" or "PAYMENT_SENT" or "DONE"))
            throw new ArgumentException("Trạng thái thanh toán không hợp lệ.");
        return await payments.ListAsync(depotId, query);
    }
    public async Task<DepotPaymentDto> GetPaymentAsync(Guid ownerId, Guid depotId, Guid requestId)
    {
        await RequireOwnerAsync(ownerId, depotId);
        return await payments.FindAsync(depotId, requestId) ?? throw new KeyNotFoundException("Không tìm thấy thanh toán trong kho.");
    }
    public async Task<PaymentSummaryDto> GetPaymentSummaryAsync(Guid ownerId, Guid depotId)
    {
        await RequireOwnerAsync(ownerId, depotId);
        // Ngày nghiệp vụ Việt Nam, đổi sang UTC để so sánh timestamptz.
        return await payments.SummaryAsync(depotId, DateTime.UtcNow.AddHours(7).Date.AddHours(-7));
    }

    public async Task<DepotReviewListDto> GetReviewsAsync(Guid ownerId, Guid depotId, DepotReviewQuery query)
    {
        await RequireOwnerAsync(ownerId, depotId);
        var source = (query.Source ?? "").Trim().ToUpperInvariant();
        if (source is not ("" or "ALL" or "SELLER" or "FACTORY"))
            throw new ArgumentException("Nguồn đánh giá không hợp lệ. Chỉ chấp nhận ALL, SELLER hoặc FACTORY.");
        if (query.Rating.HasValue && query.Rating.Value is < 1 or > 5)
            throw new ArgumentException("Số sao lọc phải từ 1 đến 5.");
        return await owners.ReviewsAsync(depotId, query);
    }
}
