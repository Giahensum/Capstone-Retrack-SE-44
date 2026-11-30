using System.Text;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace Retrack.API.Services.ESign;

/// <summary>Một đoạn chữ trong đoạn văn (đậm/nghiêng tùy chọn).</summary>
public sealed record PdfRun(string Text, bool Bold = false, bool Italic = false)
{
    public static implicit operator PdfRun(string text) => new(text);
}

/// <summary>Một cột chữ ký. <c>AnchorText</c> được in bằng chữ trắng 1pt để DocuSign đặt ô ký đúng chỗ.</summary>
public sealed record PdfSignatureColumn(string Title, string? Caption, string Name, string AnchorText);

/// <summary>Một dòng "nhãn: giá trị" trong khối thông tin các bên.</summary>
public sealed record PdfField(string Label, string Value, bool BoldValue = false);

/// <summary>
/// Dựng PDF A4 cho hợp đồng ngay trên máy chủ, nhúng phông Noto Serif (OFL) có đủ chữ tiếng Việt. Dùng thay cho HTML gửi DocuSign vì bộ đổi
/// HTML sang PDF của DocuSign làm hỏng ký tự ngoài Latin-1 (đ, ă, ơ, ư và mọi chữ có dấu như ạ, ệ, ồ, ợ).
/// Mô hình trung lập: tiêu đề, đoạn văn có chữ đậm/nghiêng, mục, khối bên, ghi chú, khối chữ ký hai cột, dòng chân trang.
/// </summary>
public sealed class ContractPdfBuilder
{
    public const string FontFamily = "Noto Serif";
    /// <summary>
    /// Phiên bản cách dựng tài liệu gửi DocuSign, đưa vào mã băm của hợp đồng. Đổi giá trị này (hoặc bố cục/nội dung PDF) thì mọi envelope CHƯA ký
    /// xong sẽ bị thay bằng envelope mới ở lần ký kế tiếp; envelope đã COMPLETED không bao giờ bị đụng tới.
    /// </summary>
    public const string RenderVersion = "pdf-v1";
    /// <summary>Mọi chuỗi mỏ neo DocuSign đang dùng; chữ do người dùng nhập không bao giờ được chứa chúng.</summary>
    private static readonly string[] ReservedAnchors = ["/kss/", "/ksb/", "/ksf/", "/ksd/"];

    private static readonly object Gate = new();
    private readonly Document document = new();
    private readonly Section section;

    public ContractPdfBuilder(string title)
    {
        EnsureFontResolver();
        document.Info.Title = title;
        document.Info.Author = "RETRACK";
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = FontFamily;
        normal.Font.Size = 11;
        normal.ParagraphFormat.LineSpacingRule = LineSpacingRule.AtLeast;
        normal.ParagraphFormat.LineSpacing = Unit.FromPoint(15);
        section = document.AddSection();
        var page = section.PageSetup;
        page.PageFormat = PageFormat.A4;
        page.Orientation = Orientation.Portrait;
        page.TopMargin = page.BottomMargin = page.LeftMargin = page.RightMargin = Unit.FromCentimeter(2);
    }

    // ------------------------------------------------------------------ nội dung
    /// <summary>Đoạn căn giữa (quốc hiệu, tiêu ngữ, số hợp đồng).</summary>
    public ContractPdfBuilder Centered(params PdfRun[] runs) => Add(runs, ParagraphAlignment.Center, 11, spaceAfter: 2);

    /// <summary>Tiêu đề lớn căn giữa.</summary>
    public ContractPdfBuilder Title(string text)
    {
        var p = section.AddParagraph();
        p.Format.Alignment = ParagraphAlignment.Center;
        p.Format.SpaceBefore = Unit.FromPoint(14);
        p.Format.SpaceAfter = Unit.FromPoint(2);
        p.Format.KeepWithNext = true;
        p.Format.LineSpacing = Unit.FromPoint(20);
        AddRuns(p, [new PdfRun(text, Bold: true)], 15);
        return this;
    }

