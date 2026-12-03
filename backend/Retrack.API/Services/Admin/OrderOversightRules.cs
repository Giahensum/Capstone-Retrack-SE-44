using System.Linq.Expressions;
using Retrack.API.Data;
using Retrack.API.Models;

namespace Retrack.API.Services.Admin;

public sealed record StuckRule<T>(string Code, string Reason, Expression<Func<T, bool>> Predicate);

public sealed class StuckHit
{
    public Guid Id { get; set; }
    public int Rule { get; set; }
}

/// <summary>
/// Quy tắc "bị kẹt hoặc quá hạn" cho trang giám sát. Chỉ dùng để Admin chú ý, không tự đổi trạng thái nghiệp vụ.
/// Mọi điều kiện là biểu thức để database lọc và đếm. Thứ tự trong danh sách là thứ tự ưu tiên khi hiện lý do.
/// Mốc "đứng yên" dùng cột sự kiện riêng nếu có; nếu không thì dùng updated_at (trigger database cập nhật mỗi lần sửa dòng).
/// </summary>
public static class OrderOversightRules
{
    // ── Đơn thu gom ──
    public const int PickupOwnerReviewDays = 1;     // Đơn bị trả về chủ kho để hẹn lại lịch.
    public const int PickupUnscheduledDays = 2;     // Đơn cũ không có ngày thu gom, chưa ai nhận.
    public const int PickupScheduledIdleDays = 3;   // Đơn cũ không có ngày thu gom, đã nhận nhưng chưa check-in.
    public const int PickupCollectingDays = 1;      // Đã check-in nhưng chưa gửi kết quả cân (việc trong ngày).
    public const int PickupSellerConfirmDays = 2;   // Chờ người bán xác nhận kết quả cân.
    public const int PickupHandoverDays = 1;        // Người bán đã đồng ý, nhân viên chưa bàn giao cho chủ kho.
    public const int PickupPaymentDays = 3;         // Chủ kho chưa trả tiền kể từ lúc bàn giao.
    public const int PickupPaymentConfirmDays = 3;  // Người bán chưa xác nhận đã nhận tiền.

    // ── Lô xuất kho ──
    public const int BatchFactoryResponseDays = 3;  // Nhà máy chưa trả lời đề nghị nhận lô.
    public const int BatchAwaitingPickupDays = 3;   // Đã được nhận nhưng hàng chưa rời kho.
    public const int BatchInTransitDays = 2;        // Đang vận chuyển quá lâu.
    public const int BatchAwaitingReceiptDays = 2;  // Đã giao nhưng nhà máy chưa xác nhận nhận hàng.
    public const int BatchQualityDays = 3;          // Đã nhận/đã cân nhưng chưa xong KCS.
    public const int BatchProposalDays = 3;         // Đạt KCS nhưng nhà máy chưa đề xuất giá.
    public const int BatchNegotiationDays = 7;      // Thương lượng lại hoặc tranh chấp giá.
    public const int BatchSettlementPendingDays = 7; // Vựa chưa phản hồi đề xuất giá.
    public const int BatchPaymentDays = 3;          // Vựa đã đồng ý giá, nhà máy chưa báo thanh toán.
    public const int BatchPaymentConfirmDays = 3;   // Nhà máy đã báo trả, vựa chưa xác nhận nhận tiền.
    public const int BatchReturnDays = 7;           // Trả hàng chưa khép.

    // ── Chuyến vận chuyển ──
    public const int TransportNoDriverDays = 2;
    public const int TransportNotPickedUpDays = 2;
    public const int TransportNotStartedDays = 1;
    public const int TransportOnRoadDays = 2;
    public const int TransportNotReceivedDays = 2;
    public const int TransportCarrierWaitingDays = 2;

    // ── Phiên thanh lý V2 ──
    public const int LiquidationCloseGraceHours = 1; // Worker đóng phiên chạy nền; trễ hơn mức này là bất thường.
    public const int LiquidationDisputeDays = 2;     // Báo bỏ mua chưa được Admin xử lý.
    public const int LiquidationPaymentConfirmDays = 3;
    public const int LiquidationReceiveConfirmDays = 3;

