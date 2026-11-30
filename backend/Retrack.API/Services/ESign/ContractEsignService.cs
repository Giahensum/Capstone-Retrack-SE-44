using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.Models;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Interfaces;

namespace Retrack.API.Services.ESign;

/// <param name="Configured">Máy chủ đã có khóa DocuSign chưa.</param>
/// <param name="State">NOT_STARTED, SENT, FACTORY_SIGNED, DEPOT_SIGNED, COMPLETED, DECLINED hoặc VOIDED.</param>
/// <param name="Role">FACTORY hoặc DEPOT: bên của người đang gọi.</param>
/// <param name="LegacyAllowed">true khi hợp đồng không cần ký DocuSign (chưa cấu hình, hoặc hợp đồng đã được xử lý trước khi bật ký điện tử).</param>
/// <param name="Required">true khi máy chủ đang chặn kích hoạt hợp đồng cho tới khi hai bên ký xong trên DocuSign.</param>
/// <param name="CanSign">Đề nghị hợp đồng còn hiệu lực để phát hành/ký.</param>
/// <param name="BlockedReason">Lý do chưa ký được (để giao diện hiển thị), null khi ký được hoặc đã ký xong.</param>
public sealed record EsignStatusDto(bool Configured, string State, string Role, bool MySideSigned, bool FactorySigned, bool DepotSigned,
    string ContractStatus, string? ContractCode, DateTime? SentAt, DateTime? CompletedAt,
    bool LegacyAllowed = false, bool Required = false, bool CanSign = false, string? BlockedReason = null);

public sealed record EsignSigningUrlDto(string Url);

/// <summary>Người gọi: chủ nhà máy hoặc chủ kho (vai trò lấy từ JWT, không lấy từ body). Chủ kho có thể gửi kèm kho đang chọn.</summary>
public sealed record ContractEsignActor(Guid UserId, bool IsFactory, Guid? DepotId = null);

public interface IContractEsignService
{
    Task<EsignStatusDto> GetStatusAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct);
    /// <summary>Tạo envelope nếu chưa có rồi trả địa chỉ trang ký nhúng của bên người gọi.</summary>
    Task<EsignSigningUrlDto> CreateSigningUrlAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct);
    /// <summary>Đọc lại trạng thái từ DocuSign và cập nhật hợp đồng (ký đủ thì hợp đồng có hiệu lực).</summary>
    Task<EsignStatusDto> RefreshAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct);
    Task<(byte[] Content, string FileName)> DownloadAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct);
    /// <summary>DocuSign báo có thay đổi. Chỉ dùng mã envelope trong nội dung để tra cứu; trạng thái luôn được đọc lại từ DocuSign.</summary>
    Task HandleWebhookAsync(string rawBody, CancellationToken ct);
}

/// <summary>Luật chặn dùng chung giữa luồng hợp tác (chủ vựa chấp thuận) và dịch vụ ký, để giao diện và máy chủ luôn khớp.</summary>
public static class PartnershipEsignRules
{
    public const string Completed = "COMPLETED";
    /// <summary>Phiên bản mẫu hợp đồng hợp tác; đổi khi sửa bố cục/điều khoản cố định để envelope chưa ký được phát hành lại.</summary>
    public const string TemplateVersion = "hdht-v2";

    /// <summary>
    /// Khi máy chủ đã cấu hình DocuSign, đề nghị hợp đồng đang chờ (PENDING_DEPOT) chỉ có hiệu lực khi hai bên ký xong trên DocuSign;
    /// nút "Ký chấp thuận" cũ (xác nhận bằng ô đánh dấu) bị chặn. Hợp đồng đã ACTIVE từ trước không bị kéo ngược lại.
    /// </summary>
    public static bool ActivationBlocked(FactoryDepotPartnership p, bool configured) =>
        configured && p.ContractStatus == "PENDING_DEPOT" && p.EsignStatus != Completed;

    /// <summary>Trạng thái envelope còn có thể được ký tiếp (chưa kết thúc).</summary>
    public static bool IsOpenEnvelope(FactoryDepotPartnership p) =>
        !string.IsNullOrEmpty(p.EsignEnvelopeId) && p.EsignStatus is not ("DECLINED" or "VOIDED" or Completed);
}