    /// <summary>Mục (Điều ...): chữ đậm, luôn đi cùng đoạn ngay sau để không bị bỏ lẻ cuối trang.</summary>
    public ContractPdfBuilder Heading(string text)
    {
        var p = section.AddParagraph();
        p.Format.SpaceBefore = Unit.FromPoint(12);
        p.Format.SpaceAfter = Unit.FromPoint(3);
        p.Format.KeepWithNext = true;
        AddRuns(p, [new PdfRun(text, Bold: true)], 11.5);
        return this;
    }

    public ContractPdfBuilder Paragraph(params PdfRun[] runs) => Add(runs, ParagraphAlignment.Justify, 11, spaceAfter: 4);

    /// <summary>Khối thông tin một bên: dòng tiêu đề rồi các dòng "nhãn: giá trị", giữ liền trên một trang.</summary>
    public ContractPdfBuilder Party(PdfRun[] heading, IReadOnlyList<PdfField> fields)
    {
        var h = section.AddParagraph();
        h.Format.SpaceBefore = Unit.FromPoint(6);
        h.Format.SpaceAfter = Unit.FromPoint(2);
        h.Format.KeepWithNext = true;
        AddRuns(h, heading, 11);
        var p = section.AddParagraph();
        p.Format.SpaceAfter = Unit.FromPoint(4);
        p.Format.KeepTogether = true;
        for (var i = 0; i < fields.Count; i++)
        {
            if (i > 0) p.AddLineBreak();
            AddRuns(p, [new PdfRun(fields[i].Label + ": "), new PdfRun(fields[i].Value, Bold: fields[i].BoldValue)], 11);
        }
        return this;
    }

    /// <summary>
    /// Bảng có viền (danh sách hạng mục). Độ rộng cột tính bằng cm (tổng nên ≤ 17 cm, vừa khổ A4 trừ lề); dòng tiêu đề lặp lại khi sang trang;
    /// dòng tổng (nếu có) in đậm. Chữ trong ô cũng được lọc mỏ neo như mọi chữ khác.
    /// </summary>
    public ContractPdfBuilder Table(string[] headers, double[] widthsCm, bool[] alignRight, IReadOnlyList<string[]> rows, string[]? totalRow = null)
    {
        if (headers.Length != widthsCm.Length || headers.Length != alignRight.Length)
            throw new ArgumentException("Số cột của bảng không khớp.");
        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Colors.Gray;
        table.Rows.LeftIndent = 0;
        table.Format.SpaceBefore = Unit.FromPoint(2);
        table.Format.SpaceAfter = Unit.FromPoint(2);
        foreach (var w in widthsCm)
        {
            var column = table.AddColumn(Unit.FromCentimeter(w));
            column.LeftPadding = column.RightPadding = Unit.FromPoint(3);
        }

        void AddRow(string[] cells, bool bold, bool heading)
        {
            var row = table.AddRow();
            row.TopPadding = row.BottomPadding = Unit.FromPoint(2);
            if (heading) { row.HeadingFormat = true; row.Shading.Color = Colors.WhiteSmoke; }
            for (var i = 0; i < headers.Length; i++)
            {
                var p = row.Cells[i].AddParagraph();
                p.Format.Alignment = heading ? ParagraphAlignment.Center : alignRight[i] ? ParagraphAlignment.Right : ParagraphAlignment.Left;
                p.Format.LineSpacingRule = LineSpacingRule.AtLeast;
                p.Format.LineSpacing = Unit.FromPoint(12);
                AddRuns(p, [new PdfRun(i < cells.Length ? cells[i] : "", Bold: bold)], 9.5);
            }
        }

        AddRow(headers, true, true);
        foreach (var r in rows) AddRow(r, false, false);
        if (totalRow != null) AddRow(totalRow, true, false);
        section.AddParagraph().Format.SpaceAfter = Unit.FromPoint(4);
        return this;
    }

