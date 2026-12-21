using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.Models;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Liquidation;

namespace Retrack.API.Services.ESign;

/// <param name="Configured">Máy chủ đã có khóa DocuSign chưa.</param>
/// <param name="State">NOT_STARTED, SENT, SELLER_SIGNED, BUYER_SIGNED, COMPLETED, DECLINED hoặc VOIDED.</param>
/// <param name="Role">SELLER hoặc BUYER (chủ kho mua): bên của người đang gọi.</param>
/// <param name="LegacyAllowed">true khi thỏa thuận không cần ký DocuSign để thanh toán (chưa cấu hình, hoặc đã báo thanh toán trước khi bật ký điện tử).</param>
/// <param name="Required">true khi máy chủ đang chặn báo thanh toán cho tới khi hai bên ký xong.</param>
/// <param name="CanSign">Hợp đồng đã đủ dữ liệu cuối (số lượng/giá đã chốt) và thỏa thuận còn hiệu lực để ký.</param>
/// <param name="BlockedReason">Lý do chưa ký được (để giao diện hiển thị), null khi ký được hoặc đã ký xong.</param>
public sealed record LiquidationEsignStatusDto(bool Configured, string State, string Role, bool MySideSigned, bool SellerSigned, bool BuyerSigned,
    string ContractNumber, DateTime? SentAt, DateTime? CompletedAt, bool LegacyAllowed, bool Required, bool CanSign, string? BlockedReason);

/// <summary>Người gọi: Seller (không có kho) hoặc Chủ kho kèm kho đang chọn. Vai trò lấy từ JWT, không lấy từ body.</summary>
public sealed record LiquidationEsignActor(Guid UserId, bool IsSeller, Guid? DepotId);

public interface ILiquidationEsignService
{
    Task<LiquidationEsignStatusDto> GetStatusAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct);
    /// <summary>Tạo envelope nếu chưa có rồi trả địa chỉ trang ký nhúng của bên người gọi.</summary>
    Task<EsignSigningUrlDto> CreateSigningUrlAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct);
    /// <summary>Đọc lại trạng thái từ DocuSign và ghi nhận chữ ký của hai bên vào thỏa thuận.</summary>
    Task<LiquidationEsignStatusDto> RefreshAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct);
    Task<(byte[] Content, string FileName)> DownloadAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct);
    /// <summary>DocuSign báo có thay đổi. Chỉ dùng mã envelope trong nội dung để tra cứu; trạng thái luôn được đọc lại từ DocuSign.</summary>
    Task HandleWebhookAsync(string rawBody, CancellationToken ct);
}

/// <summary>Luật chặn dùng chung giữa luồng thỏa thuận V2 và dịch vụ ký, để giao diện và máy chủ luôn khớp.</summary>
public static class LiquidationEsignRules
{
    public const string Completed = "COMPLETED";

    /// <summary>
    /// Thỏa thuận V2 phải ký DocuSign trước khi kho báo thanh toán khi: máy chủ đã cấu hình DocuSign, chưa báo thanh toán và envelope chưa COMPLETED.
    /// Thỏa thuận đã báo thanh toán trước khi bật DocuSign không bị kéo ngược lại (tránh ngõ cụt).
    /// </summary>
    public static bool PaymentBlocked(LiquidationAgreement a, bool configured) =>
        configured && a.FormatVersion == 2 && a.PaymentReportedAt == null && a.EsignStatus != Completed;

    /// <summary>Hợp đồng chỉ ký khi số lượng/giá đã là số cuối: phiên chốt cân cần Seller xác nhận bảng cân trước.</summary>
    public static bool QuantityFinal(LiquidationAgreement a) =>
        a.PricingBasis != LiquidationV2Service.ConfirmedQuantityPricing || a.HandoverStatus == "CONFIRMED";
}

/// <summary>Một dòng hạng mục ghi trên hợp đồng (số lượng/giá cuối).</summary>
public sealed record LiquidationContractLine(string Name, string Unit, decimal Quantity, decimal UnitPrice, decimal Amount);

/// <summary>Thông tin hai bên ghi trên hợp đồng, lấy từ hồ sơ tài khoản/kho; thông tin chưa có trong hệ thống để trống cho hai bên tự điền.</summary>
public sealed record LiquidationContractParties(string SellerName, string? SellerPhone, string BuyerRepresentative, string? BuyerPhone,
    string DepotName, string? DepotAddress, string? DepotTaxCode);

/// <summary>Nội dung hợp đồng mua bán hạng mục thanh lý V2, dựng từ thỏa thuận và (nếu có) bảng cân đã xác nhận.</summary>
public sealed record LiquidationContract(Guid AgreementId, Guid LotId, Guid DepotId, Guid BuyerId, DateTime CreatedAt, string Title,
    string CollectionTerms, string Address, DateTime CollectionDeadline, string PricingBasis, IReadOnlyList<LiquidationContractLine> Lines, decimal Total)
{
    /// <summary>Phiên bản mẫu điều khoản; đổi khi sửa nội dung điều khoản để envelope chưa ký được phát hành lại.</summary>
    public const string TemplateVersion = "liq-v2-1";

    /// <summary>Mã băm nội dung hợp đồng (kèm cách dựng PDF). Thông tin hồ sơ hai bên không nằm trong mã băm, giống bản V1.</summary>
    public string Hash => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        ContractPdfBuilder.RenderVersion, TemplateVersion, AgreementId, LotId, DepotId, BuyerId, Title, CollectionTerms, Address,
        CollectionDeadline, PricingBasis, Total,
        Lines = Lines.Select(x => new { x.Name, x.Unit, Quantity = x.Quantity.ToString("0.###", CultureInfo.InvariantCulture), x.UnitPrice, x.Amount })
    }))).ToLowerInvariant();

    public string Number => $"HDTL-{LiquidationEsignService.Vn(CreatedAt).ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{AgreementId.ToString("N")[..6].ToUpperInvariant()}";
}

