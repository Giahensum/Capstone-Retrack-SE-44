namespace Retrack.API.Services.ESign;

/// <summary>
/// Địa chỉ DocuSign đưa người ký quay lại giao diện. Chủ kho có thể có nhiều kho nên địa chỉ của chủ kho luôn kèm
/// <c>depotId</c> (kho của hợp đồng/thỏa thuận) để giao diện mở lại đúng kho, không rơi về kho khác sau khi ký xong.
/// <c>depotId</c> chỉ là gợi ý cho giao diện: giao diện chỉ nhận khi nó thuộc danh sách kho của chủ kho, và mọi API ký vẫn tự kiểm tra quyền sở hữu kho.
/// </summary>
public static class EsignReturnUrls
{
    private static string Base(string? frontendUrl) => (string.IsNullOrWhiteSpace(frontendUrl) ? "http://localhost:5173" : frontendUrl).TrimEnd('/');

    /// <summary>Hợp đồng hợp tác nhà máy – chủ vựa: nhà máy về trang nhà máy, chủ vựa về tab hợp đồng của đúng kho.</summary>
    public static string Partnership(string? frontendUrl, bool factory, Guid partnershipId, Guid depotId) => factory
        ? $"{Base(frontendUrl)}/factory/?esign=return&partnership={partnershipId}"
        : $"{Base(frontendUrl)}/depot/partners?tab=requests&depotId={depotId}&esign=return&partnership={partnershipId}";

    /// <summary>Thỏa thuận thanh lý V2: Seller về chi tiết phiên, chủ kho mua về danh sách "Đang mua" của đúng kho đã mua.</summary>
    public static string Liquidation(string? frontendUrl, bool seller, Guid lotId, Guid agreementId, Guid depotId) => seller
        ? $"{Base(frontendUrl)}/seller/liquidations/v2/{lotId}?esign=return&agreement={agreementId}"
        : $"{Base(frontendUrl)}/depot/liquidations?view=PURCHASES&campaignId={lotId}&depotId={depotId}&esign=return&agreement={agreementId}";
}
