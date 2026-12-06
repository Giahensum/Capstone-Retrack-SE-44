using System.Globalization;
using System.Text;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Services.Admin;

/// <summary>Dựng CSV nhật ký (UTF-8 có BOM để Excel đọc đúng tiếng Việt), chống chèn công thức.</summary>
public static class AdminAuditCsv
{
    // Excel giới hạn 32767 ký tự mỗi ô.
    private const int MaxCellLength = 32_000;

    public static readonly string[] Headers =
    {
        "Thời gian (giờ Việt Nam)", "Người thực hiện", "Mã người thực hiện", "Hành động",
        "Đối tượng", "Mã đối tượng", "Dữ liệu cũ", "Dữ liệu mới"
    };

    /// <summary>Nhận các dòng đã che dữ liệu nhạy cảm.</summary>
    public static byte[] Build(IEnumerable<AuditLogDto> rows)
    {
        var csv = new StringBuilder();
        AppendLine(csv, Headers);
        foreach (var row in rows)
            AppendLine(csv, new[]
            {
                row.CreatedAt.AddHours(7).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                row.UserName ?? "Hệ thống",
                row.UserId?.ToString(),
                row.Action,
                row.EntityName,
                row.EntityId?.ToString(),
                row.OldData,
                row.NewData
            });
        var encoding = new UTF8Encoding(true);
        return encoding.GetPreamble().Concat(encoding.GetBytes(csv.ToString())).ToArray();
    }

    private static void AppendLine(StringBuilder csv, IEnumerable<string?> cells) =>
        csv.Append(string.Join(',', cells.Select(Cell))).Append("\r\n");

    /// <summary>
    /// Luôn bọc ngoặc kép. Ô bắt đầu bằng = + - @ (kể cả sau khoảng trắng, hoặc dạng toàn chiều rộng),
    /// tab hay xuống dòng được thêm dấu nháy đơn để bảng tính không thực thi như công thức.
    /// </summary>
    public static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0)
        {
            var lead = text.TrimStart();
            if (text[0] is '\t' or '\r' or '\n' || (lead.Length > 0 && lead[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠'))
                text = "'" + text;
        }
        if (text.Length > MaxCellLength) text = text[..MaxCellLength] + "… (đã cắt)";
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
