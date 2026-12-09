namespace Retrack.API.Services.Liquidation;

/// <summary>Điều kiện đấu giá hai bên cùng xác nhận (hiển thị trên form và gửi qua email). Đổi nội dung thì tăng <see cref="Version"/>.</summary>
public static class LiquidationTerms
{
    public const string Version = "2026-12";

    public static readonly IReadOnlyList<string> ForSeller =
    [
        "Thông tin, ảnh và số lượng hạng mục bạn đăng phải đúng thực tế; giá khởi điểm và bước giá không đổi sau khi đăng.",
        "Phiên đóng đúng giờ đã đặt, không gia hạn. Giá trả cao nhất tại thời điểm đóng là giá trúng.",
        "Bạn không được hủy hoặc bỏ phiên sau khi đã có kho trả giá; bỏ ngang có thể bị hạn chế đăng phiên mới.",
        "Bạn phải để kho trúng thu gom đúng lịch hẹn trong thời hạn thu gom đã đặt.",
        "RETRACK không thu phí hay giữ hộ tiền; hai bên tự thanh toán theo thỏa thuận đã ký.",
    ];

    public static readonly IReadOnlyList<string> ForDepot =
    [
        "Bạn đã đọc mô tả, ảnh và hiện trạng của phiên, và hiểu rằng hàng được thanh lý theo hiện trạng.",
        "Giá bạn trả có giá trị ràng buộc; không rút giá sau khi đã gửi.",
        "Nếu trúng, bạn phải ký thỏa thuận, thu gom và thanh toán đúng hạn thu gom của phiên.",
        "Một chủ kho chỉ dùng một kho cho mỗi phiên.",
        "RETRACK không thu phí hay giữ hộ tiền; hai bên tự thanh toán theo thỏa thuận đã ký.",
    ];

    public static string SellerSubject(string title) => $"[ReTrack] Điều kiện đấu giá phiên \"{title}\"";
    public static string SellerHeadline(string title) => $"Phiên thanh lý \"{title}\" đã được đăng. Bạn đã đồng ý các điều kiện sau (phiên bản {Version}):";
    public static string DepotSubject(string title) => $"[ReTrack] Xác nhận tham gia phiên \"{title}\"";
    public static string DepotHeadline(string title) => $"Bạn đã đăng ký tham gia phiên thanh lý \"{title}\" và đồng ý các điều kiện sau (phiên bản {Version}):";
}