/// <summary>
/// Ký điện tử hợp đồng mua bán hạng mục thanh lý (Seller – Chủ kho thắng) bằng DocuSign, cho phiên nhiều hạng mục (V2).
/// Bước ký nằm sau khi số lượng/giá đã chốt và trước khi kho báo thanh toán. Hai bên ký xong thì seller_signed_at/buyer_signed_at được ghi
/// và luồng thanh toán/bàn giao giữ nguyên. Khi chưa cấu hình DocuSign, luồng cũ không bị chặn.
/// </summary>
public sealed partial class LiquidationEsignService(
    AppDbContext db, IDocuSignClient docusign, IDepotService depotScope, IConfiguration config, ILogger<LiquidationEsignService> logger, IEmailService? email = null) : ILiquidationEsignService
{
    private const string SellerAnchor = "/kss/";
    private const string BuyerAnchor = "/ksb/";

    public async Task<LiquidationEsignStatusDto> GetStatusAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct)
    {
        var (a, role) = await LoadAsync(actor, agreementId, ct);
        return ToDto(a, role);
    }

    public async Task<EsignSigningUrlDto> CreateSigningUrlAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct)
    {
        RequireConfigured();
        var (a, role) = await LoadAsync(actor, agreementId, ct);
        if (a.EsignStatus != LiquidationEsignRules.Completed)
        {
            var blocked = BlockedReason(a);
            if (blocked != null) throw new DepotConflictException(blocked);
        }

        await EnsureEnvelopeAsync(a, ct);
        await SyncAsync(a, ct);
        if (a.SellerSignedAt != null && a.BuyerSignedAt != null) throw new DepotConflictException("Hai bên đã ký xong hợp đồng; tải lại trang để xem trạng thái mới.");
        if (IsSideSigned(a, role)) throw new DepotConflictException("Bạn đã ký hợp đồng này; đang chờ bên còn lại.");

        var signer = await SignerOfAsync(a, role == "SELLER", ct);
        var url = await docusign.CreateSigningUrlAsync(a.EsignEnvelopeId!, signer, ReturnUrl(role, a), ct);
        return new EsignSigningUrlDto(url);
    }

    public async Task<LiquidationEsignStatusDto> RefreshAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct)
    {
        var (a, role) = await LoadAsync(actor, agreementId, ct);
        if (!string.IsNullOrEmpty(a.EsignEnvelopeId)) { RequireConfigured(); await SyncAsync(a, ct); }
        return ToDto(a, role);
    }

    public async Task<(byte[] Content, string FileName)> DownloadAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct)
    {
        RequireConfigured();
        var (a, _) = await LoadAsync(actor, agreementId, ct);
        if (string.IsNullOrEmpty(a.EsignEnvelopeId) || a.EsignStatus != LiquidationEsignRules.Completed)
            throw new DepotConflictException("Hợp đồng chưa được hai bên ký xong nên chưa có bản đã ký.");
        var pdf = await docusign.DownloadCombinedAsync(a.EsignEnvelopeId, ct);
        return (pdf, $"{ContractNumber(a)}-da-ky.pdf");
    }

    public async Task HandleWebhookAsync(string rawBody, CancellationToken ct)
    {
        var match = EnvelopeIdPattern().Match(rawBody ?? "");
        if (!match.Success) return;
        var envelopeId = match.Groups[1].Value.ToLowerInvariant();
        var a = await db.LiquidationAgreements.Include(x => x.Lot).Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.EsignEnvelopeId == envelopeId && x.FormatVersion == 2, ct);
        if (a is null || !docusign.IsConfigured) return;
        try { await SyncAsync(a, ct); }
        catch (DocuSignException ex) { logger.LogWarning("Webhook DocuSign: chưa đồng bộ được envelope {EnvelopeId}: {Message}", envelopeId, ex.Message); }
        catch (DepotConflictException) { logger.LogInformation("Bỏ qua kết quả ký đã cũ của hợp đồng thanh lý: {EnvelopeId}", envelopeId); }
    }

    // ------------------------------------------------------------------ nội bộ
    private void RequireConfigured()
    {
        if (!docusign.IsConfigured) throw new DepotConflictException("Máy chủ chưa cấu hình DocuSign nên chưa dùng được ký điện tử.");
    }

    /// <summary>Lý do chưa thể phát hành/ký hợp đồng; null khi ký được.</summary>
    private static string? BlockedReason(LiquidationAgreement a)
    {
        if (a.Resolution == "CANCELLED") return "Thỏa thuận đã được Admin hủy nên không ký hợp đồng.";
        if (a.AbandonReportedAt != null && a.Resolution == null) return "Thỏa thuận đang chờ Admin xử lý báo bỏ mua.";
        if (a.PaymentReportedAt != null) return "Thỏa thuận đã qua bước thanh toán; không phát hành hợp đồng ký điện tử mới.";
        if (!LiquidationEsignRules.QuantityFinal(a)) return "Cần Seller xác nhận số cân/kiểm đếm bàn giao trước khi ký hợp đồng (hợp đồng ghi số lượng và giá cuối).";
        return null;
    }

    /// <summary>
    /// Chỉ Seller sở hữu phiên hoặc chủ kho mua (đúng kho đang chọn, tài khoản và quyền sở hữu kho còn hiệu lực) mới xem/ký.
    /// Không phân biệt "không tồn tại" và "không thuộc bạn" để không lộ mã thỏa thuận.
    /// </summary>
    private async Task<(LiquidationAgreement A, string Role)> LoadAsync(LiquidationEsignActor actor, Guid agreementId, CancellationToken ct)
    {
        if (!actor.IsSeller)
        {
            if (actor.DepotId is not { } depotId || depotId == Guid.Empty) throw new ArgumentException("Cần chọn kho để xem hợp đồng.");
            await depotScope.RequireOwnerAsync(actor.UserId, depotId); // tài khoản chủ kho hoạt động và đang sở hữu kho
        }
        else if (!await db.Users.AnyAsync(u => u.Id == actor.UserId && u.Role == "SELLER" && u.IsActive, ct))
            throw new DepotForbiddenException("Tài khoản không còn hoạt động.");

        var a = await db.LiquidationAgreements.Include(x => x.Lot).Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == agreementId && x.FormatVersion == 2, ct);
        var mine = a != null && (actor.IsSeller ? a.Lot.SellerId == actor.UserId : a.BuyerId == actor.UserId && a.DepotId == actor.DepotId);
        if (!mine) throw new KeyNotFoundException("Không tìm thấy thỏa thuận.");
        return (a!, actor.IsSeller ? "SELLER" : "BUYER");
    }

    private static bool IsSideSigned(LiquidationAgreement a, string role) => role == "SELLER" ? a.SellerSignedAt != null : a.BuyerSignedAt != null;

    private bool IsLegacyAllowed(LiquidationAgreement a) =>
        !docusign.IsConfigured || (string.IsNullOrEmpty(a.EsignEnvelopeId) && a.PaymentReportedAt != null);

    private LiquidationEsignStatusDto ToDto(LiquidationAgreement a, string role)
    {
        var state = string.IsNullOrEmpty(a.EsignEnvelopeId) ? "NOT_STARTED" : a.EsignStatus ?? "SENT";
        var sellerSigned = a.SellerSignedAt != null;
        var buyerSigned = a.BuyerSignedAt != null;
        var blocked = state == LiquidationEsignRules.Completed ? null : BlockedReason(a);
        return new LiquidationEsignStatusDto(docusign.IsConfigured, state, role, role == "SELLER" ? sellerSigned : buyerSigned,
            sellerSigned, buyerSigned, ContractNumber(a), a.EsignSentAt, a.EsignCompletedAt, IsLegacyAllowed(a),
            LiquidationEsignRules.PaymentBlocked(a, docusign.IsConfigured), docusign.IsConfigured && blocked == null && state != LiquidationEsignRules.Completed, blocked);
    }

    private async Task<EnvelopeSigner> SignerOfAsync(LiquidationAgreement a, bool seller, CancellationToken ct)
    {
        var id = seller ? a.Lot.SellerId : a.BuyerId;
        var user = await db.Users.AsNoTracking().Where(u => u.Id == id && u.IsActive).Select(u => new { u.Email, u.FullName }).SingleOrDefaultAsync(ct)
            ?? throw new DepotConflictException(seller ? "Tài khoản Seller không còn hoạt động nên chưa ký được." : "Tài khoản chủ kho không còn hoạt động nên chưa ký được.");
        return new EnvelopeSigner(seller ? "1" : "2", user.Email, user.FullName, id.ToString(), seller ? SellerAnchor : BuyerAnchor);
    }

    private string ReturnUrl(string role, LiquidationAgreement a) =>
        EsignReturnUrls.Liquidation(config["Frontend:Url"], role == "SELLER", a.LotId, a.Id, a.DepotId);

    /// <summary>Nội dung hợp đồng hiện tại: phiên chốt cân lấy số lượng/thành tiền từ bảng cân đã xác nhận, phiên cũ lấy lượng đã đăng.</summary>
    private async Task<LiquidationContract> ContractOfAsync(LiquidationAgreement a, CancellationToken ct)
    {
        var positions = await db.LiquidationItems.AsNoTracking().Where(x => x.LotId == a.LotId).ToDictionaryAsync(x => x.Id, x => x.Position, ct);
        var confirmed = a.PricingBasis == LiquidationV2Service.ConfirmedQuantityPricing && a.HandoverStatus == "CONFIRMED"
            ? await db.LiquidationHandoverLines.AsNoTracking()
                .Where(l => l.Handover.AgreementId == a.Id && l.Handover.Revision == a.HandoverRevision && l.Handover.Status == "CONFIRMED")
                .ToDictionaryAsync(l => l.AgreementItemId, ct)
            : [];
        var lines = a.Items.OrderBy(x => positions.GetValueOrDefault(x.ItemId)).ThenBy(x => x.Id)
            .Select(x => confirmed.TryGetValue(x.Id, out var c)
                ? new LiquidationContractLine(x.Name, x.Unit, c.Quantity, c.UnitPrice, c.Amount)
                : new LiquidationContractLine(x.Name, x.Unit, x.Quantity, x.UnitPrice, x.Amount)).ToList();
        return new(a.Id, a.LotId, a.DepotId, a.BuyerId, a.CreatedAt, a.Lot.Title, a.Lot.CollectionTerms, a.Lot.Address, a.Lot.CollectionDeadline,
            a.PricingBasis, lines, a.Amount);
    }

    private async Task<LiquidationContractParties> PartiesAsync(LiquidationAgreement a, CancellationToken ct)
    {
        var seller = await db.Users.AsNoTracking().Where(u => u.Id == a.Lot.SellerId).Select(u => new { u.FullName, u.Phone }).SingleAsync(ct);
        var depot = await db.Depots.AsNoTracking().Where(d => d.Id == a.DepotId).Select(d => new { d.Name, d.Address, d.TaxCode, d.ContactPhone }).SingleAsync(ct);
        var owner = await db.Users.AsNoTracking().Where(u => u.Id == a.BuyerId).Select(u => new { u.FullName, u.Phone }).SingleAsync(ct);
        return new(seller.FullName, seller.Phone, owner.FullName, depot.ContactPhone ?? owner.Phone, depot.Name, depot.Address, depot.TaxCode);
    }

    /// <summary>Tạo envelope cho đúng nội dung hợp đồng hiện tại; envelope đã bị từ chối hoặc hủy thì tạo envelope mới.</summary>
    private async Task EnsureEnvelopeAsync(LiquidationAgreement a, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(a.EsignEnvelopeId) && a.EsignStatus == LiquidationEsignRules.Completed) return; // đã ký xong: không bao giờ thay hay chạm vào
        var contract = await ContractOfAsync(a, ct);
        var documentHash = contract.Hash;
        if (!string.IsNullOrEmpty(a.EsignEnvelopeId) && a.EsignTermsHash == documentHash && a.EsignStatus is not ("DECLINED" or "VOIDED")) return;
        var previousEnvelope = a.EsignEnvelopeId;
        var previousStatus = a.EsignStatus;
        var seller = await SignerOfAsync(a, true, ct);
        var buyer = await SignerOfAsync(a, false, ct);
        if (string.Equals(seller.Email, buyer.Email, StringComparison.OrdinalIgnoreCase))
            throw new DepotConflictException("Seller và chủ kho đang dùng cùng một email; DocuSign cần hai người ký khác nhau.");
        var parties = await PartiesAsync(a, ct);
        var envelopeId = await docusign.CreateEnvelopeFromPdfAsync($"Ký hợp đồng mua bán thanh lý {contract.Number}", contract.Number + ".pdf",
            BuildPdf(contract, parties), [seller, buyer], ct);
        // Gọi nhà cung cấp ngoài transaction; chỉ lưu nếu thỏa thuận vẫn ở đúng phiên bản đã gửi.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(a, ct);
        await ReloadAsync(a, ct);
        if (a.EsignEnvelopeId != previousEnvelope)
        {
            // Bên còn lại vừa tạo envelope cho đúng phiên bản này: dùng envelope đó, envelope thừa của lượt này bị hủy.
            if (!string.IsNullOrEmpty(a.EsignEnvelopeId) && a.EsignTermsHash == documentHash && a.EsignStatus is not ("DECLINED" or "VOIDED"))
            {
                await tx.CommitAsync(ct);
                logger.LogWarning("Envelope thanh lý {EnvelopeId} bị bỏ vì một envelope khác đã được lưu trước.", envelopeId);
                await docusign.VoidEnvelopeAsync(envelopeId, "Envelope trùng, đã có envelope khác được dùng", ct);
                return;
            }
            await docusign.VoidEnvelopeAsync(envelopeId, "Thỏa thuận đã thay đổi trong lúc tạo envelope", ct);
            throw new DepotConflictException("Thỏa thuận đã thay đổi. Hãy tải lại trước khi ký.");
        }
        if ((await ContractOfAsync(a, ct)).Hash != documentHash || BlockedReason(a) != null)
        {
            await docusign.VoidEnvelopeAsync(envelopeId, "Thỏa thuận đã thay đổi trong lúc tạo envelope", ct);
            throw new DepotConflictException("Thỏa thuận đã thay đổi. Hãy tải lại trước khi ký.");
        }
        // Envelope thay thế yêu cầu cả hai bên ký lại: xóa chữ ký của envelope cũ (chưa báo thanh toán nên không ảnh hưởng bước sau).
        if (!string.IsNullOrEmpty(previousEnvelope)) { a.SellerSignedAt = null; a.BuyerSignedAt = null; }
        a.EsignEnvelopeId = envelopeId.ToLowerInvariant();
        a.EsignTermsHash = documentHash;
        a.EsignStatus = "SENT";
        a.EsignSentAt = DateTime.UtcNow;
        a.EsignCompletedAt = null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // Dọn envelope cũ chưa ký xong để không còn bản mồ côi; lỗi DocuSign chỉ ghi log.
        if (!string.IsNullOrEmpty(previousEnvelope) && previousStatus is not ("DECLINED" or "VOIDED" or "COMPLETED"))
            await docusign.VoidEnvelopeAsync(previousEnvelope, "Hợp đồng được phát hành lại với nội dung/định dạng mới", ct);
    }

    // Cùng thứ tự khóa kho → phiên với các thao tác thỏa thuận V2 và luồng nhập kho để không deadlock.
    private async Task LockAsync(LiquidationAgreement a, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM depots WHERE id = {a.DepotId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM liquidation_lots WHERE id = {a.LotId} FOR UPDATE", ct);
    }

    private async Task ReloadAsync(LiquidationAgreement a, CancellationToken ct)
    {
        await db.Entry(a).ReloadAsync(ct);
        await db.Entry(a.Lot).ReloadAsync(ct); // làm tươi phiên để mã băm phản ánh dữ liệu hiện tại
        foreach (var item in a.Items) await db.Entry(item).ReloadAsync(ct);
    }

    /// <summary>Đọc DocuSign rồi ghi chữ ký vào thỏa thuận; mỗi bên chỉ được ghi một lần, hai bên ký đủ thì hợp đồng hoàn tất.</summary>
    private async Task SyncAsync(LiquidationAgreement a, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(a.EsignEnvelopeId)) return;
        var envelopeId = a.EsignEnvelopeId;
        var esignHash = a.EsignTermsHash;
        var envelope = await docusign.GetEnvelopeAsync(envelopeId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(a, ct);
        await ReloadAsync(a, ct);
        // Hợp đồng đã COMPLETED là kết quả cuối: không so mã băm (có thể đã đổi sau khi ký) để vẫn đọc và tải được bản đã ký.
        if (a.EsignEnvelopeId != envelopeId || a.EsignTermsHash != esignHash ||
            (a.EsignStatus != LiquidationEsignRules.Completed && (await ContractOfAsync(a, ct)).Hash != esignHash))
            throw new DepotConflictException("Kết quả ký thuộc phiên bản hợp đồng cũ. Hãy tải lại để xem hợp đồng hiện tại.");

        var now = DateTime.UtcNow;
        var sellerDone = envelope.Signers.FirstOrDefault(s => s.RecipientId == "1");
        var buyerDone = envelope.Signers.FirstOrDefault(s => s.RecipientId == "2");
        var sellerSigned = sellerDone?.Status == "completed" || envelope.Status == "completed";
        var buyerSigned = buyerDone?.Status == "completed" || envelope.Status == "completed";
        var title = a.Lot.Title;
        var mails = new List<(Guid UserId, string Subject, string Headline, string[] Lines)>();
        var contractNo = ContractNumber(a);

        if (envelope.Status == "declined" && a.EsignStatus != LiquidationEsignRules.Completed && a.PaymentReportedAt == null)
        {
            // Một bên từ chối: hợp đồng không có hiệu lực, xóa chữ ký đã ghi để lần sau ký lại bằng envelope mới.
            if (a.EsignStatus != "DECLINED")
            {
                db.Notifications.Add(SellerNotice(a, "Hợp đồng thanh lý bị từ chối ký", $"Hợp đồng mua bán hạng mục phiên {title} đã bị từ chối ký. Hai bên trao đổi rồi ký lại trước khi thanh toán."));
                db.Notifications.Add(DepotNotice(a, "Hợp đồng thanh lý bị từ chối ký", $"Hợp đồng mua bán hạng mục phiên {title} đã bị từ chối ký. Hai bên trao đổi rồi ký lại trước khi thanh toán."));
            }
            a.EsignStatus = "DECLINED";
            a.SellerSignedAt = null;
            a.BuyerSignedAt = null;
        }
        else if (envelope.Status == "voided" && a.EsignStatus != LiquidationEsignRules.Completed) a.EsignStatus = "VOIDED";
        else
        {
            if (sellerSigned && a.SellerSignedAt == null)
            {
                a.SellerSignedAt = sellerDone?.SignedAt ?? now;
                db.Notifications.Add(DepotNotice(a, "Seller đã ký hợp đồng thanh lý",
                    $"Seller đã ký điện tử hợp đồng mua bán hạng mục phiên {title}. Hãy ký nếu bạn chưa ký; thanh toán sau khi hai bên ký xong."));
                mails.Add((a.BuyerId, $"[ReTrack] Seller đã ký hợp đồng {contractNo}", $"Seller đã ký điện tử hợp đồng mua bán hạng mục của phiên thanh lý \"{title}\".",
                    [$"Số hợp đồng: {contractNo}", $"Giá trị hợp đồng: {Num(a.Amount)} đ", "Nếu bạn chưa ký, hãy đăng nhập RETRACK và ký điện tử để hoàn tất.", "Kho chỉ thanh toán sau khi hai bên đã ký xong."]));
            }
            if (buyerSigned && a.BuyerSignedAt == null)
            {
                a.BuyerSignedAt = buyerDone?.SignedAt ?? now;
                db.Notifications.Add(SellerNotice(a, "Chủ kho đã ký hợp đồng thanh lý",
                    $"Chủ kho đã ký điện tử hợp đồng mua bán hạng mục phiên {title}. Hãy ký nếu bạn chưa ký."));
                mails.Add((a.Lot.SellerId, $"[ReTrack] Chủ kho đã ký hợp đồng {contractNo}", $"Chủ kho đã ký điện tử hợp đồng mua bán hạng mục của phiên thanh lý \"{title}\".",
                    [$"Số hợp đồng: {contractNo}", $"Giá trị hợp đồng: {Num(a.Amount)} đ", "Nếu bạn chưa ký, hãy đăng nhập RETRACK và ký điện tử để hoàn tất."]));
            }
            if (a.SellerSignedAt != null && a.BuyerSignedAt != null)
            {
                if (a.EsignStatus != LiquidationEsignRules.Completed)
                {
                    a.EsignCompletedAt = envelope.CompletedAt ?? now;
                    db.Notifications.Add(DepotNotice(a, "Hợp đồng thanh lý đã ký xong",
                        $"Hai bên đã ký hợp đồng phiên {title}. Kho thanh toán {Num(a.Amount)} đ trực tiếp cho Seller rồi báo trên hệ thống."));
                    mails.RemoveAll(m => m.Subject.Contains("đã ký hợp đồng")); // thư hoàn tất thay thế thư "một bên đã ký" trong cùng lần đồng bộ
                    // Ký xong: cả hai bên cùng nhận email xác nhận (nội dung khác nhau theo vai trò).
                    mails.Add((a.Lot.SellerId, $"[ReTrack] Hợp đồng {contractNo} đã ký xong", $"Hai bên đã ký xong hợp đồng mua bán hạng mục của phiên thanh lý \"{title}\".",
                        [$"Số hợp đồng: {contractNo}", $"Giá trị hợp đồng: {Num(a.Amount)} đ", "Chủ kho sẽ thanh toán trực tiếp cho bạn rồi báo trên hệ thống.", "Chỉ xác nhận đã nhận tiền khi tiền thật đã về tài khoản. Bạn có thể tải bản đã ký (PDF) trong chi tiết phiên."]));
                    mails.Add((a.BuyerId, $"[ReTrack] Hợp đồng {contractNo} đã ký xong", $"Hai bên đã ký xong hợp đồng mua bán hạng mục của phiên thanh lý \"{title}\".",
                        [$"Số hợp đồng: {contractNo}", $"Giá trị hợp đồng: {Num(a.Amount)} đ", "Bước tiếp theo: thanh toán đủ tổng tiền trực tiếp cho Seller, rồi báo đã thanh toán trên hệ thống.", "Bạn có thể tải bản đã ký (PDF) trong chi tiết thỏa thuận."]));
                }
                a.EsignStatus = LiquidationEsignRules.Completed;
            }
            else a.EsignStatus = sellerSigned ? "SELLER_SIGNED" : buyerSigned ? "BUYER_SIGNED" : "SENT";
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await SendMailsAsync(mails);
    }

    // Email chỉ là thông báo kèm theo: gửi sau khi dữ liệu đã lưu, chạy nền, lỗi bất kỳ không làm hỏng việc ghi nhận chữ ký.
    private async Task SendMailsAsync(List<(Guid UserId, string Subject, string Headline, string[] Lines)> mails)
    {
        if (email == null || mails.Count == 0) return;
        try
        {
            var ids = mails.Select(m => m.UserId).Distinct().ToList();
            var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Email, u.FullName }).ToListAsync();
            foreach (var m in mails)
            {
                var u = users.FirstOrDefault(x => x.Id == m.UserId);
                if (u == null || string.IsNullOrWhiteSpace(u.Email)) continue;
                _ = Task.Run(() => email.SendNoticeAsync(u.Email, u.FullName, m.Subject, m.Headline, m.Lines));
            }
        }
        catch (Exception ex) { logger.LogWarning(ex, "Không chuẩn bị được email thông báo ký hợp đồng thanh lý."); }
    }

    private static Notification SellerNotice(LiquidationAgreement a, string title, string message) => new()
        { UserId = a.Lot.SellerId, Category = "LIQUIDATION", TargetType = "LIQUIDATION_V2", TargetId = a.LotId, Title = title, Message = message };

    private static Notification DepotNotice(LiquidationAgreement a, string title, string message) =>
        Notification.ForDepot(a.BuyerId, a.DepotId, "LIQUIDATION", title, message, targetType: "LIQUIDATION_V2", targetId: a.LotId);

    /// <summary>Số theo cách viết Việt Nam (dấu chấm ngăn nghìn, dấu phẩy thập phân), không phụ thuộc ICU/culture của máy chủ.</summary>
    internal static string Num(decimal v, string format = "#,##0") =>
        v.ToString(format, CultureInfo.InvariantCulture).Replace(",", "_").Replace(".", ",").Replace("_", ".");

    // Giờ Việt Nam (UTC+7) cố định để không phụ thuộc múi giờ của máy chủ.
    internal static DateTime Vn(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(7);

    private static string ContractNumber(LiquidationAgreement a) =>
        $"HDTL-{Vn(a.CreatedAt).ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{a.Id.ToString("N")[..6].ToUpperInvariant()}";

    private static string Money(decimal v) => Num(v) + " đồng";

    private static string Quantity(decimal q, string unit) =>
        Num(q, "#,##0.###") + " " + LiquidationV2Rules.UnitLabel(unit);

    /// <summary>PDF hợp đồng mua bán hạng mục thanh lý dựng trên máy chủ với phông Unicode nhúng (xem ContractPdfBuilder). V2 không có đặt cọc.</summary>
    internal static byte[] BuildPdf(LiquidationContract c, LiquidationContractParties p)
    {
        static PdfRun B(string? s) => new(s ?? "", Bold: true);
        static PdfRun I(string? s) => new(s ?? "", Italic: true);
        static string D(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        const string dots = "..............................";
        var inv = CultureInfo.InvariantCulture;
        var date = Vn(c.CreatedAt);
        var number = c.Number;
        var measured = c.PricingBasis == LiquidationV2Service.ConfirmedQuantityPricing;

        var pdf = new ContractPdfBuilder($"Hợp đồng mua bán {number}");
        pdf.Centered(B("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM"))
           .Centered(B("Độc lập – Tự do – Hạnh phúc"))
           .Title("HỢP ĐỒNG MUA BÁN HẠNG MỤC TÀI SẢN THANH LÝ")
           .Centered("Số: ", B(number))
           .Paragraph(I("– Căn cứ Bộ luật Dân sự năm 2015;"))
           .Paragraph(I($"– Căn cứ kết quả phiên trả giá theo hạng mục “{c.Title}” trên nền tảng RETRACK;"))
           .Paragraph(I("– Căn cứ nhu cầu và khả năng của hai bên."))
           .Paragraph($"Hôm nay, ngày {date.ToString("dd", inv)} tháng {date.ToString("MM", inv)} năm {date.ToString("yyyy", inv)}, hai bên gồm:")
           .Party([B("BÊN BÁN"), " (sau đây gọi là Bên A)"],
           [
               new("Ông/Bà", p.SellerName, true), new("Số CCCD/CMND hoặc Mã số thuế", dots), new("Địa chỉ thường trú/trụ sở", dots),
               new("Điện thoại", p.SellerPhone ?? "")
           ])
           .Party([B("BÊN MUA"), " (sau đây gọi là Bên B)"],
           [
               new("Đơn vị/Kho", p.DepotName, true), new("Địa chỉ", p.DepotAddress ?? ""),
               new("Mã số thuế", string.IsNullOrWhiteSpace(p.DepotTaxCode) ? dots : p.DepotTaxCode),
               new("Người đại diện", p.BuyerRepresentative, true), new("Điện thoại", p.BuyerPhone ?? "")
           ])
           .Paragraph("Hai bên thống nhất ký kết Hợp đồng mua bán hạng mục tài sản thanh lý (sau đây gọi là “Hợp đồng”) với các điều khoản sau:");

        pdf.Heading("Điều 1. Hàng hóa, số lượng và giá")
           .Paragraph("1.1. Bên A đồng ý bán và Bên B đồng ý mua các hạng mục mà Bên B đã trả giá cao nhất trong phiên “", B(c.Title), "” như sau:")
           .Table(["STT", "Hạng mục", "Số lượng", "Đơn giá (đồng)", "Thành tiền (đồng)"], [1.1, 5.9, 3.0, 3.2, 3.8], [false, false, true, true, true],
               c.Lines.Select((x, i) => new[]
               {
                   (i + 1).ToString(inv), x.Name, Quantity(x.Quantity, x.Unit),
                   Num(x.UnitPrice) + "/" + LiquidationV2Rules.UnitLabel(x.Unit), Num(x.Amount)
               }).ToList(),
               ["", "Tổng cộng", "", "", Num(c.Total)])
           .Paragraph("1.2. Tổng giá trị Hợp đồng: ", B(Money(c.Total)), " (Bằng chữ: ", I(VietnameseNumber.AmountInWords(c.Total)), ").")
           .Paragraph(measured
               ? "1.3. Số lượng trên là số cân/kiểm đếm bàn giao đã được Bên B gửi và Bên A xác nhận trên nền tảng; đơn giá là đơn giá trúng của từng hạng mục. Hao hụt sau khi Bên B phân loại không làm thay đổi giá trị Hợp đồng."
               : "1.3. Số lượng trên là số lượng Bên A đã công bố khi đăng phiên; đơn giá là đơn giá trúng của từng hạng mục. Giá trị Hợp đồng không điều chỉnh theo khối lượng cân được sau khi nhận hàng.")
           .Paragraph("1.4. Địa điểm giao nhận hàng: ", c.Address);

        pdf.Heading("Điều 2. Thanh toán")
           .Paragraph("2.1. Bên B thanh toán đủ giá trị Hợp đồng nêu tại Điều 1 trực tiếp cho Bên A (chuyển khoản hoặc phương thức khác do hai bên thỏa thuận) sau khi hai bên đã ký Hợp đồng này và trước khi Bên A bàn giao hàng. Hợp đồng này không có khoản đặt cọc.")
           .Paragraph("2.2. Bên B ghi rõ nội dung/tham chiếu giao dịch và báo trên nền tảng RETRACK; Bên A đối chiếu và xác nhận khi đã nhận đủ tiền. RETRACK không thu hộ, không giữ hộ và không thu phí trên khoản thanh toán này.");

        pdf.Heading("Điều 3. Giao nhận và thu gom")
           .Paragraph("3.1. Bên A bàn giao đủ các hạng mục tại Điều 1 cho Bên B sau khi đã nhận đủ tiền theo Điều 2.")
           .Paragraph("3.2. Bên B thu gom hết hàng chậm nhất vào ngày ", B(D(Vn(c.CollectionDeadline))), ".")
           .Paragraph("3.3. Điều kiện thu gom do Bên A công bố: ", c.CollectionTerms)
           .Paragraph("3.4. Việc bàn giao của Bên A và việc nhận đủ hàng của Bên B được mỗi bên xác nhận trên nền tảng RETRACK.");

        pdf.Heading("Điều 4. Quyền và nghĩa vụ của Bên A")
           .Paragraph("4.1. Cung cấp thông tin trung thực về hàng hóa; giữ nguyên hiện trạng hàng cho đến khi bàn giao.")
           .Paragraph("4.2. Tạo điều kiện để Bên B vào thu gom trong thời hạn Hợp đồng; xác nhận kịp thời việc đã nhận tiền và đã bàn giao.")
           .Paragraph("4.3. Nhận đủ tiền mua hàng theo Điều 2.");

        pdf.Heading("Điều 5. Quyền và nghĩa vụ của Bên B")
           .Paragraph("5.1. Thanh toán đúng số tiền theo Điều 2; thu gom hàng đúng thời hạn theo Điều 3.")
           .Paragraph("5.2. Tự chịu trách nhiệm tuân thủ quy định pháp luật về an toàn lao động, giao thông và bảo vệ môi trường khi tháo dỡ, vận chuyển và xử lý hàng.")
           .Paragraph("5.3. Nhận hàng đúng hạng mục, số lượng và hiện trạng đã khảo sát.");

        pdf.Heading("Điều 6. Vi phạm và bỏ mua")
           .Paragraph("Bên nào không thực hiện Hợp đồng có thể báo trên nền tảng để Admin RETRACK ghi nhận và xử lý theo quy trình của nền tảng. Nền tảng không tự phạt tiền và không chuyển hạng mục cho người trả giá khác; các thiệt hại phát sinh (nếu có) do hai bên tự thỏa thuận hoặc giải quyết theo Điều 8.");

        pdf.Heading("Điều 7. Vai trò của nền tảng RETRACK")
           .Paragraph("Nền tảng RETRACK chỉ ghi nhận kết quả phiên trả giá và xác nhận điện tử của hai bên; không phải là một bên của Hợp đồng, không giữ hộ tiền, không bảo lãnh và không xác minh giao dịch ngân hàng của hai bên.");

        pdf.Heading("Điều 8. Giải quyết tranh chấp")
           .Paragraph("Mọi tranh chấp phát sinh từ Hợp đồng được hai bên giải quyết trên tinh thần thương lượng, hòa giải. Nếu không đạt được thỏa thuận, tranh chấp được giải quyết tại Tòa án nhân dân có thẩm quyền theo quy định của pháp luật Việt Nam.");

        pdf.Heading("Điều 9. Hiệu lực và hình thức Hợp đồng")
           .Paragraph("9.1. Hợp đồng có hiệu lực kể từ thời điểm cả hai bên ký điện tử qua DocuSign (thời điểm ghi trong chứng nhận hoàn tất của DocuSign).")
           .Paragraph("9.2. Hợp đồng được lập dưới dạng thông điệp dữ liệu điện tử; bản tải từ nền tảng có giá trị như bản thể hiện của Hợp đồng điện tử.");

        pdf.Note($"Mã băm SHA-256 của nội dung: {c.Hash}")
           .Signatures(
               new PdfSignatureColumn("ĐẠI DIỆN BÊN A", "(Ký, ghi rõ họ tên)", p.SellerName, SellerAnchor),
               new PdfSignatureColumn("ĐẠI DIỆN BÊN B", "(Ký, ghi rõ họ tên)", p.BuyerRepresentative, BuyerAnchor))
           .Footer($"Hợp đồng số {number} • Mã thỏa thuận {c.AgreementId}");
        return pdf.Build();
    }

    [GeneratedRegex(@"envelope_?id""?\s*[:>]\s*""?([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})", RegexOptions.IgnoreCase)]
    private static partial Regex EnvelopeIdPattern();
}

/// <summary>Đọc số tiền VND thành chữ tiếng Việt, cùng quy tắc với frontend (utils/numberToWords.js).</summary>
public static class VietnameseNumber
{
    private static readonly string[] Digits = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];

    public static string AmountInWords(decimal amount)
    {
        var n = (long)Math.Round(amount, MidpointRounding.AwayFromZero);
        if (n < 0) return "";
        var text = $"{ReadInteger(n)} đồng";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string ReadTriple(long n, bool full)
    {
        var hundreds = n / 100; var tens = n % 100 / 10; var units = n % 10;
        var parts = new List<string>();
        if (hundreds > 0 || full) parts.Add($"{Digits[hundreds]} trăm");
        if (tens > 1)
        {
            parts.Add($"{Digits[tens]} mươi");
            if (units == 1) parts.Add("mốt");
            else if (units == 4) parts.Add("tư");
            else if (units == 5) parts.Add("lăm");
            else if (units > 0) parts.Add(Digits[units]);
        }
        else if (tens == 1)
        {
            parts.Add("mười");
            if (units == 5) parts.Add("lăm");
            else if (units > 0) parts.Add(Digits[units]);
        }
        else if (units > 0)
        {
            if (hundreds > 0 || full) parts.Add("lẻ");
            parts.Add(Digits[units]);
        }
        return string.Join(' ', parts);
    }

    private static string ReadInteger(long n)
    {
        if (n == 0) return "không";
        var billions = n / 1_000_000_000;
        var rest = n % 1_000_000_000;
        long[] groups = [rest / 1_000_000, rest % 1_000_000 / 1_000, rest % 1_000];
        string[] labels = ["triệu", "nghìn", ""];
        var output = new List<string>();
        if (billions > 0) output.Add($"{ReadInteger(billions)} tỷ");
        var started = billions > 0;
        for (var i = 0; i < 3; i++)
        {
            if (groups[i] == 0) continue;
            output.Add($"{ReadTriple(groups[i], started)} {labels[i]}".Trim());
            started = true;
        }
        return string.Join(' ', output);
    }
}