    public static IReadOnlyList<StuckRule<PickupRequest>> Pickups(DateTime now)
    {
        var today = DateOnly.FromDateTime(now.AddHours(7));
        var ownerReview = now.AddDays(-PickupOwnerReviewDays);
        var unscheduled = now.AddDays(-PickupUnscheduledDays);
        var scheduledIdle = now.AddDays(-PickupScheduledIdleDays);
        var collecting = now.AddDays(-PickupCollectingDays);
        var sellerConfirm = now.AddDays(-PickupSellerConfirmDays);
        var handover = now.AddDays(-PickupHandoverDays);
        var payment = now.AddDays(-PickupPaymentDays);
        var paymentConfirm = now.AddDays(-PickupPaymentConfirmDays);
        return
        [
            new("SCHEDULE_OVERDUE", "Đã qua ngày hẹn thu gom nhưng chưa check-in",
                x => (x.Status == "PENDING" || x.Status == "SCHEDULED") && x.CollectionDate != null && x.CollectionDate < today),
            new("OWNER_REVIEW", $"Chờ chủ kho xử lý lịch quá {PickupOwnerReviewDays} ngày",
                x => x.Status == "PENDING" && x.RequiresOwnerReview && x.UpdatedAt < ownerReview),
            new("NOT_ACCEPTED", $"Chờ tiếp nhận quá {PickupUnscheduledDays} ngày",
                x => x.Status == "PENDING" && x.CollectionDate == null && x.CreatedAt < unscheduled),
            new("SCHEDULED_IDLE", $"Đã nhận đơn nhưng không tiến triển quá {PickupScheduledIdleDays} ngày",
                x => x.Status == "SCHEDULED" && x.CollectionDate == null && x.UpdatedAt < scheduledIdle),
            new("COLLECTING", $"Đã check-in nhưng chưa gửi kết quả cân quá {PickupCollectingDays} ngày",
                x => x.Status == "IN_PROGRESS" && x.UpdatedAt < collecting),
            new("SELLER_CONFIRM", $"Chờ người bán xác nhận kết quả cân quá {PickupSellerConfirmDays} ngày",
                x => x.Status == "WEIGHED" && x.UpdatedAt < sellerConfirm),
            new("HANDOVER", $"Chờ nhân viên bàn giao cho chủ kho quá {PickupHandoverDays} ngày",
                x => x.Status == "SELLER_CONFIRMED" && x.UpdatedAt < handover),
            new("AWAITING_PAYMENT", $"Chờ chủ kho thanh toán quá {PickupPaymentDays} ngày",
                x => x.Status == "AWAITING_PAYMENT" && (x.StockReceivedAt ?? x.UpdatedAt) < payment),
            new("PAYMENT_CONFIRM", $"Chờ người bán xác nhận nhận tiền quá {PickupPaymentConfirmDays} ngày",
                x => x.Status == "PAYMENT_SENT" && x.UpdatedAt < paymentConfirm),
        ];
    }

