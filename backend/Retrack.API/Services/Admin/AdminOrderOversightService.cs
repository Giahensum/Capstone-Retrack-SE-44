using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Services.Liquidation;

namespace Retrack.API.Services.Admin;

public interface IAdminOrderOversightService
{
    Task<PagedResult<AdminPickupRowDto>> PickupsAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminOrderSummaryDto> PickupSummaryAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminPickupDetailDto> PickupAsync(Guid id, CancellationToken ct = default);
    Task<PagedResult<AdminBatchRowDto>> BatchesAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminOrderSummaryDto> BatchSummaryAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminBatchDetailDto> BatchAsync(Guid id, CancellationToken ct = default);
    Task<PagedResult<AdminTransportRowDto>> TransportAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminOrderSummaryDto> TransportSummaryAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminTransportDetailDto> TransportDetailAsync(Guid id, CancellationToken ct = default);
    Task<PagedResult<AdminLiquidationRowDto>> LiquidationsAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminOrderSummaryDto> LiquidationSummaryAsync(AdminOrderQuery query, CancellationToken ct = default);
    Task<AdminLiquidationDetailDto> LiquidationAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// Giám sát toàn hệ thống cho Admin. Chỉ đọc: không có SaveChanges, không khóa dòng, không đổi trạng thái.
/// Không đọc cột phí cũ; số tiền hiển thị là tiền hàng.
/// </summary>
public sealed class AdminOrderOversightService(AppDbContext db, TimeProvider? clock = null) : IAdminOrderOversightService
{
    private DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    // ───────────────────────── Đơn thu gom ─────────────────────────
    private IQueryable<PickupRequest> PickupSource(AdminOrderQuery query)
    {
        var (from, to) = Range(query);
        var rows = db.PickupRequests.AsNoTracking().AsQueryable();
        if (from.HasValue) rows = rows.Where(x => x.CreatedAt >= from);
        if (to.HasValue) rows = rows.Where(x => x.CreatedAt < to);
        if (Pattern(query.Search) is { } p)
            rows = rows.Where(x => EF.Functions.ILike(x.Id.ToString(), p, "\\") || EF.Functions.ILike(x.Address, p, "\\")
                || EF.Functions.ILike(x.Seller.FullName, p, "\\") || x.Seller.Phone != null && EF.Functions.ILike(x.Seller.Phone, p, "\\")
                || x.TargetDepot != null && EF.Functions.ILike(x.TargetDepot.Name, p, "\\")
                || x.AcceptedCollector != null && EF.Functions.ILike(x.AcceptedCollector.FullName, p, "\\"));
        return rows;
    }

    private static readonly Expression<Func<PickupRequest, AdminPickupRowDto>> PickupRow = x => new AdminPickupRowDto(
        x.Id, x.Status, x.CreatedAt, x.UpdatedAt, x.Seller.FullName,
        x.TargetDepot != null ? x.TargetDepot.Name : null,
        x.AcceptedCollector != null ? x.AcceptedCollector.FullName : null,
        x.CollectionDate, x.GrossAmount);

    public Task<PagedResult<AdminPickupRowDto>> PickupsAsync(AdminOrderQuery query, CancellationToken ct = default)
    {
        var rules = OrderOversightRules.Pickups(Now);
        var rows = PickupSource(query);
        if (Status(query) is { } status) rows = rows.Where(x => x.Status == status);
        return PageAsync(rows, rules, query, x => x.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id), x => x.Id, PickupRow, r => r.Id, ct);
    }

    public Task<AdminOrderSummaryDto> PickupSummaryAsync(AdminOrderQuery query, CancellationToken ct = default) =>
        SummaryAsync(PickupSource(query), OrderOversightRules.Pickups(Now), x => x.Status, ct);

