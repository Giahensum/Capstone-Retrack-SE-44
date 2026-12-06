namespace Retrack.API.DTOs.Admin;

/// <summary>Quy tắc dùng chung cho Trung tâm xác minh của Admin.</summary>
public static class AdminVerificationRules
{
    // Hồ sơ chờ duyệt quá mốc này được gắn nhãn "Chờ lâu" (frontend dùng cùng mốc 3 ngày).
    public static readonly TimeSpan OverdueAfter = TimeSpan.FromDays(3);
    public const int HistoryLimit = 20;
    public const int SearchMaxLength = 255;

    // Mẫu ILike khớp chuỗi con; ký tự đại diện do người dùng gõ được hiểu theo nghĩa đen.
    public static string ContainsPattern(string search) =>
        "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}

public sealed record VerificationSummaryDto(int Pending, int Approved, int Rejected, int Total, int Overdue);

public sealed record VerificationHistoryDto(Guid Id, string Status, DateTime? SubmittedAt, DateTime? ReviewedAt,
    string? ReviewedByName, string? Reason);