    /// <summary>Ghi chú nhỏ màu xám (mã băm nội dung).</summary>
    public ContractPdfBuilder Note(string text)
    {
        var p = section.AddParagraph();
        p.Format.SpaceBefore = Unit.FromPoint(8);
        p.Format.SpaceAfter = Unit.FromPoint(2);
        p.Format.KeepWithNext = true; // đi cùng khối chữ ký
        p.Format.LineSpacing = Unit.FromPoint(11);
        AddRuns(p, [text], 8.5, Colors.Gray, breakLongWords: false);
        return this;
    }

    /// <summary>
    /// Khối chữ ký hai cột, không bao giờ bị cắt đôi giữa hai trang. Dưới tiêu đề cột chừa khoảng trống cao 3 cm cho ô ký của DocuSign;
    /// mỏ neo (chữ trắng 1pt) nằm ở đầu khoảng trống, ô ký rơi vào khoảng trống đó, tên người ký in dưới cùng.
    /// </summary>
    public ContractPdfBuilder Signatures(PdfSignatureColumn left, PdfSignatureColumn right)
    {
        var table = section.AddTable();
        table.Borders.Visible = false;
        table.Format.KeepTogether = true;
        var half = Unit.FromCentimeter(8.5);
        table.AddColumn(half);
        table.AddColumn(half);
        table.Rows.LeftIndent = 0;

        var titles = table.AddRow();
        titles.KeepWith = 2; // tiêu đề + khoảng trống + tên luôn cùng một trang
        titles.Format.SpaceBefore = Unit.FromPoint(20);
        var gap = table.AddRow();
        gap.HeightRule = RowHeightRule.Exactly;
        gap.Height = Unit.FromCentimeter(3);
        gap.KeepWith = 1;
        var names = table.AddRow();

        PdfSignatureColumn[] columns = [left, right];
        for (var i = 0; i < 2; i++)
        {
            var c = columns[i];
            var t = titles.Cells[i].AddParagraph();
            t.Format.Alignment = ParagraphAlignment.Center;
            t.Format.KeepWithNext = true;
            AddRuns(t, [new PdfRun(c.Title, Bold: true)], 11);
            if (!string.IsNullOrWhiteSpace(c.Caption))
            {
                var cap = titles.Cells[i].AddParagraph();
                cap.Format.Alignment = ParagraphAlignment.Center;
                cap.Format.KeepWithNext = true;
                AddRuns(cap, [new PdfRun(c.Caption!, Italic: true)], 10);
            }
            // Mỏ neo DocuSign: chữ trắng 1pt trong lớp văn bản của PDF, đặt ở đầu khoảng trống 3 cm.
            var a = gap.Cells[i].AddParagraph();
            a.Format.Alignment = ParagraphAlignment.Center;
            a.Format.SpaceBefore = Unit.FromPoint(2);
            a.Format.LineSpacingRule = LineSpacingRule.Exactly;
            a.Format.LineSpacing = Unit.FromPoint(2);
            var anchor = a.AddFormattedText(c.AnchorText);
            anchor.Font.Size = 1;
            anchor.Font.Color = Colors.White;
            var n = names.Cells[i].AddParagraph();
            n.Format.Alignment = ParagraphAlignment.Center;
            AddRuns(n, [new PdfRun(c.Name, Bold: true)], 11);
        }
        return this;
    }

    /// <summary>Dòng chân trang cuối hợp đồng, căn giữa, chữ nhỏ màu xám.</summary>
    public ContractPdfBuilder Footer(string text)
    {
        var p = section.AddParagraph();
        p.Format.SpaceBefore = Unit.FromPoint(14);
        p.Format.Alignment = ParagraphAlignment.Center;
        p.Format.LineSpacing = Unit.FromPoint(11);
        AddRuns(p, [text], 8.5, Colors.Gray, breakLongWords: false);
        return this;
    }

    public byte[] Build()
    {
        lock (Gate)
        {
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            using var ms = new MemoryStream();
            renderer.PdfDocument.Save(ms, false);
            return ms.ToArray();
        }
    }