    public async Task<AdminPickupDetailDto> PickupAsync(Guid id, CancellationToken ct = default)
    {
        var source = db.PickupRequests.AsNoTracking().Where(x => x.Id == id);
        var summary = await source.Select(PickupRow).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Không tìm thấy đơn thu gom.");
        summary = (await FlagAsync(source, OrderOversightRules.Pickups(Now), [summary], x => x.Id, r => r.Id, ct))[0];
        var p = await source.Select(x => new
        {
            x.Address, x.Description, x.PreferredDatetime, x.PreferredEndDatetime, x.RequiresOwnerReview, x.DispatchReviewReason,
            x.StockReceivedAt, x.PaymentMethod, x.PaymentReference, HasProof = x.PaymentProofUrl != null && x.PaymentProofUrl != "",
            SellerName = x.Seller.FullName, SellerPhone = x.Seller.Phone,
            Depot = x.TargetDepot == null ? null : new { x.TargetDepot.Name, x.TargetDepot.Address, Owner = x.TargetDepot.Owner.FullName, x.TargetDepot.Owner.Phone },
            Collector = x.AcceptedCollector == null ? null : new { x.AcceptedCollector.FullName, x.AcceptedCollector.Phone }
        }).SingleAsync(ct);

        var parties = new List<AdminPartyDto> { new("SELLER", p.SellerName, null, p.SellerPhone, p.Address) };
        if (p.Depot != null) parties.Add(new("DEPOT", p.Depot.Name, p.Depot.Owner, p.Depot.Phone, p.Depot.Address));
        if (p.Collector != null) parties.Add(new("COLLECTOR", p.Collector.FullName, null, p.Collector.Phone, null));

        var items = await db.PickupRequestItems.AsNoTracking().Where(x => x.PickupRequestId == id).OrderBy(x => x.MaterialType).ThenBy(x => x.Id)
            .Select(x => new AdminPickupLineDto(x.MaterialType, x.WeightKg, x.PricePerKg, x.SubTotal)).ToListAsync(ct);
        var payment = await PaymentAsync("PICKUP_REQUEST", id, ct);

        var timeline = new List<AdminTimelineEntryDto> { new(summary.CreatedAt, "CREATED", "Người bán tạo đơn thu gom", p.SellerName) };
        var dispatch = await db.EmployeeDispatchEvents.AsNoTracking().Where(x => x.PickupId == id).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new { x.CreatedAt, x.Reason, x.FromEmployeeId, x.ToEmployeeId }).ToListAsync(ct);
        var checkIn = await db.PickupCheckIns.AsNoTracking().Where(x => x.PickupRequestId == id)
            .Select(x => new { x.CheckedInAt, Name = x.Employee.FullName }).SingleOrDefaultAsync(ct);
        var events = await db.EmployeeCollectionEvents.AsNoTracking().Where(x => x.PickupRequestId == id).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new { x.CreatedAt, x.Kind, x.FromStatus, x.ToStatus, Name = x.Employee.FullName }).ToListAsync(ct);
        var names = await NamesAsync(dispatch.SelectMany(x => new[] { x.FromEmployeeId, x.ToEmployeeId }), ct);
        timeline.AddRange(dispatch.Select(x => new AdminTimelineEntryDto(x.CreatedAt, "DISPATCH",
            x.ToEmployeeId.HasValue ? $"Phân công cho {Name(names, x.ToEmployeeId) ?? "nhân viên"}" : "Gỡ phân công, chờ xử lý",
            Name(names, x.FromEmployeeId), Note: x.Reason)));
        if (checkIn != null) timeline.Add(new(checkIn.CheckedInAt, "CHECK_IN", "Nhân viên check-in tại điểm thu gom", checkIn.Name, HasImage: true));
        timeline.AddRange(events.Select(x => new AdminTimelineEntryDto(x.CreatedAt, x.Kind, x.Kind switch
        {
            "SUBMITTED" => "Nhân viên gửi kết quả cân",
            "HANDED_OVER" => "Nhân viên bàn giao cho chủ kho",
            "REOPENED" => "Mở lại để cân và định giá lại",
            _ => x.Kind
        }, x.Name, x.FromStatus, x.ToStatus)));
        if (payment != null) timeline.Add(new(payment.RecordedAt, "PAYMENT_RECORDED", "Chủ kho báo đã thanh toán (ghi sổ khoản đã trả)", p.Depot?.Owner, HasImage: p.HasProof));
        AddCurrent(timeline, summary.UpdatedAt, summary.CreatedAt, summary.Status);

        return new(summary, parties, p.Address, p.Description, p.PreferredDatetime, p.PreferredEndDatetime, p.RequiresOwnerReview,
            p.DispatchReviewReason, p.StockReceivedAt, p.PaymentMethod, p.PaymentReference, p.HasProof, payment, items, Sort(timeline));
    }

    // ───────────────────────── Lô và đơn xuất kho ─────────────────────────
    private IQueryable<InventoryBatch> BatchSource(AdminOrderQuery query)
    {
        var (from, to) = Range(query);
        var rows = db.InventoryBatches.AsNoTracking().AsQueryable();
        if (from.HasValue) rows = rows.Where(x => x.CreatedAt >= from);
        if (to.HasValue) rows = rows.Where(x => x.CreatedAt < to);
        if (Pattern(query.Search) is { } p)
            rows = rows.Where(x => EF.Functions.ILike(x.Id.ToString(), p, "\\") || x.Code != null && EF.Functions.ILike(x.Code, p, "\\")
                || EF.Functions.ILike(x.MaterialType, p, "\\") || EF.Functions.ILike(x.Depot.Name, p, "\\")
                || x.TargetFactory != null && EF.Functions.ILike(x.TargetFactory.Name, p, "\\")
                || x.DirectOfferFactory != null && EF.Functions.ILike(x.DirectOfferFactory.Name, p, "\\"));
        return rows;
    }

    private static readonly Expression<Func<InventoryBatch, AdminBatchRowDto>> BatchRow = x => new AdminBatchRowDto(
        x.Id, x.Code, x.Status, x.CreatedAt, x.UpdatedAt, x.MaterialType, x.DeclaredWeightKg, x.ActualWeightKg, x.Depot.Name,
        x.TargetFactory != null ? x.TargetFactory.Name : x.DirectOfferFactory != null ? x.DirectOfferFactory.Name : null,
        x.ShippingMethod, x.GrossAmount);

    public Task<PagedResult<AdminBatchRowDto>> BatchesAsync(AdminOrderQuery query, CancellationToken ct = default)
    {
        var rules = OrderOversightRules.Batches(Now);
        var rows = BatchSource(query);
        if (Status(query) is { } status) rows = rows.Where(x => x.Status == status);
        return PageAsync(rows, rules, query, x => x.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id), x => x.Id, BatchRow, r => r.Id, ct);
    }

    public Task<AdminOrderSummaryDto> BatchSummaryAsync(AdminOrderQuery query, CancellationToken ct = default) =>
        SummaryAsync(BatchSource(query), OrderOversightRules.Batches(Now), x => x.Status, ct);

    public async Task<AdminBatchDetailDto> BatchAsync(Guid id, CancellationToken ct = default)
    {
        var source = db.InventoryBatches.AsNoTracking().Where(x => x.Id == id);
        var summary = await source.Select(BatchRow).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Không tìm thấy lô hàng.");
        summary = (await FlagAsync(source, OrderOversightRules.Batches(Now), [summary], x => x.Id, r => r.Id, ct))[0];
        var b = await source.Select(x => new
        {
            x.Description, x.RejectionReason, x.AgreedPricePerKg, x.VatAmount, x.InvoiceTotalAmount, x.SettlementRevision,
            x.SettlementDecisionReason, x.FactoryReceivedAt, x.FactoryDecidedAt, x.SettlementProposedAt, x.SettlementApprovedAt,
            x.DepotPaymentConfirmedAt, x.PaymentMethod, x.PaymentReference,
            Depot = new { x.Depot.Name, x.Depot.Address, Owner = x.Depot.Owner.FullName, x.Depot.Owner.Phone },
            Factory = x.TargetFactory != null
                ? new { x.TargetFactory.Name, x.TargetFactory.Address, Owner = x.TargetFactory.Owner.FullName, x.TargetFactory.Owner.Phone }
                : x.DirectOfferFactory != null
                    ? new { x.DirectOfferFactory.Name, x.DirectOfferFactory.Address, Owner = x.DirectOfferFactory.Owner.FullName, x.DirectOfferFactory.Owner.Phone }
                    : null
        }).SingleAsync(ct);
        var quality = await db.BatchQualityChecks.AsNoTracking().Where(x => x.BatchId == id)
            .Select(x => new
            {
                Dto = new AdminBatchQualityDto(x.IsAccepted, x.Grade, x.ActualWeightKg, x.PurityPercent, x.MoisturePercent,
                    x.ContaminationPercent, x.QualityNote, x.CreatedAt),
                HasProof = x.PaymentProofUrl != null && x.PaymentProofUrl != ""
            }).SingleOrDefaultAsync(ct);
        var job = await db.TransportJobs.AsNoTracking().Where(x => x.BatchId == id)
            .Select(x => new { x.Id, x.Status, x.CreatedAt, Driver = x.Driver == null ? null : new { x.Driver.FullName, x.Driver.Phone } }).SingleOrDefaultAsync(ct);
        var payment = await PaymentAsync("BATCH_ORDER", id, ct);

        var parties = new List<AdminPartyDto> { new("DEPOT", b.Depot.Name, b.Depot.Owner, b.Depot.Phone, b.Depot.Address) };
        if (b.Factory != null) parties.Add(new("FACTORY", b.Factory.Name, b.Factory.Owner, b.Factory.Phone, b.Factory.Address));
        if (job?.Driver != null) parties.Add(new("DRIVER", job.Driver.FullName, null, job.Driver.Phone, null));

        var timeline = new List<AdminTimelineEntryDto> { new(summary.CreatedAt, "CREATED", "Chủ kho tạo lô", b.Depot.Owner) };
        var workflow = await db.BatchWorkflowEvents.AsNoTracking().Where(x => x.BatchId == id).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new { x.CreatedAt, x.Action, x.ActorId, x.FromStatus, x.ToStatus, x.Note }).ToListAsync(ct);
        var actors = await NamesAsync(workflow.Select(x => (Guid?)x.ActorId), ct);
        timeline.AddRange(workflow.Select(x => new AdminTimelineEntryDto(x.CreatedAt, x.Action, WorkflowLabel(x.Action),
            Name(actors, x.ActorId), x.FromStatus, x.ToStatus, x.Note)));
        if (job != null)
        {
            timeline.Add(new(job.CreatedAt, "TRANSPORT_CREATED", "Tạo chuyến vận chuyển", null));
            timeline.AddRange(await DriverTimelineAsync(job.Id, ct));
        }
        timeline.AddRange(await ShippingTimelineAsync(id, ct));
        // Mốc cột trên lô: chỉ bổ sung khi nhật ký quy trình chưa có (dữ liệu cũ hoặc bước không ghi nhật ký).
        if (b.FactoryReceivedAt is { } received) timeline.Add(new(received, "FACTORY_RECEIVED", "Nhà máy xác nhận nhận hàng", b.Factory?.Owner));
        if (b.FactoryDecidedAt is { } decided && !workflow.Any(x => x.Action is "QC_ACCEPTED" or "QC_REJECTED"))
            timeline.Add(new(decided, "QC_DECIDED", "Nhà máy chốt kết quả KCS", b.Factory?.Owner, Note: b.RejectionReason));
        if (b.DepotPaymentConfirmedAt is { } confirmed && !workflow.Any(x => x.Action == "PAYMENT_CONFIRMED"))
            timeline.Add(new(confirmed, "PAYMENT_CONFIRMED", "Vựa xác nhận đã nhận tiền", b.Depot.Owner));
        AddCurrent(timeline, summary.UpdatedAt, summary.CreatedAt, summary.Status);

        return new(summary, parties, b.Description, b.RejectionReason, b.AgreedPricePerKg, b.VatAmount, b.InvoiceTotalAmount,
            b.SettlementRevision, b.SettlementDecisionReason, b.FactoryReceivedAt, b.FactoryDecidedAt, b.SettlementProposedAt,
            b.SettlementApprovedAt, b.DepotPaymentConfirmedAt, b.PaymentMethod, b.PaymentReference, quality?.HasProof ?? false,
            payment, quality?.Dto, job?.Id, job?.Status, Sort(timeline));
    }

    // ───────────────────────── Chuyến vận chuyển ─────────────────────────
    private IQueryable<TransportJob> TransportSource(AdminOrderQuery query)
    {
        var (from, to) = Range(query);
        var rows = db.TransportJobs.AsNoTracking().AsQueryable();
        if (from.HasValue) rows = rows.Where(x => x.CreatedAt >= from);
        if (to.HasValue) rows = rows.Where(x => x.CreatedAt < to);
        if (Pattern(query.Search) is { } p)
            rows = rows.Where(x => EF.Functions.ILike(x.Id.ToString(), p, "\\") || x.Batch.Code != null && EF.Functions.ILike(x.Batch.Code, p, "\\")
                || EF.Functions.ILike(x.Batch.Depot.Name, p, "\\") || x.Batch.TargetFactory != null && EF.Functions.ILike(x.Batch.TargetFactory.Name, p, "\\")
                || x.Driver != null && (EF.Functions.ILike(x.Driver.FullName, p, "\\") || x.Driver.Phone != null && EF.Functions.ILike(x.Driver.Phone, p, "\\")));
        return rows;
    }

    private Expression<Func<TransportJob, AdminTransportRowDto>> TransportRow() => x => new AdminTransportRowDto(
        x.Id, x.Status, x.CreatedAt, x.UpdatedAt, x.BatchId, x.Batch.Code, x.Batch.Status, x.Batch.MaterialType, x.Batch.DeclaredWeightKg,
        x.Batch.Depot.Name, x.Batch.TargetFactory != null ? x.Batch.TargetFactory.Name : null,
        x.Driver != null ? x.Driver.FullName : null, x.Batch.ShippingMethod,
        db.ExternalShipments.Where(s => s.BatchId == x.BatchId).OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id).Select(s => s.Status).FirstOrDefault());

    public Task<PagedResult<AdminTransportRowDto>> TransportAsync(AdminOrderQuery query, CancellationToken ct = default)
    {
        var rules = OrderOversightRules.Transport(db, Now);
        var rows = TransportSource(query);
        if (Status(query) is { } status) rows = rows.Where(x => x.Status == status);
        return PageAsync(rows, rules, query, x => x.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id), x => x.Id, TransportRow(), r => r.Id, ct);
    }

    public Task<AdminOrderSummaryDto> TransportSummaryAsync(AdminOrderQuery query, CancellationToken ct = default) =>
        SummaryAsync(TransportSource(query), OrderOversightRules.Transport(db, Now), x => x.Status, ct);

    public async Task<AdminTransportDetailDto> TransportDetailAsync(Guid id, CancellationToken ct = default)
    {
        var source = db.TransportJobs.AsNoTracking().Where(x => x.Id == id);
        var summary = await source.Select(TransportRow()).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Không tìm thấy chuyến vận chuyển.");
        summary = (await FlagAsync(source, OrderOversightRules.Transport(db, Now), [summary], x => x.Id, r => r.Id, ct))[0];
        var t = await source.Select(x => new
        {
            x.Batch.FactoryReceivedAt,
            HasPickup = x.CheckinDepotImageUrl != null && x.CheckinDepotImageUrl != "",
            HasDelivery = x.CheckoutFactoryImageUrl != null && x.CheckoutFactoryImageUrl != "",
            Depot = new { x.Batch.Depot.Name, x.Batch.Depot.Address, Owner = x.Batch.Depot.Owner.FullName, x.Batch.Depot.Owner.Phone },
            Factory = x.Batch.TargetFactory == null ? null
                : new { x.Batch.TargetFactory.Name, x.Batch.TargetFactory.Address, Owner = x.Batch.TargetFactory.Owner.FullName, x.Batch.TargetFactory.Owner.Phone },
            Driver = x.Driver == null ? null : new { x.Driver.FullName, x.Driver.Phone }
        }).SingleAsync(ct);
        var carrier = await db.ExternalShipments.AsNoTracking().Where(x => x.BatchId == summary.BatchId)
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new AdminCarrierDto(x.Provider, x.Status, x.ProviderOrderId, x.Amount, x.LastError, x.UpdatedAt)).FirstOrDefaultAsync(ct);

        var parties = new List<AdminPartyDto> { new("DEPOT", t.Depot.Name, t.Depot.Owner, t.Depot.Phone, t.Depot.Address) };
        if (t.Factory != null) parties.Add(new("FACTORY", t.Factory.Name, t.Factory.Owner, t.Factory.Phone, t.Factory.Address));
        if (t.Driver != null) parties.Add(new("DRIVER", t.Driver.FullName, null, t.Driver.Phone, null));

        var timeline = new List<AdminTimelineEntryDto> { new(summary.CreatedAt, "TRANSPORT_CREATED", "Tạo chuyến vận chuyển", null) };
        timeline.AddRange(await DriverTimelineAsync(id, ct));
        timeline.AddRange(await ShippingTimelineAsync(summary.BatchId, ct));
        if (t.FactoryReceivedAt is { } received) timeline.Add(new(received, "FACTORY_RECEIVED", "Nhà máy xác nhận nhận hàng", t.Factory?.Owner));
        AddCurrent(timeline, summary.UpdatedAt, summary.CreatedAt, summary.Status);

        return new(summary, parties, t.FactoryReceivedAt, t.HasPickup, t.HasDelivery, carrier, Sort(timeline));
    }

    // ───────────────────────── Phiên thanh lý V2 ─────────────────────────
    private IQueryable<LiquidationLot> LiquidationSource(AdminOrderQuery query)
    {
        var (from, to) = Range(query);
        var rows = db.LiquidationLots.AsNoTracking().Where(x => x.FormatVersion == 2);
        if (from.HasValue) rows = rows.Where(x => x.CreatedAt >= from);
        if (to.HasValue) rows = rows.Where(x => x.CreatedAt < to);
        if (Pattern(query.Search) is { } p)
            rows = rows.Where(x => EF.Functions.ILike(x.Id.ToString(), p, "\\") || EF.Functions.ILike(x.Title, p, "\\")
                || EF.Functions.ILike(x.PublicArea, p, "\\") || EF.Functions.ILike(x.Seller.FullName, p, "\\")
                || x.Seller.Phone != null && EF.Functions.ILike(x.Seller.Phone, p, "\\")
                || db.LiquidationAgreements.Any(a => a.LotId == x.Id && EF.Functions.ILike(a.Depot.Name, p, "\\")));
        return rows;
    }

    private Expression<Func<LiquidationLot, AdminLiquidationRowDto>> LiquidationRow() => x => new AdminLiquidationRowDto(
        x.Id, x.Title, x.Status, x.CreatedAt, x.Seller.FullName, x.PublicArea,
        db.LiquidationItems.Count(i => i.LotId == x.Id), x.BidCount,
        db.LiquidationAgreements.Count(a => a.LotId == x.Id),
        db.LiquidationAgreements.Count(a => a.LotId == x.Id && a.AbandonReportedAt != null && a.Resolution == null),
        db.LiquidationAgreements.Where(a => a.LotId == x.Id && a.Resolution != "CANCELLED").Sum(a => (decimal?)a.Amount) ?? 0,
        x.BiddingStart, x.BiddingEnd, x.CollectionDeadline);

    public Task<PagedResult<AdminLiquidationRowDto>> LiquidationsAsync(AdminOrderQuery query, CancellationToken ct = default)
    {
        var rules = OrderOversightRules.Liquidations(db, Now);
        var rows = LiquidationSource(query);
        if (Status(query) is { } status) rows = rows.Where(x => x.Status == status);
        return PageAsync(rows, rules, query, x => x.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id), x => x.Id, LiquidationRow(), r => r.Id, ct);
    }

    public Task<AdminOrderSummaryDto> LiquidationSummaryAsync(AdminOrderQuery query, CancellationToken ct = default) =>
        SummaryAsync(LiquidationSource(query), OrderOversightRules.Liquidations(db, Now), x => x.Status, ct);

    public async Task<AdminLiquidationDetailDto> LiquidationAsync(Guid id, CancellationToken ct = default)
    {
        var source = db.LiquidationLots.AsNoTracking().Where(x => x.Id == id && x.FormatVersion == 2);
        var summary = await source.Select(LiquidationRow()).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Không tìm thấy phiên thanh lý.");
        summary = (await FlagAsync(source, OrderOversightRules.Liquidations(db, Now), [summary], x => x.Id, r => r.Id, ct))[0];
        var lot = await source.Select(x => new
        {
            x.CancelReason, x.SurveyStart, x.SurveyEnd, x.ClosedAt, x.ExtensionCount, x.Address,
            SellerName = x.Seller.FullName, SellerPhone = x.Seller.Phone
        }).SingleAsync(ct);
        var items = await db.LiquidationItems.AsNoTracking().Where(x => x.LotId == id).OrderBy(x => x.Position)
            .Select(x => new AdminLiquidationItemDto(x.Id, x.Name, x.Unit, x.Quantity, x.StartingUnitPrice, x.HighestUnitPrice, x.BidCount, x.Status))
            .ToListAsync(ct);
        var agreements = await db.LiquidationAgreements.AsNoTracking().Where(x => x.LotId == id).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new { A = x, Depot = x.Depot.Name }).ToListAsync(ct);
        var agreementIds = agreements.Select(x => x.A.Id).ToList();
        var handovers = await db.LiquidationHandovers.AsNoTracking().Where(x => agreementIds.Contains(x.AgreementId))
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(ct);
        var people = await ContactsAsync(agreements.Select(x => x.A.BuyerId), ct);

        var parties = new List<AdminPartyDto> { new("SELLER", lot.SellerName, null, lot.SellerPhone, lot.Address) };
        var timeline = new List<AdminTimelineEntryDto> { new(summary.CreatedAt, "CREATED", "Người bán đăng phiên", lot.SellerName) };
        var now = Now;
        if (summary.BiddingStart <= now && summary.Status != "CANCELLED")
            timeline.Add(new(summary.BiddingStart, "BIDDING_START", "Mở trả giá", null));
        if (lot.ClosedAt is { } closed)
            timeline.Add(new(closed, "CLOSED", summary.Status == "NO_SALE" ? "Đóng phiên, không có kho thắng" : "Đóng phiên, chốt kho thắng", null));

        var agreementRows = new List<AdminLiquidationAgreementDto>();
        foreach (var row in agreements)
        {
            var a = row.A;
            var buyer = people.GetValueOrDefault(a.BuyerId);
            var buyerName = buyer?.Name ?? "Chủ kho";
            agreementRows.Add(new(a.Id, row.Depot, buyerName, buyer?.Phone, a.Amount, LiquidationV2Service.Stage(a), a.CreatedAt,
                a.PaymentReportedAt, a.PaymentConfirmedAt, a.SellerHandedOverAt, a.OwnerCollectedAt, a.AbandonReportedAt, a.Resolution,
                string.IsNullOrEmpty(a.EsignEnvelopeId) ? null : a.EsignStatus));
            void Add(DateTime? at, string code, string label, string? actor, string? note = null)
            {
                if (at.HasValue) timeline.Add(new(at.Value, code, $"{label} ({row.Depot})", actor, Note: note));
            }
            Add(a.CreatedAt, "AGREEMENT", "Lập thỏa thuận với kho thắng", null);
            Add(a.EsignCompletedAt, "ESIGN_COMPLETED", "Hai bên ký xong hợp đồng điện tử", null);
            Add(a.PaymentReportedAt, "PAYMENT_REPORTED", "Kho báo đã thanh toán", buyerName);
            Add(a.PaymentConfirmedAt, "PAYMENT_CONFIRMED", "Người bán xác nhận đã nhận tiền", lot.SellerName);
            Add(a.SellerHandedOverAt, "SELLER_HANDED_OVER", "Người bán xác nhận đã bàn giao", lot.SellerName);
            Add(a.OwnerCollectedAt, "OWNER_COLLECTED", "Kho xác nhận đã nhận hàng", buyerName);
            Add(a.AbandonReportedAt, "ABANDON_REPORTED", "Có báo bỏ mua", a.AbandonReportedBy == a.BuyerId ? buyerName : lot.SellerName, a.AbandonReason);
            Add(a.ResolvedAt, "ABANDON_RESOLVED", a.Resolution == "CANCELLED" ? "Admin hủy thỏa thuận" : "Admin cho tiếp tục thực hiện", "Admin", a.ResolutionNote);
            foreach (var h in handovers.Where(x => x.AgreementId == a.Id))
            {
                Add(h.CreatedAt, "QUANTITY_PROPOSED", $"Đề xuất lượng bàn giao lần {h.Revision}", buyerName, h.Note);
                Add(h.DecidedAt, "QUANTITY_" + h.Status,
                    h.Status == "CONFIRMED" ? $"Người bán đồng ý lượng bàn giao lần {h.Revision}" : $"Người bán phản hồi lượng bàn giao lần {h.Revision}",
                    lot.SellerName, h.DecisionNote);
            }
            if (parties.All(x => x.Name != row.Depot)) parties.Add(new("DEPOT", row.Depot, buyerName, buyer?.Phone, null));
        }

        return new(summary, parties, lot.CancelReason, lot.SurveyStart, lot.SurveyEnd, lot.ClosedAt, lot.ExtensionCount, items, agreementRows, Sort(timeline));
    }

    // ───────────────────────── Dùng chung ─────────────────────────
    private static (DateTime? From, DateTime? To) Range(AdminOrderQuery query)
    {
        if (query.From is { Year: < 2000 or > 2100 } || query.To is { Year: < 2000 or > 2100 })
            throw new ArgumentException("Khoảng ngày không hợp lệ.");
        if (query.From > query.To) throw new ArgumentException("Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.");
        // Ranh giới ngày Việt Nam đổi sang UTC; ngày kết thúc tính trọn ngày.
        static DateTime Start(DateOnly d) => DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc);
        return (query.From is { } f ? Start(f) : null, query.To is { } t ? Start(t.AddDays(1)) : null);
    }

    private static string? Pattern(string? search)
    {
        var text = search?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > 100) throw new ArgumentException("Từ khóa tìm kiếm tối đa 100 ký tự.");
        // Cho phép dán mã dạng "#1A2B3C4D" như trong thông báo.
        if (text.Length > 1 && text[0] == '#') text = text[1..];
        return "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }

    private static string? Status(AdminOrderQuery query)
    {
        var status = query.Status?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(status)) return null;
        if (status.Length > 50) throw new ArgumentException("Trạng thái lọc không hợp lệ.");
        return status;
    }

    private static async Task<PagedResult<TRow>> PageAsync<T, TRow>(IQueryable<T> rows, IReadOnlyList<StuckRule<T>> rules, AdminOrderQuery query,
        Func<IQueryable<T>, IOrderedQueryable<T>> order, Expression<Func<T, Guid>> key, Expression<Func<T, TRow>> project,
        Func<TRow, Guid> rowKey, CancellationToken ct) where T : class where TRow : AdminOrderRowDto
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100) throw new ArgumentException("Phân trang không hợp lệ (pageSize từ 1 đến 100).");
        if (query.StuckOnly) rows = rows.Where(OrderOversightRules.Any(rules));
        var total = await rows.CountAsync(ct);
        var offset = (long)(query.Page - 1) * query.PageSize;
        var items = offset >= total ? [] : await order(rows).Skip((int)offset).Take(query.PageSize).Select(project).ToListAsync(ct);
        return new() { Page = query.Page, PageSize = query.PageSize, TotalCount = total, Items = await FlagAsync(rows, rules, items, key, rowKey, ct) };
    }

    // Gắn cờ cho đúng các dòng của trang bằng một truy vấn CASE WHEN trong database.
    private static async Task<List<TRow>> FlagAsync<T, TRow>(IQueryable<T> rows, IReadOnlyList<StuckRule<T>> rules, List<TRow> items,
        Expression<Func<T, Guid>> key, Func<TRow, Guid> rowKey, CancellationToken ct) where T : class where TRow : AdminOrderRowDto
    {
        if (items.Count == 0) return items;
        var ids = items.Select(rowKey).ToList();
        var hits = await rows.Where(x => ids.Contains(EF.Property<Guid>(x, "Id")))
            .Select(OrderOversightRules.FirstMatch(rules, key)).ToDictionaryAsync(x => x.Id, x => x.Rule, ct);
        return items.Select(item => hits.TryGetValue(rowKey(item), out var index) && index >= 0
            ? (TRow)(item with { StuckCode = rules[index].Code, StuckReason = rules[index].Reason })
            : item).ToList();
    }

    private static async Task<AdminOrderSummaryDto> SummaryAsync<T>(IQueryable<T> rows, IReadOnlyList<StuckRule<T>> rules,
        Expression<Func<T, string>> status, CancellationToken ct) where T : class
    {
        var counts = await rows.GroupBy(status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var stuck = await rows.CountAsync(OrderOversightRules.Any(rules), ct);
        return new(counts.Sum(x => x.Count), stuck,
            counts.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new AdminStatusCountDto(x.Key, x.Count)).ToList());
    }

    private Task<AdminRecordedPaymentDto?> PaymentAsync(string sourceType, Guid id, CancellationToken ct) =>
        db.PlatformTransactions.AsNoTracking().Where(x => x.SourceType == sourceType && x.SourceId == id)
            .Select(x => new AdminRecordedPaymentDto(x.TransactionAmount, x.CreatedAt)).FirstOrDefaultAsync(ct);

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.Users.AsNoTracking().Where(x => list.Contains(x.Id)).Select(x => new { x.Id, x.FullName })
            .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
    }

    private sealed record Contact(string Name, string? Phone);

    private async Task<Dictionary<Guid, Contact>> ContactsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return (await db.Users.AsNoTracking().Where(x => list.Contains(x.Id)).Select(x => new { x.Id, x.FullName, x.Phone }).ToListAsync(ct))
            .ToDictionary(x => x.Id, x => new Contact(x.FullName, x.Phone));
    }

    private static string? Name(Dictionary<Guid, string> names, Guid? id) => id.HasValue ? names.GetValueOrDefault(id.Value) : null;

    private async Task<List<AdminTimelineEntryDto>> DriverTimelineAsync(Guid jobId, CancellationToken ct)
    {
        var events = await db.DriverDeliveryEvents.AsNoTracking().Where(x => x.JobId == jobId).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new { x.CreatedAt, x.Action, x.Reason, Name = x.Driver.FullName, HasImage = x.ImageUrl != null }).ToListAsync(ct);
        return events.Select(x => new AdminTimelineEntryDto(x.CreatedAt, "DRIVER_" + x.Action.ToUpperInvariant(), x.Action switch
        {
            "checkin" => "Tài xế lấy hàng tại kho",
            "start" => "Tài xế khởi hành",
            "checkout" => "Tài xế báo đã giao hàng",
            "cancel" => "Tài xế trả chuyến",
            "reject" => "Tài xế từ chối chuyến",
            "incident" => "Tài xế báo sự cố",
            _ => x.Action
        }, x.Name, Note: x.Reason, HasImage: x.HasImage)).ToList();
    }

    private async Task<List<AdminTimelineEntryDto>> ShippingTimelineAsync(Guid batchId, CancellationToken ct)
    {
        var events = await db.ShippingEvents.AsNoTracking()
            .Join(db.ExternalShipments.Where(s => s.BatchId == batchId), e => e.ShipmentId, s => s.Id, (e, s) => new { e.Id, e.CreatedAt, e.Status, e.Source, s.Provider })
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(ct);
        return events.Select(x => new AdminTimelineEntryDto(x.CreatedAt, "CARRIER_" + x.Status, x.Status switch
        {
            "BOOKING" => "Gửi yêu cầu đặt xe thuê ngoài",
            "ASSIGNING_DRIVER" => "Nhà vận chuyển đang tìm tài xế",
            "ON_GOING" => "Xe thuê ngoài đang đến lấy hàng",
            "PICKED_UP" => "Xe thuê ngoài đã lấy hàng",
            "COMPLETED" => "Xe thuê ngoài báo giao xong",
            "CANCEL_REQUESTED" => "Yêu cầu hủy vận đơn",
            "CANCELED" => "Vận đơn đã hủy",
            "REJECTED" => "Nhà vận chuyển từ chối",
            "EXPIRED" => "Vận đơn hết hạn",
            "UNKNOWN" => "Chưa rõ kết quả đặt xe",
            _ => x.Status
        }, x.Provider, Note: $"Nguồn cập nhật: {x.Source}")).ToList();
    }

    private static string WorkflowLabel(string action) => action switch
    {
        "QC_ACCEPTED" => "Nhà máy chốt đạt KCS",
        "QC_REJECTED" => "Nhà máy chốt không đạt KCS",
        "QC_RESOLUTION" => "Nhà máy chọn thương lượng lại",
        "PRICE_PROPOSED" => "Nhà máy đề xuất giá",
        "PRICE_ACCEPTED" => "Vựa đồng ý giá",
        "PRICE_DISPUTED" => "Vựa yêu cầu điều chỉnh giá",
        "PAYMENT_REPORTED" => "Nhà máy báo đã thanh toán",
        "PAYMENT_CONFIRMED" => "Vựa xác nhận đã nhận tiền",
        "RETURN_HANDED_OVER" => "Nhà máy bàn giao trả hàng",
        "RETURN_RECEIVED" => "Vựa nhận đủ hàng trả",
        _ => action
    };

    // Nhiều bước (ví dụ người bán xác nhận) không có bảng sự kiện; ghi rõ đây là lần cập nhật cuối của bản ghi.
    private static void AddCurrent(List<AdminTimelineEntryDto> timeline, DateTime updatedAt, DateTime createdAt, string status)
    {
        if (updatedAt > createdAt) timeline.Add(new(updatedAt, "LAST_UPDATE", "Cập nhật gần nhất của bản ghi", null, ToStatus: status));
    }

    private static List<AdminTimelineEntryDto> Sort(List<AdminTimelineEntryDto> timeline) =>
        timeline.OrderBy(x => x.At).ThenBy(x => x.Code == "LAST_UPDATE").ToList();
}
