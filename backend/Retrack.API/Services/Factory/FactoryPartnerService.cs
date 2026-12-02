using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Retrack.API.Data;
using Retrack.API.DTOs.Factory;
using Retrack.API.Models;
using Retrack.API.Models.Enums;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Shared;
using Retrack.API.Repositories;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.Services.ESign;

namespace Retrack.API.Services.Factory;

public class FactoryPartnerService(AppDbContext db, IFactoryPartnershipReadRepository? reads = null,
    IFactoryPartnershipRepository? partners = null, IFactoryUnitOfWork? work = null, IDocuSignClient? docusign = null)
    : FactoryServiceBase(db, unitOfWork: work), IFactoryPartnerService
{
    // Đã cấu hình DocuSign thì nhà máy ký trên DocuSign (cùng chủ vựa) chứ không ký bằng ô xác nhận lúc gửi đề nghị.
    private bool EsignOn => docusign?.IsConfigured == true;
    private readonly IFactoryPartnershipReadRepository partnerReads = reads ?? new FactoryPartnershipReadRepository(db);
    private readonly IFactoryPartnershipRepository partnerWrites = partners ?? new FactoryPartnershipRepository(db);
    public async Task<ServiceResult<PageResponse<PartnerResponse>>> ListAsync(Guid userId, PageQuery query, CancellationToken ct)
    {
        var factory = await CurrentFactory(userId, ct);
        var page = await partnerReads.ListAsync(factory.Id, query, ct);
        return ServiceResult<PageResponse<PartnerResponse>>.Success(data: new PageResponse<PartnerResponse>
        {
            Items = page.Items.ToList(),
            TotalCount = page.TotalCount,
            Page = query.Page,
            PageSize = query.PageSize,
            TotalPages = (int)Math.Ceiling((double)page.TotalCount / query.PageSize)
        });
    }
    public async Task<ServiceResult<PartnerStatusResponse>> UpdateStatusAsync(Guid userId, Guid depotId, PartnerStatusRequest request, CancellationToken ct)
    {
        var status = request.Status.ToString();
        if (status is not ("APPROVED" or "DECLINED" or "BLOCKED" or "UNBLOCKED"))
            return ServiceResult<PartnerStatusResponse>.Invalid("Chọn hợp tác, không hợp tác, chặn hoặc bỏ chặn.");
        if (status == "APPROVED")
            return ServiceResult<PartnerStatusResponse>.Invalid("Hãy lập hợp đồng điện tử để chủ vựa cùng xác nhận hợp tác.");
        var factory = await CurrentFactory(userId, ct);
        await using var tx = await Work.BeginAsync(ct);
        var partner = await partnerWrites.LockAsync(factory.Id, depotId, ct);
        if (partner is null) return ServiceResult<PartnerStatusResponse>.NotFound("Không tìm thấy đối tác.");
        var previous = (partner.Status, partner.BlockedByFactory, partner.BlockedByDepot);
        if (status is "APPROVED" or "DECLINED")
        {
            if (partner.IsBlocked) return ServiceResult<PartnerStatusResponse>.Conflict("Quan hệ đang bị chặn; quyết định hợp tác không được mở chặn.");
            if (status == "DECLINED" && partner.ContractStatus == "ACTIVE" && (!partner.ContractExpiresAt.HasValue || partner.ContractExpiresAt > DateTime.UtcNow))
                return ServiceResult<PartnerStatusResponse>.Conflict("Hợp đồng đang có hiệu lực; không thể đổi sang không hợp tác mà chưa thanh lý hợp đồng.");
            var inspected = await partnerWrites.HasInspectedBatchAsync(factory.Id, depotId, ct);
            if (!inspected) return ServiceResult<PartnerStatusResponse>.Conflict("Cần hoàn tất kiểm tra chất lượng ít nhất một lô trước khi quyết định hợp tác.");
            partner.Status = status;
        }
        else partner.BlockedByFactory = status == "BLOCKED";
        partner.UpdatedAt = DateTime.UtcNow;
        if (previous != (partner.Status, partner.BlockedByFactory, partner.BlockedByDepot))
            await NotifyDepotAsync(depotId, "Nhà máy cập nhật quan hệ hợp tác", $"{factory.Name}: {(status == "APPROVED" ? "đồng ý hợp tác" : status == "DECLINED" ? "chưa đồng ý hợp tác, lô sau cần duyệt lại" : status == "BLOCKED" ? "đã chặn giao dịch mới" : "đã bỏ phần chặn của nhà máy")}. Xem trạng thái quan hệ hiện tại trước khi gửi lô.", targetType: "PARTNERS", ct: ct);
        await Work.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<PartnerStatusResponse>.Success(data: new PartnerStatusResponse
        {
            Id = partner.Id, DepotId = partner.DepotId, Status = partner.EffectiveStatus,
            ContractCode = partner.ContractCode, ContractStatus = partner.ContractStatus
        });
    }

    public async Task<ServiceResult<PartnerStatusResponse>> ProposeContractAsync(Guid userId, Guid depotId, PartnershipContractRequest request, CancellationToken ct)
    {
        if (!EsignOn && !request.ConfirmElectronicSignature)
            return ServiceResult<PartnerStatusResponse>.Invalid("Cần xác nhận ký điện tử trước khi gửi hợp đồng.");
        var terms = request.Terms.Trim();
        if (terms.Length is < 50 or > 10000)
            return ServiceResult<PartnerStatusResponse>.Invalid("Nội dung hợp đồng phải từ 50 đến 10.000 ký tự.");
        if (request.ValidMonths is < 1 or > 120)
            return ServiceResult<PartnerStatusResponse>.Invalid("Thời hạn hợp đồng phải từ 1 đến 120 tháng.");
        var factory = await CurrentFactory(userId, ct);
        await using var tx = await Work.BeginAsync(ct);
        if (factory.VerificationStatus is not (null or "APPROVED"))
            return ServiceResult<PartnerStatusResponse>.Conflict("Hồ sơ nhà máy chưa được Admin RETRACK xác minh; chưa thể đề nghị hợp đồng.");
        var partner = await partnerWrites.LockAsync(factory.Id, depotId, ct);
        if (partner is null) return ServiceResult<PartnerStatusResponse>.NotFound("Không tìm thấy quan hệ với vựa.");
        if (partner.IsBlocked) return ServiceResult<PartnerStatusResponse>.Conflict("Quan hệ đang bị chặn; chưa thể lập hợp đồng.");
        var inspected = await partnerWrites.HasInspectedBatchAsync(factory.Id, depotId, ct);
        if (!inspected) return ServiceResult<PartnerStatusResponse>.Conflict("Cần hoàn tất kiểm tra chất lượng ít nhất một lô trước khi đề nghị hợp đồng.");
        var now = DateTime.UtcNow;
        if (partner.ContractStatus == "ACTIVE" && (!partner.ContractExpiresAt.HasValue || partner.ContractExpiresAt > now))
            return ServiceResult<PartnerStatusResponse>.Conflict("Hợp đồng đang có hiệu lực; không thể ghi đè nội dung đã ký.");
        if (partner.ContractVersion > 0)
            partnerWrites.AddAudit(new AuditLog { UserId = userId, Action = "RENEW_CONTRACT", EntityName = "FactoryDepotPartnership", EntityId = partner.Id,
                OldData = JsonSerializer.Serialize(new { partner.ContractCode, partner.ContractVersion, partner.ContractTerms, partner.ContractTermsHash,
                    partner.ContractStatus, partner.ContractEffectiveAt, partner.ContractExpiresAt, partner.FactorySignedBy, partner.FactorySignedAt,
                    partner.DepotSignedBy, partner.DepotSignedAt, partner.TerminationStatus, partner.TerminationReason, partner.TerminatedAt,
                    partner.EsignEnvelopeId, partner.EsignTermsHash, partner.EsignStatus, partner.EsignSentAt, partner.EsignCompletedAt }),
                NewData = JsonSerializer.Serialize(new { ContractVersion = partner.ContractVersion + 1, Terms = terms, request.ValidMonths }) });
        var version = partner.ContractVersion + 1;
        // Envelope của lần đề nghị trước chưa ký xong sẽ bị hủy sau khi lưu (mã envelope cũ vẫn còn trong nhật ký RENEW_CONTRACT).
        var staleEnvelope = PartnershipEsignRules.IsOpenEnvelope(partner) ? partner.EsignEnvelopeId : null;
        partner.ContractCode ??= $"HDHT-{now:yyyy}-{partner.Id.ToString("N")[..8].ToUpperInvariant()}";
        partner.ContractVersion = version;
        // Không tái dùng chữ ký/envelope của lần hợp tác trước, kể cả điều khoản không đổi.
        partner.EsignEnvelopeId = null;
        partner.EsignTermsHash = null;
        partner.EsignStatus = null;
        partner.EsignSentAt = null;
        partner.EsignCompletedAt = null;
        partner.ContractTerms = terms;
        partner.ContractTermsHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(terms))).ToLowerInvariant();
        partner.ContractStatus = "PENDING_DEPOT";
        partner.FactorySignedBy = EsignOn ? null : userId;
        partner.FactorySignedAt = EsignOn ? null : now;
        partner.DepotSignedBy = null;
        partner.DepotSignedAt = null;
        partner.ContractEffectiveAt = null;
        partner.ContractExpiresAt = now.AddMonths(request.ValidMonths);
        partner.TerminationStatus = null;
        partner.TerminationRequestedBy = null;
        partner.TerminationRequestedAt = null;
        partner.TerminationReason = null;
        partner.TerminatedAt = null;
        partner.Status = "PENDING";
        partner.UpdatedAt = now;
        await NotifyDepotAsync(depotId, "Nhà máy đã gửi hợp đồng điện tử",
            EsignOn
                ? $"{factory.Name} đã gửi đề nghị hợp đồng {partner.ContractCode}. Mở Nhà máy đối tác để xem và ký trên DocuSign; hợp đồng có hiệu lực khi hai bên ký xong."
                : $"{factory.Name} đã ký hợp đồng {partner.ContractCode} và gửi chủ vựa xem xét. Mở Nhà máy đối tác để phản hồi.",
            targetType: "PARTNERS", ct: ct);
        await Work.SaveAsync(ct);
        await tx.CommitAsync(ct);
        if (staleEnvelope != null && docusign is { IsConfigured: true })
            await docusign.VoidEnvelopeAsync(staleEnvelope, "Nhà máy đã cập nhật và gửi lại đề nghị hợp đồng", ct);
        return ServiceResult<PartnerStatusResponse>.Success(data: new PartnerStatusResponse
        {
            Id = partner.Id, DepotId = partner.DepotId, Status = partner.EffectiveStatus,
            ContractCode = partner.ContractCode, ContractStatus = partner.ContractStatus
        }, message: EsignOn
            ? "Đã gửi đề nghị hợp đồng. Hai bên ký trên DocuSign để hợp đồng có hiệu lực."
            : "Đã ký và gửi hợp đồng điện tử cho chủ vựa xác nhận.");
    }

    public async Task<ServiceResult<PartnerStatusResponse>> RequestTerminationAsync(Guid userId, Guid depotId, ContractTerminationRequest request, CancellationToken ct)
    {
        var reason = request.Reason.Trim();
        if (reason.Length is < 10 or > 2000)
            return ServiceResult<PartnerStatusResponse>.Invalid("Lý do chấm dứt phải từ 10 đến 2.000 ký tự.");
        var factory = await CurrentFactory(userId, ct);
        await using var tx = await Work.BeginAsync(ct);
        var partner = await partnerWrites.LockAsync(factory.Id, depotId, ct);
        if (partner is null) return ServiceResult<PartnerStatusResponse>.NotFound("Không tìm thấy quan hệ với vựa.");
        if (partner.ContractStatus != "ACTIVE") return ServiceResult<PartnerStatusResponse>.Conflict("Chỉ hợp đồng đang hiệu lực mới được đề nghị chấm dứt.");
        if (partner.TerminationStatus is "PENDING_DEPOT" or "PENDING_FACTORY")
            return ServiceResult<PartnerStatusResponse>.Conflict("Hợp đồng đã có đề nghị chấm dứt đang chờ xử lý.");
        if (await partnerWrites.HasOpenOrdersAsync(factory.Id, depotId, ct))
            return ServiceResult<PartnerStatusResponse>.Conflict("Cần hoàn tất các lô đang giao, KCS hoặc chờ quyết toán trước khi chấm dứt hợp đồng.");
        partner.TerminationStatus = "PENDING_DEPOT";
        partner.TerminationRequestedBy = userId;
        partner.TerminationRequestedAt = DateTime.UtcNow;
        partner.TerminationReason = reason;
        partner.TerminatedAt = null;
        partner.UpdatedAt = DateTime.UtcNow;
        await NotifyDepotAsync(depotId, "Nhà máy đề nghị chấm dứt hợp đồng",
            $"Hợp đồng {partner.ContractCode ?? partner.Id.ToString()} có đề nghị chấm dứt từ nhà máy. Mở Nhà máy đối tác để xem lý do và phản hồi.",
            targetType: "PARTNERS", ct: ct);
        await Work.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<PartnerStatusResponse>.Success(data: StatusView(partner), message: "Đã gửi đề nghị chấm dứt cho chủ vựa xác nhận.");
    }

    public async Task<ServiceResult<PartnerStatusResponse>> DecideTerminationAsync(Guid userId, Guid depotId, ContractTerminationDecisionRequest request, CancellationToken ct)
    {
        var decision = request.Decision.Trim().ToUpperInvariant();
        if (decision is not ("ACCEPT" or "REJECT")) return ServiceResult<PartnerStatusResponse>.Invalid("Quyết định chỉ nhận ACCEPT hoặc REJECT.");
        var factory = await CurrentFactory(userId, ct);
        await using var tx = await Work.BeginAsync(ct);
        var partner = await partnerWrites.LockAsync(factory.Id, depotId, ct);
        if (partner is null) return ServiceResult<PartnerStatusResponse>.NotFound("Không tìm thấy quan hệ với vựa.");
        if (partner.TerminationStatus != "PENDING_FACTORY") return ServiceResult<PartnerStatusResponse>.Conflict("Không có đề nghị chấm dứt từ chủ vựa đang chờ nhà máy xử lý.");
        if (decision == "ACCEPT" && await partnerWrites.HasOpenOrdersAsync(factory.Id, depotId, ct))
            return ServiceResult<PartnerStatusResponse>.Conflict("Cần hoàn tất các lô đang xử lý trước khi chấp thuận chấm dứt.");
        ApplyTerminationDecision(partner, decision);
        await NotifyDepotAsync(depotId,
            decision == "ACCEPT" ? "Nhà máy đã chấp thuận chấm dứt hợp đồng" : "Nhà máy đã từ chối chấm dứt hợp đồng",
            $"Hợp đồng {partner.ContractCode ?? partner.Id.ToString()} đã được nhà máy {(decision == "ACCEPT" ? "chấp thuận chấm dứt" : "từ chối đề nghị chấm dứt")}. Mở Nhà máy đối tác để xem chi tiết.",
            targetType: "PARTNERS", ct: ct);
        await Work.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<PartnerStatusResponse>.Success(data: StatusView(partner), message: decision == "ACCEPT" ? "Hợp đồng đã chấm dứt." : "Đã từ chối đề nghị chấm dứt.");
    }

    private static void ApplyTerminationDecision(FactoryDepotPartnership partner, string decision)
    {
        if (decision == "ACCEPT")
        {
            partner.TerminationStatus = "TERMINATED";
            partner.TerminatedAt = DateTime.UtcNow;
            partner.ContractStatus = "TERMINATED";
            partner.Status = "DECLINED";
        }
        else partner.TerminationStatus = "REJECTED";
        partner.UpdatedAt = DateTime.UtcNow;
    }

    private static PartnerStatusResponse StatusView(FactoryDepotPartnership partner) => new()
    {
        Id = partner.Id, DepotId = partner.DepotId, Status = partner.EffectiveStatus,
        ContractCode = partner.ContractCode, ContractStatus = partner.ContractStatus,
        TerminationStatus = partner.TerminationStatus
    };

    public async Task<ServiceResult<PartnerRatingResponse>> RateAsync(Guid userId, Guid orderId, RatingRequest request, CancellationToken ct)
    {
        if (request.BlockPartner) return ServiceResult<PartnerRatingResponse>.Invalid("Dùng chức năng chặn đối tác riêng để xác nhận thao tác.");
        if (request.PartnershipStatus == PartnershipStatus.APPROVED)
            return ServiceResult<PartnerRatingResponse>.Invalid("Đánh giá đã tách khỏi ký hợp đồng; hãy lập hợp đồng trong mục Vựa đối tác.");
        if (request.PartnershipStatus is not null and not PartnershipStatus.DECLINED)
            return ServiceResult<PartnerRatingResponse>.Invalid("Quyết định tại đây chỉ nhận DECLINED; hợp tác cần hợp đồng hai bên.");
        var factory = await CurrentFactory(userId, ct);
        await using var tx = await Work.BeginAsync(ct);
        var batch = await partnerWrites.FindOwnedBatchAsync(factory.Id, orderId, ct);
        if (batch is null) return ServiceResult<PartnerRatingResponse>.NotFound("Không tìm thấy đơn hàng.");
        if (batch.Status != "PAID") return ServiceResult<PartnerRatingResponse>.Conflict("Chỉ đánh giá sau khi vựa xác nhận đã nhận tiền.");
        var review = await partnerWrites.FindReviewAsync(factory.Id, batch.Id, ct);
        if (review is null)
        {
            review = new FactoryDepotReview { BatchId = batch.Id, FactoryId = factory.Id, DepotId = batch.DepotId };
            partnerWrites.AddReview(review);
        }
        review.Rating = request.Rating;
        review.Comment = request.Comment?.Trim();
        var partner = await partnerWrites.FindAsync(factory.Id, batch.DepotId, ct);
        var previousStatus = partner?.Status;
        if (request.PartnershipStatus is not null)
        {
            if (partner is null)
                return ServiceResult<PartnerRatingResponse>.NotFound("Không tìm thấy quan hệ hợp tác với vựa.");
            if (partner.IsBlocked)
                return ServiceResult<PartnerRatingResponse>.Conflict("Quan hệ đang bị chặn; hãy xử lý trạng thái chặn trước.");
            partner.Status = request.PartnershipStatus.Value.ToString();
            partner.UpdatedAt = DateTime.UtcNow;
            if (previousStatus != partner.Status)
                await NotifyDepotAsync(batch.DepotId, "Nhà máy cập nhật quan hệ hợp tác", $"{factory.Name} đã cập nhật quyết định hợp tác sau đánh giá lô. Xem thông tin đối tác trước khi gửi lô tiếp theo.", targetType: "PARTNERS", ct: ct);
        }
        await Work.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<PartnerRatingResponse>.Success(data: new PartnerRatingResponse
        {
            Id = review.Id,
            Rating = review.Rating,
            Comment = review.Comment,
            PartnershipStatus = request.PartnershipStatus?.ToString()
        }, message: request.PartnershipStatus is null
            ? "Đã lưu đánh giá đối tác."
            : "Đã lưu đánh giá và quyết định hợp tác.");
    }
}