    // ------------------------------------------------------------------ nội bộ
    private ContractPdfBuilder Add(PdfRun[] runs, ParagraphAlignment align, double size, double spaceAfter)
    {
        var p = section.AddParagraph();
        // Đoạn có xuống dòng cứng (nội dung người dùng nhập) căn trái: căn đều sẽ kéo giãn dòng ngay trước chỗ xuống dòng.
        p.Format.Alignment = align == ParagraphAlignment.Justify && runs.Any(r => r.Text.Contains('\n')) ?ParagraphAlignment.Left : align;
        p.Format.SpaceAfter = Unit.FromPoint(spaceAfter);
        p.Format.KeepTogether = true; // đoạn ngắn không bị cắt đôi trang
        AddRuns(p, runs, size);
        return this;
    }

    private static void AddRuns(Paragraph p, IReadOnlyList<PdfRun> runs, double size, Color? color = null, bool breakLongWords = true)
    {
        foreach (var run in runs)
        {
            var lines = Sanitize(run.Text, breakLongWords).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) p.AddLineBreak();
                if (lines[i].Length == 0) continue;
                var format = (TextFormat)0;
                if (run.Bold) format |= TextFormat.Bold;
                if (run.Italic) format |= TextFormat.Italic;
                var ft = format == 0 ? p.AddFormattedText(lines[i]) : p.AddFormattedText(lines[i], format);
                ft.Font.Size = size;
                if (color is { } c) ft.Font.Color = c;
            }
        }
    }

    /// <summary>
    /// Bỏ mọi chuỗi mỏ neo khỏi chữ người dùng (lặp tới khi hết, vì bỏ một chuỗi có thể ghép ra chuỗi khác) và ngắt các từ dài bất thường
    /// (không có dấu cách, dài hơn 45 ký tự) để không tràn lề; ký tự điều khiển được loại.
    /// </summary>
    internal static string Sanitize(string? text, bool breakLongWords = true)
    {
        var s = text ?? "";
        bool changed;
        do
        {
            changed = false;
            foreach (var anchor in ReservedAnchors)
            {
                if (s.Contains(anchor, StringComparison.Ordinal)) { s = s.Replace(anchor, "", StringComparison.Ordinal); changed = true; }
            }
        } while (changed);

        var sb = new StringBuilder(s.Length + 8);
        var run = 0;
        foreach (var ch in s)
        {
            if (char.IsControl(ch) && ch is not ('\n' or '\r')) continue;
            if (char.IsWhiteSpace(ch)) run = 0;
            else if (breakLongWords && ++run > 45) { sb.Append(' '); run = 1; }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ phông
    private static void EnsureFontResolver()
    {
        lock (Gate)
        {
            if (GlobalFontSettings.FontResolver is NotoSerifResolver) return;
            GlobalFontSettings.FontResolver = new NotoSerifResolver();
        }
    }

    /// <summary>Phân giải mọi yêu cầu phông về bốn tệp Noto Serif đóng kèm ứng dụng (Assets/Fonts).</summary>
    private sealed class NotoSerifResolver : IFontResolver
    {
        private static readonly Dictionary<string, byte[]> Cache = [];

        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
            new(isBold ? (isItalic ? "NotoSerif-BoldItalic" : "NotoSerif-Bold") : (isItalic ? "NotoSerif-Italic" : "NotoSerif-Regular"));

        public byte[]? GetFont(string faceName)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(faceName, out var bytes)) return bytes;
                var file = faceName + ".ttf";
                foreach (var dir in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(typeof(ContractPdfBuilder).Assembly.Location) ?? "" })
                {
                    var path = Path.Combine(dir, "Assets", "Fonts", file);
                    if (File.Exists(path)) return Cache[faceName] = File.ReadAllBytes(path);
                }
                throw new FileNotFoundException($"Thiếu tệp phông {file} trong Assets/Fonts; không thể tạo PDF hợp đồng.");
            }
        }
    }
}