    public static IReadOnlyList<StuckRule<InventoryBatch>> Batches(DateTime now)
    {
        var response = now.AddDays(-BatchFactoryResponseDays);
        var pickup = now.AddDays(-BatchAwaitingPickupDays);
        var transit = now.AddDays(-BatchInTransitDays);
        var receipt = now.AddDays(-BatchAwaitingReceiptDays);
        var quality = now.AddDays(-BatchQualityDays);
        var proposal = now.AddDays(-BatchProposalDays);
        var negotiation = now.AddDays(-BatchNegotiationDays);
        var pending = now.AddDays(-BatchSettlementPendingDays);
        var payment = now.AddDays(-BatchPaymentDays);
        var paymentConfirm = now.AddDays(-BatchPaymentConfirmDays);
        var returning = now.AddDays(-BatchReturnDays);
        // Lô đang mở bán (DRAFT, LISTED, MARKETPLACE) chờ người mua là bình thường nên không gắn cờ.
        return
        [
            new("FACTORY_RESPONSE", $"Nhà máy chưa phản hồi đề nghị quá {BatchFactoryResponseDays} ngày",
                x => (x.Status == "PENDING_APPROVAL" || x.Status == "PENDING_FACTORY") && x.UpdatedAt < response),
            new("AWAITING_PICKUP", $"Chờ lấy hàng quá {BatchAwaitingPickupDays} ngày",
                x => (x.Status == "ACCEPTED" || x.Status == "TRANSPORT_READY" || x.Status == "READY_FOR_PICKUP")
                    && x.FactoryReceivedAt == null && x.UpdatedAt < pickup),
            new("IN_TRANSIT", $"Đang vận chuyển quá {BatchInTransitDays} ngày",
                x => (x.Status == "IN_TRANSIT" || x.Status == "IN_PROGRESS") && x.FactoryReceivedAt == null && x.UpdatedAt < transit),
            new("AWAITING_RECEIPT", $"Đã giao nhưng nhà máy chưa nhận quá {BatchAwaitingReceiptDays} ngày",
                x => x.Status == "DELIVERED" && x.FactoryReceivedAt == null && x.UpdatedAt < receipt),
            new("QUALITY", $"Nhà máy chưa hoàn tất cân và KCS quá {BatchQualityDays} ngày",
                x => (x.Status == "RECEIVED" || x.Status == "WEIGHED") && x.UpdatedAt < quality),
            new("PRICE_PROPOSAL", $"Đạt KCS nhưng chưa có đề xuất giá quá {BatchProposalDays} ngày",
                x => x.Status == "VERIFIED" && x.UpdatedAt < proposal),
            new("NEGOTIATION", $"Thương lượng hoặc tranh chấp giá quá {BatchNegotiationDays} ngày",
                x => (x.Status == "NEGOTIATING" || x.Status == "SETTLEMENT_DISPUTED") && x.UpdatedAt < negotiation),
            new("SETTLEMENT_PENDING", $"Chờ vựa đồng ý giá quá {BatchSettlementPendingDays} ngày",
                x => x.Status == "SETTLEMENT_PENDING" && (x.SettlementProposedAt ?? x.UpdatedAt) < pending),
            new("AWAITING_PAYMENT", $"Đã đồng ý giá, chờ nhà máy thanh toán quá {BatchPaymentDays} ngày",
                x => x.Status == "SETTLEMENT_ACCEPTED" && (x.SettlementApprovedAt ?? x.UpdatedAt) < payment),
            // Dữ liệu quy trình cũ (version 0) dùng COMPLETED làm trạng thái kết thúc nên không gắn cờ.
            new("PAYMENT_CONFIRM", $"Chờ vựa xác nhận nhận tiền quá {BatchPaymentConfirmDays} ngày",
                x => x.Status == "COMPLETED" && x.SettlementWorkflowVersion > 0 && x.DepotPaymentConfirmedAt == null && x.UpdatedAt < paymentConfirm),
            new("RETURN", $"Trả hàng chưa khép quá {BatchReturnDays} ngày",
                x => (x.Status == "RETURN_REQUESTED" || x.Status == "RETURNING") && x.UpdatedAt < returning),
        ];
    }

    public static IReadOnlyList<StuckRule<TransportJob>> Transport(AppDbContext db, DateTime now)
    {
        var noDriver = now.AddDays(-TransportNoDriverDays);
        var notPickedUp = now.AddDays(-TransportNotPickedUpDays);
        var notStarted = now.AddDays(-TransportNotStartedDays);
        var onRoad = now.AddDays(-TransportOnRoadDays);
        var notReceived = now.AddDays(-TransportNotReceivedDays);
        var carrier = now.AddDays(-TransportCarrierWaitingDays);
        string[] closed = ["CANCELLED", "RETURNED", "COMPLETED", "PAID", "REJECTED"];
        return
        [
            new("INCIDENT", "Tài xế đã báo sự cố, chuyến chưa giao",
                x => (x.Status == "PICKED_UP" || x.Status == "IN_TRANSIT" || x.Status == "ON_THE_WAY")
                    && db.DriverDeliveryEvents.Any(e => e.JobId == x.Id && e.DriverId == x.DriverId && e.Action == "incident")),
            new("CARRIER_UNKNOWN", "Chưa rõ kết quả đặt xe thuê ngoài, cần đối soát",
                x => x.Status != "DELIVERED" && db.ExternalShipments.Any(s => s.BatchId == x.BatchId && s.Status == "UNKNOWN")),
            new("CARRIER_WAITING", $"Chờ xe thuê ngoài quá {TransportCarrierWaitingDays} ngày",
                x => x.Status == "EXTERNAL_WAITING" && !closed.Contains(x.Batch.Status) && x.Batch.FactoryReceivedAt == null && x.UpdatedAt < carrier),
            new("NO_DRIVER", $"Chưa có tài xế nhận quá {TransportNoDriverDays} ngày",
                x => x.Status == "PENDING" && !closed.Contains(x.Batch.Status) && x.Batch.FactoryReceivedAt == null && x.UpdatedAt < noDriver),
            new("NOT_PICKED_UP", $"Tài xế nhận chuyến nhưng chưa lấy hàng quá {TransportNotPickedUpDays} ngày",
                x => x.Status == "ACCEPTED" && !closed.Contains(x.Batch.Status) && x.Batch.FactoryReceivedAt == null && x.UpdatedAt < notPickedUp),
            new("NOT_STARTED", $"Đã lấy hàng nhưng chưa khởi hành quá {TransportNotStartedDays} ngày",
                x => x.Status == "PICKED_UP" && x.Batch.FactoryReceivedAt == null && x.UpdatedAt < notStarted),
            new("ON_ROAD", $"Đang trên đường quá {TransportOnRoadDays} ngày",
                x => (x.Status == "IN_TRANSIT" || x.Status == "ON_THE_WAY") && x.Batch.FactoryReceivedAt == null && x.UpdatedAt < onRoad),
            new("NOT_RECEIVED", $"Đã giao nhưng nhà máy chưa nhận quá {TransportNotReceivedDays} ngày",
                x => x.Status == "DELIVERED" && !closed.Contains(x.Batch.Status) && x.Batch.FactoryReceivedAt == null && x.UpdatedAt < notReceived),
        ];
    }