/// <summary>
/// Ký điện tử hợp đồng hợp tác Nhà máy – Vựa bằng DocuSign, cùng hành vi với hợp đồng thanh lý V2: Nhà máy gửi đề nghị (PENDING_DEPOT) →
/// hai bên ký trên DocuSign (ký nhúng trong hệ thống) → ký đủ thì hợp đồng ACTIVE. Khi đã cấu hình DocuSign, nút chấp thuận cũ của chủ vựa bị chặn
/// ở máy chủ; khi chưa cấu hình, luồng cũ chạy như trước.
/// </summary>
public sealed partial class ContractEsignService(
    AppDbContext db, IDocuSignClient docusign, IDepotService depotScope, IConfiguration config, ILogger<ContractEsignService> logger) : IContractEsignService
{
    private const string FactoryAnchor = "/ksf/";
    private const string DepotAnchor = "/ksd/";

    public async Task<EsignStatusDto> GetStatusAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct)
    {
        var (p, role) = await LoadAsync(actor, partnershipId, ct);
        return ToDto(p, role);
    }

    public async Task<EsignSigningUrlDto> CreateSigningUrlAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct)
    {
        RequireConfigured();
        var (p, role) = await LoadAsync(actor, partnershipId, ct);
        if (p.EsignStatus != PartnershipEsignRules.Completed)
        {
            var blocked = BlockedReason(p);
            if (blocked != null) throw new DepotConflictException(blocked);
        }

        await EnsureEnvelopeAsync(p, ct);
        // Đồng bộ trước: nếu bên này đã ký rồi thì không mở lại trang ký.
        await SyncAsync(p, ct);
        if (p.EsignStatus == PartnershipEsignRules.Completed || p.ContractStatus != "PENDING_DEPOT")
            throw new DepotConflictException("Hợp đồng đã được xử lý xong; tải lại trang để xem trạng thái mới.");
        if (IsSideSigned(p, role)) throw new DepotConflictException("Bạn đã ký hợp đồng này; đang chờ bên còn lại.");

        var signer = await SignerOfAsync(p, role == "FACTORY", ct);
        var url = await docusign.CreateSigningUrlAsync(p.EsignEnvelopeId!, signer, ReturnUrl(role, p), ct);
        return new EsignSigningUrlDto(url);
    }

    public async Task<EsignStatusDto> RefreshAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct)
    {
        var (p, role) = await LoadAsync(actor, partnershipId, ct);
        if (!string.IsNullOrEmpty(p.EsignEnvelopeId)) { RequireConfigured(); await SyncAsync(p, ct); }
        return ToDto(p, role);
    }

    public async Task<(byte[] Content, string FileName)> DownloadAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct)
    {
        RequireConfigured();
        var (p, _) = await LoadAsync(actor, partnershipId, ct);
        if (string.IsNullOrEmpty(p.EsignEnvelopeId) || p.EsignStatus != PartnershipEsignRules.Completed)
            throw new DepotConflictException("Hợp đồng chưa được hai bên ký xong nên chưa có bản đã ký.");
        var pdf = await docusign.DownloadCombinedAsync(p.EsignEnvelopeId, ct);
        return (pdf, $"{ContractNumber(p)}-da-ky.pdf");
    }

    public async Task HandleWebhookAsync(string rawBody, CancellationToken ct)
    {
        var match = EnvelopeIdPattern().Match(rawBody ?? "");
        if (!match.Success) return;
        var envelopeId = match.Groups[1].Value.ToLowerInvariant();
        var p = await db.FactoryDepotPartnerships.Include(x => x.Factory).ThenInclude(f => f.Owner).Include(x => x.Depot).ThenInclude(d => d.Owner)
            .SingleOrDefaultAsync(x => x.EsignEnvelopeId == envelopeId, ct);
        if (p is null || !docusign.IsConfigured) return;
        try { await SyncAsync(p, ct); }
        catch (DocuSignException ex) { logger.LogWarning("Webhook DocuSign: chưa đồng bộ được envelope {EnvelopeId}: {Message}", envelopeId, ex.Message); }
        catch (DepotConflictException) { logger.LogInformation("Bỏ qua kết quả ký đã cũ hoặc hợp đồng không còn được phép kích hoạt: {EnvelopeId}", envelopeId); }
    }

    // ------------------------------------------------------------------ nội bộ
    private void RequireConfigured()
    {
        if (!docusign.IsConfigured) throw new DepotConflictException("Máy chủ chưa cấu hình DocuSign nên chưa dùng được ký điện tử.");
    }

    /// <summary>Lý do chưa thể phát hành/ký hợp đồng; null khi ký được.</summary>
    private static string? BlockedReason(FactoryDepotPartnership p)
    {
        if (p.ContractStatus != "PENDING_DEPOT" || string.IsNullOrWhiteSpace(p.ContractTerms))
            return p.ContractStatus switch
            {
                "ACTIVE" => "Hợp đồng đã có hiệu lực; không phát hành hợp đồng ký điện tử mới.",
                "REJECTED" => "Đề nghị hợp đồng đã bị chủ vựa từ chối. Nhà máy cần gửi đề nghị mới.",
                "TERMINATED" => "Hợp đồng đã chấm dứt.",
                _ => "Nhà máy chưa gửi đề nghị hợp đồng nên chưa có hợp đồng để ký."
            };
        if (p.IsBlocked) return "Quan hệ đang bị chặn; chưa thể ký hợp đồng.";
        if (p.ContractExpiresAt.HasValue && p.ContractExpiresAt.Value <= DateTime.UtcNow)
            return "Đề nghị hợp đồng đã hết hạn. Nhà máy cần gửi lại đề nghị mới trước khi ký.";
        return null;
    }

    /// <summary>
    /// Chỉ chủ nhà máy (tài khoản FACTORY hoạt động) hoặc chủ kho đang sở hữu kho của quan hệ (tài khoản hoạt động) mới xem/ký.
    /// Không phân biệt "không tồn tại" và "không thuộc bạn" để không lộ mã quan hệ hợp tác.
    /// </summary>
    private async Task<(FactoryDepotPartnership P, string Role)> LoadAsync(ContractEsignActor actor, Guid partnershipId, CancellationToken ct)
    {
        if (actor.IsFactory)
        {
            if (!await db.Users.AnyAsync(u => u.Id == actor.UserId && u.Role == "FACTORY" && u.IsActive, ct))
                throw new DepotForbiddenException("Tài khoản không còn hoạt động.");
        }
        else if (actor.DepotId is { } selected && selected != Guid.Empty)
            await depotScope.RequireOwnerAsync(actor.UserId, selected); // tài khoản chủ kho hoạt động và đang sở hữu kho đang chọn

        var p = await db.FactoryDepotPartnerships
            .Include(x => x.Factory).ThenInclude(f => f.Owner)
            .Include(x => x.Depot).ThenInclude(d => d.Owner)
            .SingleOrDefaultAsync(x => x.Id == partnershipId, ct);
        var mine = p != null && (actor.IsFactory
            ? p.Factory.OwnerId == actor.UserId
            : p.Depot.OwnerId == actor.UserId && (actor.DepotId is not { } d || d == Guid.Empty || d == p.DepotId));
        if (!mine) throw new KeyNotFoundException("Không tìm thấy quan hệ hợp tác.");
        if (!actor.IsFactory) await depotScope.RequireOwnerAsync(actor.UserId, p!.DepotId);
        return (p!, actor.IsFactory ? "FACTORY" : "DEPOT");
    }

    private static bool IsSideSigned(FactoryDepotPartnership p, string role) => role == "FACTORY"
        ? p.EsignStatus is "FACTORY_SIGNED" or PartnershipEsignRules.Completed
        : p.EsignStatus is "DEPOT_SIGNED" or PartnershipEsignRules.Completed;

    private bool IsLegacyAllowed(FactoryDepotPartnership p) =>
        !docusign.IsConfigured || (string.IsNullOrEmpty(p.EsignEnvelopeId) && p.ContractStatus != "PENDING_DEPOT");

    private EsignStatusDto ToDto(FactoryDepotPartnership p, string role)
    {
        var state = string.IsNullOrEmpty(p.EsignEnvelopeId) ? "NOT_STARTED" : p.EsignStatus ?? "SENT";
        var factorySigned = state is "FACTORY_SIGNED" or PartnershipEsignRules.Completed;
        var depotSigned = state is "DEPOT_SIGNED" or PartnershipEsignRules.Completed;
        var blocked = state == PartnershipEsignRules.Completed ? null : BlockedReason(p);
        return new EsignStatusDto(docusign.IsConfigured, state, role, role == "FACTORY" ? factorySigned : depotSigned,
            factorySigned, depotSigned, p.ContractStatus ?? "", ContractNumber(p), p.EsignSentAt, p.EsignCompletedAt,
            IsLegacyAllowed(p), PartnershipEsignRules.ActivationBlocked(p, docusign.IsConfigured),
            docusign.IsConfigured && blocked == null && state != PartnershipEsignRules.Completed, blocked);
    }

    private async Task<EnvelopeSigner> SignerOfAsync(FactoryDepotPartnership p, bool factory, CancellationToken ct)
    {
        var id = factory ? p.Factory.OwnerId : p.Depot.OwnerId;
        var user = await db.Users.AsNoTracking().Where(u => u.Id == id && u.IsActive).Select(u => new { u.Email, u.FullName }).SingleOrDefaultAsync(ct)
            ?? throw new DepotConflictException(factory ? "Tài khoản nhà máy không còn hoạt động nên chưa ký được." : "Tài khoản chủ vựa không còn hoạt động nên chưa ký được.");
        return new EnvelopeSigner(factory ? "1" : "2", user.Email, user.FullName, id.ToString(), factory ? FactoryAnchor : DepotAnchor);
    }

    private string ReturnUrl(string role, FactoryDepotPartnership p)
    {
        var frontend = (config["Frontend:Url"] ?? "http://localhost:5173").TrimEnd('/');
        return role == "FACTORY"
            ? $"{frontend}/factory/?esign=return&partnership={p.Id}"
            : $"{frontend}/depot/partners?tab=requests&depotId={p.DepotId}&esign=return&partnership={p.Id}";
    }

    /// <summary>
    /// Tạo envelope cho đúng nội dung hợp đồng hiện tại; nội dung/định dạng đổi hoặc envelope đã bị từ chối/hủy thì tạo envelope mới
    /// và hai bên ký lại. Envelope đã COMPLETED không bao giờ bị thay hay chạm vào.
    /// </summary>
    private async Task EnsureEnvelopeAsync(FactoryDepotPartnership p, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(p.EsignEnvelopeId) && p.EsignStatus == PartnershipEsignRules.Completed) return;
        var documentHash = DocumentHash(p);
        if (!string.IsNullOrEmpty(p.EsignEnvelopeId) && p.EsignTermsHash == documentHash && p.EsignStatus is not ("DECLINED" or "VOIDED")) return;
        var previousEnvelope = p.EsignEnvelopeId;
        var previousStatus = p.EsignStatus;
        var factory = await SignerOfAsync(p, true, ct);
        var depot = await SignerOfAsync(p, false, ct);
        if (string.Equals(factory.Email, depot.Email, StringComparison.OrdinalIgnoreCase))
            throw new DepotConflictException("Nhà máy và vựa đang dùng cùng một email; DocuSign cần hai người ký khác nhau.");
        var number = ContractNumber(p);
        var envelopeId = await docusign.CreateEnvelopeFromPdfAsync($"Ký hợp đồng hợp tác {number}", number + ".pdf", BuildPdf(p), [factory, depot], ct);
        // Gọi nhà cung cấp ngoài transaction; chỉ lưu nếu quan hệ vẫn ở đúng phiên bản đã gửi.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(p, ct);
        await db.Entry(p).ReloadAsync(ct);
        if (p.EsignEnvelopeId != previousEnvelope)
        {
            // Bên còn lại vừa tạo envelope cho đúng phiên bản này: dùng envelope đó, envelope thừa của lượt này bị hủy.
            if (!string.IsNullOrEmpty(p.EsignEnvelopeId) && p.EsignTermsHash == documentHash && p.EsignStatus is not ("DECLINED" or "VOIDED"))
            {
                await tx.CommitAsync(ct);
                logger.LogWarning("Envelope hợp tác {EnvelopeId} bị bỏ vì một envelope khác đã được lưu trước.", envelopeId);
                await docusign.VoidEnvelopeAsync(envelopeId, "Envelope trùng, đã có envelope khác được dùng", ct);
                return;
            }
            await docusign.VoidEnvelopeAsync(envelopeId, "Hợp đồng đã thay đổi trong lúc tạo envelope", ct);
            throw new DepotConflictException("Hợp đồng hoặc phiên ký đã thay đổi. Hãy tải lại và kiểm tra nội dung trước khi ký.");
        }
        if (DocumentHash(p) != documentHash || BlockedReason(p) != null)
        {
            await docusign.VoidEnvelopeAsync(envelopeId, "Hợp đồng đã thay đổi trong lúc tạo envelope", ct);
            throw new DepotConflictException("Hợp đồng hoặc phiên ký đã thay đổi. Hãy tải lại và kiểm tra nội dung trước khi ký.");
        }
        // Envelope mới yêu cầu cả hai bên ký lại: mốc ký cũ (kể cả xác nhận bằng ô đánh dấu trước khi bật DocuSign) không còn giá trị.
        p.FactorySignedBy = null; p.FactorySignedAt = null;
        p.DepotSignedBy = null; p.DepotSignedAt = null;
        p.EsignEnvelopeId = envelopeId.ToLowerInvariant();
        p.EsignTermsHash = documentHash;
        p.EsignStatus = "SENT";
        p.EsignSentAt = DateTime.UtcNow;
        p.EsignCompletedAt = null;
        p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // Dọn envelope cũ chưa ký xong để không còn bản mồ côi; lỗi DocuSign chỉ ghi log.
        if (!string.IsNullOrEmpty(previousEnvelope) && previousStatus is not ("DECLINED" or "VOIDED" or PartnershipEsignRules.Completed))
            await docusign.VoidEnvelopeAsync(previousEnvelope, "Hợp đồng được phát hành lại với nội dung/định dạng mới", ct);
    }

    // Cùng khóa dòng kho với mọi thao tác hợp đồng hợp tác (đề nghị, chấp thuận/từ chối, chặn, chấm dứt) để không đua nhau.
    private Task LockAsync(FactoryDepotPartnership p, CancellationToken ct) =>
        db.Depots.FromSqlInterpolated($"SELECT * FROM depots WHERE id = {p.DepotId} FOR UPDATE").LoadAsync(ct);

    /// <summary>Đọc DocuSign rồi ghi vào hợp đồng; mỗi bên chỉ được ghi mốc ký một lần, hai bên ký đủ thì hợp đồng có hiệu lực.</summary>
    private async Task SyncAsync(FactoryDepotPartnership p, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(p.EsignEnvelopeId)) return;
        var envelopeId = p.EsignEnvelopeId;
        var esignHash = p.EsignTermsHash;
        var termsHash = p.ContractTermsHash;
        var version = p.ContractVersion;
        if (p.EsignStatus != PartnershipEsignRules.Completed && p.ContractStatus == "PENDING_DEPOT" && esignHash != DocumentHash(p))
            throw new DepotConflictException("Phiên ký chưa gắn với phiên bản hợp đồng hiện tại. Hãy mở lại trang ký để tạo phiên mới.");
        var envelope = await docusign.GetEnvelopeAsync(envelopeId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(p, ct);
        await db.Entry(p).ReloadAsync(ct);
        // Hợp đồng đã COMPLETED là kết quả cuối: không so nội dung hiện tại để vẫn đọc và tải được bản đã ký.
        if (p.EsignEnvelopeId != envelopeId || p.EsignTermsHash != esignHash || p.ContractTermsHash != termsHash || p.ContractVersion != version ||
            (p.EsignStatus != PartnershipEsignRules.Completed && p.ContractStatus == "PENDING_DEPOT" && DocumentHash(p) != esignHash))
            throw new DepotConflictException("Kết quả ký thuộc phiên bản hợp đồng cũ. Hãy tải lại để xem đề nghị hiện tại.");
        if (p.EsignStatus == PartnershipEsignRules.Completed) return; // kết quả cuối, không ghi gì thêm

        var now = DateTime.UtcNow;
        var factoryDone = envelope.Signers.FirstOrDefault(s => s.RecipientId == "1");
        var depotDone = envelope.Signers.FirstOrDefault(s => s.RecipientId == "2");
        var factorySigned = factoryDone?.Status == "completed" || envelope.Status == "completed";
        var depotSigned = depotDone?.Status == "completed" || envelope.Status == "completed";
        var code = ContractNumber(p);

        if (p.ContractStatus != "PENDING_DEPOT")
        {
            // Hợp đồng đã đổi trạng thái bằng đường khác (ví dụ chấp thuận trước khi bật DocuSign): chỉ ghi nhận kết quả ký, không đổi hợp đồng.
            if (envelope.Status == "completed") { p.EsignStatus = PartnershipEsignRules.Completed; p.EsignCompletedAt = envelope.CompletedAt ?? now; }
            else if (envelope.Status == "declined") p.EsignStatus = "DECLINED";
            else if (envelope.Status == "voided") p.EsignStatus = "VOIDED";
        }
        else if (envelope.Status == "declined")
        {
            // Một bên từ chối ký: envelope không còn hiệu lực, xóa mốc ký đã ghi; đề nghị vẫn chờ để hai bên ký lại bằng envelope mới
            // (chủ vựa vẫn có thể bấm "Từ chối" để từ chối hẳn đề nghị, nhà máy có thể sửa và gửi lại).
            if (p.EsignStatus != "DECLINED")
            {
                db.Notifications.Add(FactoryNotice(p, "Hợp đồng hợp tác bị từ chối ký", $"Hợp đồng {code} đã bị từ chối ký trên DocuSign. Hai bên trao đổi rồi ký lại, hoặc nhà máy cập nhật và gửi lại đề nghị."));
                db.Notifications.Add(DepotNotice(p, "Hợp đồng hợp tác bị từ chối ký", $"Hợp đồng {code} đã bị từ chối ký trên DocuSign. Hai bên trao đổi rồi ký lại, hoặc từ chối đề nghị trên hệ thống."));
            }
            p.EsignStatus = "DECLINED";
            p.FactorySignedBy = null; p.FactorySignedAt = null;
            p.DepotSignedBy = null; p.DepotSignedAt = null;
        }
        else if (envelope.Status == "voided") p.EsignStatus = "VOIDED";
        else
        {
            if (factorySigned && depotSigned)
            {
                // Kích hoạt hợp đồng chỉ khi quan hệ không bị chặn và đề nghị chưa hết hạn; lỗi thì không ghi gì để lần sau đọc lại.
                if (p.IsBlocked) throw new DepotConflictException("Quan hệ đang bị chặn; chưa thể kích hoạt hợp đồng.");
                if (p.ContractExpiresAt.HasValue && p.ContractExpiresAt.Value <= now)
                    throw new DepotConflictException("Đề nghị hợp đồng đã hết hạn. Nhà máy cần gửi lại đề nghị mới trước khi ký.");
            }
            if (factorySigned && p.FactorySignedAt == null)
            {
                p.FactorySignedBy = p.Factory.OwnerId;
                p.FactorySignedAt = factoryDone?.SignedAt ?? now;
                if (!depotSigned)
                    db.Notifications.Add(DepotNotice(p, "Nhà máy đã ký hợp đồng hợp tác", $"Nhà máy đã ký điện tử hợp đồng {code}. Mở Nhà máy đối tác để ký trên DocuSign; hợp đồng có hiệu lực khi hai bên ký xong."));
            }
            if (depotSigned && p.DepotSignedAt == null)
            {
                p.DepotSignedBy = p.Depot.OwnerId;
                p.DepotSignedAt = depotDone?.SignedAt ?? now;
                if (!factorySigned)
                    db.Notifications.Add(FactoryNotice(p, "Chủ vựa đã ký hợp đồng hợp tác", $"Chủ vựa đã ký điện tử hợp đồng {code}. Mở Vựa đối tác để ký trên DocuSign; hợp đồng có hiệu lực khi hai bên ký xong."));
            }
            if (factorySigned && depotSigned)
            {
                p.EsignStatus = PartnershipEsignRules.Completed;
                p.EsignCompletedAt = envelope.CompletedAt ?? now;
                p.ContractStatus = "ACTIVE";
                p.Status = "APPROVED";
                p.ContractEffectiveAt = p.EsignCompletedAt;
                db.Notifications.Add(FactoryNotice(p, "Hợp đồng hợp tác đã có hiệu lực", $"Hai bên đã ký xong hợp đồng {code} trên DocuSign. Hợp đồng có hiệu lực; tải bản đã ký trong mục Vựa đối tác."));
                db.Notifications.Add(DepotNotice(p, "Hợp đồng hợp tác đã có hiệu lực", $"Hai bên đã ký xong hợp đồng {code} trên DocuSign. Hợp đồng có hiệu lực; tải bản đã ký trong mục Nhà máy đối tác."));
            }
            else p.EsignStatus = factorySigned ? "FACTORY_SIGNED" : depotSigned ? "DEPOT_SIGNED" : "SENT";
        }
        p.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static Notification FactoryNotice(FactoryDepotPartnership p, string title, string message) => new()
        { UserId = p.Factory.OwnerId, DepotId = p.DepotId, Category = "FACTORY", TargetType = "PARTNERS", TargetId = p.DepotId, Title = title, Message = message };

    private static Notification DepotNotice(FactoryDepotPartnership p, string title, string message) =>
        Notification.ForDepot(p.Depot.OwnerId, p.DepotId, "FACTORY", title, message, targetType: "PARTNERS");

    private static string ContractNumber(FactoryDepotPartnership p) => string.IsNullOrWhiteSpace(p.ContractCode) ? "hop-dong-hop-tac" : p.ContractCode;

    /// <summary>
    /// Mã băm nội dung hợp đồng gửi ký (kèm cách dựng PDF và phiên bản mẫu). Cùng điều khoản nhưng khác lần đề nghị/ngày hết hạn phải có bộ chữ ký mới.
    /// Thông tin hồ sơ hai bên không nằm trong mã băm, giống hợp đồng thanh lý.
    /// </summary>
    internal static string DocumentHash(FactoryDepotPartnership p) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            ContractPdfBuilder.RenderVersion, PartnershipEsignRules.TemplateVersion,
            p.Id, p.FactoryId, p.DepotId, p.ContractCode, p.ContractVersion,
            p.ContractTermsHash, p.ContractTerms, p.ContractExpiresAt
        }))).ToLowerInvariant();

    /// <summary>
    /// PDF hợp đồng hợp tác dựng trên máy chủ với phông Unicode nhúng (xem ContractPdfBuilder). Bố cục giống bản xem trên màn hình
    /// (ContractDocument): quốc hiệu, tiêu đề, số/phiên bản, hai bên, mỗi đoạn điều khoản do nhà máy soạn là một Điều, thời hạn hiệu lực, chữ ký.
    /// Không thêm điều khoản thương mại nào ngoài nội dung nhà máy đã gửi.
    /// </summary>
    internal static byte[] BuildPdf(FactoryDepotPartnership p)
    {
        static PdfRun B(string? s) => new(s ?? "", Bold: true);
        static PdfRun I(string? s) => new(s ?? "", Italic: true);
        static string Or(string? s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s;
        const string dots = "..............................";
        var number = ContractNumber(p);
        var factoryRep = p.Factory.Owner?.FullName ?? "";
        var depotRep = p.Depot.Owner?.FullName ?? "";

        var pdf = new ContractPdfBuilder($"Hợp đồng hợp tác {number}");
        pdf.Centered(B("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM"))
           .Centered(B("Độc lập – Tự do – Hạnh phúc"))
           .Title("HỢP ĐỒNG HỢP TÁC THU MUA NGUYÊN LIỆU TÁI CHẾ")
           .Centered("Số: ", B(number), $" · Phiên bản {p.ContractVersion}")
           .Paragraph(I("– Căn cứ Bộ luật Dân sự năm 2015;"))
           .Paragraph(I("– Căn cứ nhu cầu và khả năng của hai bên trên nền tảng RETRACK."))
           .Paragraph("Hai bên gồm:")
           .Party([B("BÊN MUA (NHÀ MÁY)"), " (sau đây gọi là Bên A)"],
           [
               new("Đơn vị", p.Factory.Name ?? "", true), new("Địa chỉ", p.Factory.Address ?? ""),
               new("Mã số thuế", Or(p.Factory.TaxCode, dots)), new("Người đại diện", factoryRep, true),
               new("Điện thoại", p.Factory.ContactPhone ?? p.Factory.Owner?.Phone ?? "")
           ])
           .Party([B("BÊN CUNG CẤP (CHỦ VỰA)"), " (sau đây gọi là Bên B)"],
           [
               new("Đơn vị/Kho", p.Depot.Name ?? "", true), new("Địa chỉ", p.Depot.Address ?? ""),
               new("Mã số thuế", Or(p.Depot.TaxCode, dots)), new("Người đại diện", depotRep, true),
               new("Điện thoại", p.Depot.ContactPhone ?? p.Depot.Owner?.Phone ?? "")
           ])
           .Paragraph("Hai bên thống nhất ký kết hợp đồng hợp tác với các điều khoản do Bên A soạn và gửi trên nền tảng như sau:");

        // Mỗi đoạn (ngăn bởi dòng trống) là một Điều, giống cách bản xem trên màn hình đánh số.
        var paragraphs = Regex.Split((p.ContractTerms ?? "").Replace("\r\n", "\n"), @"\n\s*\n")
            .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        for (var i = 0; i < paragraphs.Count; i++)
            pdf.Heading($"Điều {i + 1}").Paragraph(paragraphs[i]);

        // Điều cuối chỉ mô tả đúng cách hệ thống đang vận hành (hiệu lực khi hai bên ký xong; hết hạn theo thời hạn nhà máy chọn).
        pdf.Heading($"Điều {paragraphs.Count + 1}. Hiệu lực và hình thức hợp đồng")
           .Paragraph("Hợp đồng có hiệu lực kể từ thời điểm cả hai bên ký điện tử qua DocuSign (thời điểm ghi trong chứng nhận hoàn tất của DocuSign)",
               p.ContractExpiresAt.HasValue ? new PdfRun(" và có hiệu lực đến hết ngày ") : new PdfRun(""),
               p.ContractExpiresAt is { } until ? B(Vn(until).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)) : new PdfRun(""), ".")
           .Paragraph("Hợp đồng được lập dưới dạng thông điệp dữ liệu điện tử; bản tải từ nền tảng có giá trị như bản thể hiện của hợp đồng điện tử.");

        pdf.Note($"Mã băm SHA-256 của nội dung điều khoản: {p.ContractTermsHash}")
           .Signatures(
               new PdfSignatureColumn("ĐẠI DIỆN BÊN A", "(Ký, ghi rõ họ tên)", factoryRep, FactoryAnchor),
               new PdfSignatureColumn("ĐẠI DIỆN BÊN B", "(Ký, ghi rõ họ tên)", depotRep, DepotAnchor))
           .Footer($"Hợp đồng số {number} • Phiên bản {p.ContractVersion} • Mã quan hệ {p.Id}");
        return pdf.Build();
    }

    // Giờ Việt Nam (UTC+7) cố định để không phụ thuộc múi giờ của máy chủ.
    private static DateTime Vn(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(7);

    [GeneratedRegex(@"envelope_?id""?\s*[:>]\s*""?([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})", RegexOptions.IgnoreCase)]
    private static partial Regex EnvelopeIdPattern();
}