    public static IReadOnlyList<StuckRule<LiquidationLot>> Liquidations(AppDbContext db, DateTime now)
    {
        var close = now.AddHours(-LiquidationCloseGraceHours);
        var dispute = now.AddDays(-LiquidationDisputeDays);
        var paymentConfirm = now.AddDays(-LiquidationPaymentConfirmDays);
        var receive = now.AddDays(-LiquidationReceiveConfirmDays);
        return
        [
            new("NOT_CLOSED", "Đã hết giờ trả giá nhưng phiên chưa được chốt",
                x => x.Status == "PUBLISHED" && x.BiddingEnd < close),
            new("DISPUTE", $"Báo bỏ mua chờ Admin xử lý quá {LiquidationDisputeDays} ngày",
                x => db.LiquidationAgreements.Any(a => a.LotId == x.Id && a.AbandonReportedAt != null && a.Resolution == null && a.AbandonReportedAt < dispute)),
            new("PAYMENT_CONFIRM", $"Chờ người bán xác nhận tiền quá {LiquidationPaymentConfirmDays} ngày",
                x => db.LiquidationAgreements.Any(a => a.LotId == x.Id && a.Resolution != "CANCELLED" && (a.AbandonReportedAt == null || a.Resolution != null)
                    && a.PaymentConfirmedAt == null && a.PaymentReportedAt < paymentConfirm)),
            new("RECEIVE_CONFIRM", $"Chờ kho xác nhận nhận hàng quá {LiquidationReceiveConfirmDays} ngày",
                x => db.LiquidationAgreements.Any(a => a.LotId == x.Id && a.Resolution != "CANCELLED" && (a.AbandonReportedAt == null || a.Resolution != null)
                    && a.OwnerCollectedAt == null && a.SellerHandedOverAt < receive)),
            new("COLLECTION_OVERDUE", "Quá hạn thu gom mà thỏa thuận chưa hoàn tất",
                x => x.Status == "AWARDED" && x.CollectionDeadline < now
                    && db.LiquidationAgreements.Any(a => a.LotId == x.Id && a.Resolution != "CANCELLED" && (a.AbandonReportedAt == null || a.Resolution != null)
                        && a.OwnerCollectedAt == null)),
        ];
    }

    // Gộp mọi quy tắc bằng OR để lọc/đếm "bị kẹt" ngay trong database.
    public static Expression<Func<T, bool>> Any<T>(IReadOnlyList<StuckRule<T>> rules)
    {
        var row = Expression.Parameter(typeof(T), "row");
        var body = rules.Select(r => Rebind(r.Predicate, row)).Aggregate(Expression.OrElse);
        return Expression.Lambda<Func<T, bool>>(body, row);
    }

    // Trả chỉ số quy tắc đầu tiên khớp (-1 nếu không kẹt), cũng tính trong database.
    public static Expression<Func<T, StuckHit>> FirstMatch<T>(IReadOnlyList<StuckRule<T>> rules, Expression<Func<T, Guid>> id)
    {
        var row = Expression.Parameter(typeof(T), "row");
        Expression match = Expression.Constant(-1);
        for (var i = rules.Count - 1; i >= 0; i--)
            match = Expression.Condition(Rebind(rules[i].Predicate, row), Expression.Constant(i), match);
        var init = Expression.MemberInit(Expression.New(typeof(StuckHit)),
            Expression.Bind(typeof(StuckHit).GetProperty(nameof(StuckHit.Id))!, Rebind(id, row)),
            Expression.Bind(typeof(StuckHit).GetProperty(nameof(StuckHit.Rule))!, match));
        return Expression.Lambda<Func<T, StuckHit>>(init, row);
    }

    private static Expression Rebind(LambdaExpression lambda, ParameterExpression row) =>
        new Replace(lambda.Parameters[0], row).Visit(lambda.Body);

    private sealed class Replace(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
