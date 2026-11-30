using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Retrack.API.Models;
using Retrack.API.Services.ESign;
using UglyToad.PdfPig;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>Đọc lại văn bản trong lớp text của PDF (giống cách DocuSign tìm mỏ neo): các từ nối bằng một dấu cách, giữa các trang là xuống dòng.</summary>
public static class PdfText
{
    public static string Extract(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return string.Join("\n", doc.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))));
    }
}

public sealed class ContractPdfTests
{
    private const string AllVietnamese = "àáâãèéêìíòóôõùúýăđĩũơưạảấầẩẫậắằẳẵặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵỷỹ" +
                                         "ÀÁÂÃÈÉÊÌÍÒÓÔÕÙÚÝĂĐĨŨƠƯẠẢẤẦẨẪẬẮẰẲẴẶẸẺẼẾỀỂỄỆỈỊỌỎỐỒỔỖỘỚỜỞỠỢỤỦỨỪỬỮỰỲỴỶỸ";

    private static string FontDir => Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");

    // ------------------------------------------------------------------ phông
    [Theory]
    [InlineData("NotoSerif-Regular.ttf")]
    [InlineData("NotoSerif-Bold.ttf")]
    [InlineData("NotoSerif-Italic.ttf")]
    [InlineData("NotoSerif-BoldItalic.ttf")]
    public void Bundled_fonts_have_every_vietnamese_letter_and_the_typographic_punctuation(string file)
    {
        var cmap = TrueTypeCmap.Read(File.ReadAllBytes(Path.Combine(FontDir, file)));
        var wanted = AllVietnamese + "–•“”‘’…·";
        var missing = wanted.Where(c => !cmap.Contains(c)).ToArray();
        Assert.True(missing.Length == 0, $"{file} thiếu glyph: {new string(missing)}");
    }

    [Fact]
    public void Font_license_ships_next_to_the_fonts()
    {
        Assert.Contains("SIL OPEN FONT LICENSE", File.ReadAllText(Path.Combine(FontDir, "OFL.txt")));
    }

    // ------------------------------------------------------------------ bộ dựng
    private static byte[] Simple(string body, string name = "Nguyễn Thị Lan")
    {
        var b = new ContractPdfBuilder("Thử");
        b.Title("HỢP ĐỒNG THỬ").Heading("Điều 1. Thử").Paragraph(body).Note("Mã băm: abc")
         .Signatures(new("ĐẠI DIỆN BÊN A", "(Ký, ghi rõ họ tên)", name, "/kss/"), new("ĐẠI DIỆN BÊN B", "(Ký, ghi rõ họ tên)", "Ngô Sỹ Giá", "/ksb/"))
         .Footer("Chân trang thử");
        return b.Build();
    }

    [Fact]
    public void Every_vietnamese_letter_is_extracted_exactly_and_the_pdf_is_a_valid_a4_document()
    {
        var pdf = Simple("Tiếng Việt: " + string.Join(" ", AllVietnamese.Chunk(10).Select(c => new string(c))));
        using var doc = PdfDocument.Open(pdf);
        var page = doc.GetPage(1);
        Assert.InRange(page.Width, 594, 596);
        Assert.InRange(page.Height, 841, 843);
        var text = PdfText.Extract(pdf);
        foreach (var letter in AllVietnamese) Assert.Contains(letter, text);
        Assert.DoesNotContain('?', text);
        Assert.Contains("Nguyễn Thị Lan", text);
        Assert.Contains("Ngô Sỹ Giá", text);
        Assert.Contains("ĐẠI DIỆN BÊN A", text);
    }

    [Fact]
    public void Fonts_are_embedded_and_no_standard_font_is_referenced()
    {
        var raw = Encoding.Latin1.GetString(Simple("Chữ đậm và nghiêng"));
        Assert.True(Regex.Matches(raw, "/FontFile2").Count >= 1, "Phải nhúng phông TrueType (FontFile2).");
        Assert.Matches(@"/BaseFont\s*/[A-Z]{6}\+Noto#20Serif", raw); // phông con (subset) của Noto Serif
        Assert.DoesNotContain("/Helvetica", raw);
        Assert.DoesNotContain("/Times-Roman", raw);
        using var doc = PdfDocument.Open(Encoding.Latin1.GetBytes(raw));
        var names = doc.GetPage(1).Letters.Select(l => l.FontName).Distinct().ToList();
        Assert.All(names, n => Assert.Contains("NotoSerif", n.Replace(" ", "")));
    }

    [Fact]
    public void Each_anchor_appears_exactly_once_and_user_text_cannot_inject_more()
    {
        var hostile = "Nội thất /kss/ /ksb/ /ksf/ /ksd/ và /k/kss/ss/ rồi /ksb/";
        var b = new ContractPdfBuilder("Thử");
        b.Paragraph(hostile).Paragraph(new PdfRun(hostile, Bold: true), new PdfRun(hostile, Italic: true)).Note(hostile)
         .Signatures(new("A", "/ksd/", "Tên /kss/ người ký", "/kss/"), new("B", null, "Tên /ksb/", "/ksb/")).Footer(hostile);
        var text = PdfText.Extract(b.Build());
        Assert.Equal(1, Regex.Matches(text, "/kss/").Count);
        Assert.Equal(1, Regex.Matches(text, "/ksb/").Count);
        Assert.Equal(0, Regex.Matches(text, "/ksf/").Count);
        Assert.Equal(0, Regex.Matches(text, "/ksd/").Count);
    }

    [Fact]
    public void Anchors_are_tiny_white_text_placed_above_a_three_centimetre_gap_over_the_signer_names()
    {
        using var doc = PdfDocument.Open(Simple("Nội dung ngắn."));
        var page = doc.GetPage(1);
        var anchors = page.Letters.Where(l => l.Value is "/" or "k" or "s" or "b").Where(l => l.PointSize < 2).ToList();
        Assert.NotEmpty(anchors);
        Assert.All(anchors, l => Assert.Equal(1, l.PointSize, 1));
        Assert.All(anchors, l => Assert.Equal(1.0, (double)l.Color.ToRGBValues().r, 3)); // trắng
        var anchorY = page.GetWords().First(w => w.Text == "/kss/").BoundingBox.Bottom;
        var nameTop = page.GetWords().First(w => w.Text == "Lan").BoundingBox.Top;
        Assert.True(anchorY - nameTop >= 70, $"Khoảng trống cho chữ ký chỉ {anchorY - nameTop:0}pt, cần >= ~85pt (3 cm).");
    }

    [Fact]
    public void Very_long_text_flows_over_pages_and_the_signature_block_never_splits()
    {
        var long1 = string.Concat(Enumerable.Repeat("Toàn bộ nội thất, thiết bị điện lạnh, ống đồng, sắt thép phế liệu của khách sạn được mô tả đầy đủ. ", 40));
        var b = new ContractPdfBuilder("Thử");
        for (var i = 1; i <= 25; i++) b.Heading($"Điều {i}. Điều khoản dài").Paragraph(long1 + "\n" + long1);
        b.Paragraph(new string('Đ', 400)); // một từ rất dài không có dấu cách
        b.Note("Mã băm").Signatures(new("ĐẠI DIỆN BÊN A", "(Ký, ghi rõ họ tên)", "Nguyễn Thị Lan", "/kss/"), new("ĐẠI DIỆN BÊN B", null, "Ngô Sỹ Giá", "/ksb/")).Footer("Chân trang");
        using var doc = PdfDocument.Open(b.Build());
        Assert.True(doc.NumberOfPages >= 5);
        var pagesWithAnchor = doc.GetPages().Where(p => p.GetWords().Any(w => w.Text is "/kss/" or "/ksb/")).Select(p => p.Number).Distinct().ToList();
        Assert.Single(pagesWithAnchor);
        var last = doc.GetPage(pagesWithAnchor[0]);
        var words = last.GetWords().Select(w => w.Text).ToList();
        Assert.Contains("ĐẠI", words); Assert.Contains("Lan", words); Assert.Contains("Giá", words);
        // Không từ nào tràn ra ngoài lề phải (A4 rộng 595pt, lề 2 cm = 56.7pt).
        foreach (var p in doc.GetPages()) Assert.All(p.GetWords(), w => Assert.True(w.BoundingBox.Right <= 595.3 - 50, $"Tràn lề: {w.Text}"));
    }

    // ------------------------------------------------------------------ hai hợp đồng thật
    public static LiquidationContract SampleContract(string terms, string itemName = "Sắt vụn lẫn tạp") => new(
        Guid.Parse("a1b2c3d4-0000-4000-8000-123456789abc"), Guid.Parse("b1b2c3d4-0000-4000-8000-123456789abc"),
        Guid.Parse("c1b2c3d4-0000-4000-8000-123456789abc"), Guid.Parse("d1b2c3d4-0000-4000-8000-123456789abc"),
        new DateTime(2026, 11, 18, 5, 0, 0, DateTimeKind.Utc), "Thanh lý nội thất khách sạn Hồng Ngọc – Đà Nẵng", terms,
        "12 Nguyễn Văn Linh, Hải Châu, Đà Nẵng", new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), "CONFIRMED_HANDOVER_QUANTITY",
        [new(itemName, "kg", 1250.5m, 3200, 4_001_600), new("Tivi CRT cũ", "cai", 2, 55_000, 110_000)], 4_111_600);

    public static LiquidationContractParties SampleParties() => new("Nguyễn Thị Lan", "0905123456", "Ngô Sỹ Giá", "0935987654",
        "Kho Phế Liệu Ngô Sỹ Giá", "45 Trần Cao Vân, Thanh Khê, Đà Nẵng", "0401234567");

    [Fact]
    public void Liquidation_contract_pdf_has_exact_vietnamese_text_items_one_anchor_each_and_embedded_fonts()
    {
        var pdf = LiquidationEsignService.BuildPdf(SampleContract("Thu gom trong 10 ngày, không bao gồm thang máy /kss/ và /ksb/."), SampleParties());
        var text = PdfText.Extract(pdf);
        foreach (var expected in new[]
                 {
                     "HỢP ĐỒNG MUA BÁN HẠNG MỤC TÀI SẢN THANH LÝ", "Điều 1. Hàng hóa, số lượng và giá", "Sắt vụn lẫn tạp", "1.250,5 kg", "3.200/kg", "4.001.600",
                     "Tivi CRT cũ", "2 cái", "55.000/cái", "110.000", "Tổng cộng", "4.111.600 đồng", "Bốn triệu một trăm mười một nghìn sáu trăm đồng",
                     "không có khoản đặt cọc", "Nguyễn Thị Lan", "Ngô Sỹ Giá", "Độc lập – Tự do – Hạnh phúc", "Điều 9. Hiệu lực và hình thức Hợp đồng",
                     "SHA-256 của nội dung", "ĐẠI DIỆN BÊN B", "Hồng Ngọc – Đà Nẵng", "Bên B thu gom hết hàng chậm nhất vào ngày 20/12/2026",
                     "ngày 18 tháng 11 năm 2026", "HDTL-20261118-A1B2C3"
                 })
            Assert.Contains(expected, text);
        // V2 không có cọc: không được còn điều khoản/tiền đặt cọc kiểu V1.
        Assert.DoesNotContain("tiền đặt cọc", text);
        Assert.DoesNotContain('?', text);
        Assert.Equal(1, Regex.Matches(text, "/kss/").Count);
        Assert.Equal(1, Regex.Matches(text, "/ksb/").Count);
        Assert.Contains("/FontFile2", Encoding.Latin1.GetString(pdf));
    }

    [Fact]
    public void Liquidation_contract_hash_changes_when_items_price_or_terms_change_but_not_otherwise()
    {
        var a = SampleContract("Thu gom trong giờ hành chính.");
        Assert.Equal(a.Hash, (a with { }).Hash);
        Assert.NotEqual(a.Hash, (a with { Total = a.Total + 1 }).Hash);
        Assert.NotEqual(a.Hash, (a with { CollectionTerms = "Thu gom ban đêm." }).Hash);
        Assert.NotEqual(a.Hash, SampleContract("Thu gom trong giờ hành chính.", "Sắt vụn sạch").Hash);
        Assert.NotEqual(a.Hash, (a with { Lines = [a.Lines[0] with { Quantity = 1200 }, a.Lines[1]] }).Hash);
    }

    [Fact]
    public void Partnership_contract_pdf_has_exact_vietnamese_text_one_anchor_each_and_embedded_fonts()
    {
        var factory = new Factory { Name = "Nhà máy Tái chế Hòa Khánh", Address = "Lô 5, KCN Hòa Khánh, Liên Chiểu, Đà Nẵng", TaxCode = "0400111222", Owner = new User { FullName = "Trần Quốc Đạt" } };
        var depot = new Depot { Name = "Kho Phế Liệu Ngô Sỹ Giá", Address = "45 Trần Cao Vân, Thanh Khê, Đà Nẵng", Owner = new User { FullName = "Ngô Sỹ Giá" } };
        var p = new FactoryDepotPartnership
        {
            Factory = factory, Depot = depot, ContractCode = "HD-2026-0007", ContractVersion = 2, ContractTermsHash = new string('a', 64),
            ContractExpiresAt = new DateTime(2027, 11, 18, 0, 0, 0, DateTimeKind.Utc),
            ContractTerms = "1. Vựa cung cấp phế liệu nhựa PET, HDPE đạt chuẩn đã phân loại.\n2. Nhà máy thanh toán trong vòng 7 ngày kể từ khi nghiệm thu; bằng chuyển khoản.\n3. Hai bên giải quyết tranh chấp theo pháp luật Việt Nam. /ksf/ /ksd/"
        };
        var pdf = FactoryContractPdf(p);
        var text = PdfText.Extract(pdf);
        foreach (var expected in new[] { "CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", "HỢP ĐỒNG HỢP TÁC THU MUA NGUYÊN LIỆU TÁI CHẾ", "Trần Quốc Đạt", "Ngô Sỹ Giá", "đến hết ngày 18/11/2027", "bằng chuyển khoản", "pháp luật Việt Nam", "Nhà máy Tái chế Hòa Khánh", "Phiên bản 2", "BÊN MUA (NHÀ MÁY)", "BÊN CUNG CẤP (CHỦ VỰA)", "Điều 1", "Điều 2. Hiệu lực và hình thức hợp đồng" })
            Assert.Contains(expected, text);
        Assert.DoesNotContain('?', text);
        Assert.Equal(1, Regex.Matches(text, "/ksf/").Count);
        Assert.Equal(1, Regex.Matches(text, "/ksd/").Count);
        Assert.Contains("/FontFile2", Encoding.Latin1.GetString(pdf));
    }

    private static byte[] FactoryContractPdf(FactoryDepotPartnership p) => ContractEsignService.BuildPdf(p);

    /// <summary>Chỉ để xem bằng mắt: đặt RETRACK_SAMPLE_PDF_DIR để ghi hai PDF mẫu (mặc định không ghi tệp nào).</summary>
    [Fact]
    public void Optionally_write_sample_pdfs_for_visual_review()
    {
        var dir = Environment.GetEnvironmentVariable("RETRACK_SAMPLE_PDF_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        var scope = string.Join("\n", Enumerable.Range(1, 6).Select(i => $"{i}. Toàn bộ nội thất, thiết bị điện lạnh, ống đồng, sắt thép phế liệu ở tầng {i}; hàng được giữ nguyên hiện trạng, không bao gồm thang máy."));
        var terms = "Bên B nộp đủ tiền trước khi vận chuyển; thu gom bằng xe tải có bạt che, đảm bảo vệ sinh môi trường và an toàn lao động.\nLiên hệ anh Ngô Sỹ Giá để hẹn giờ vào kho.";
        File.WriteAllBytes(Path.Combine(dir, "hop-dong-mua-ban-thanh-ly.pdf"), LiquidationEsignService.BuildPdf(SampleContract(terms + "\n" + scope), SampleParties()));
        var factory = new Factory { Name = "Nhà máy Tái chế Hòa Khánh", Address = "Lô 5, KCN Hòa Khánh, Liên Chiểu, Đà Nẵng", TaxCode = "0400111222", Owner = new User { FullName = "Trần Quốc Đạt" } };
        var depot = new Depot { Name = "Kho Phế Liệu Ngô Sỹ Giá", Address = "45 Trần Cao Vân, Thanh Khê, Đà Nẵng", Owner = new User { FullName = "Ngô Sỹ Giá" } };
        var longTerms = string.Join("\n", Enumerable.Range(1, 14).Select(i => $"Điều {i}. Vựa cung cấp phế liệu nhựa PET, HDPE đã phân loại, đạt chuẩn chất lượng; nhà máy nghiệm thu, thanh toán bằng chuyển khoản trong vòng 7 ngày; mọi tranh chấp giải quyết theo pháp luật Việt Nam ở tòa án có thẩm quyền.\n(đặc biệt: đạt, ướt, ẩm, lẫn tạp chất, bao bì, ữ ự ỹ ẳ ẵ ặ ỡ ợ)"));
        File.WriteAllBytes(Path.Combine(dir, "hop-dong-hop-tac.pdf"), ContractEsignService.BuildPdf(new FactoryDepotPartnership
        {
            Factory = factory, Depot = depot, ContractCode = "HD-2026-0007", ContractVersion = 1, ContractTermsHash = new string('a', 64),
            ContractExpiresAt = new DateTime(2027, 11, 18, 0, 0, 0, DateTimeKind.Utc), ContractTerms = longTerms
        }));
    }
}

/// <summary>Đọc bảng cmap (định dạng 4 và 12) của tệp TrueType để biết phông có glyph cho ký tự nào.</summary>
internal sealed class TrueTypeCmap
{
    private readonly HashSet<int> codes = [];
    public bool Contains(char c) => codes.Contains(c);

    public static TrueTypeCmap Read(byte[] f)
    {
        var result = new TrueTypeCmap();
        int U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(o));
        uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(o));
        var tables = U16(4);
        var cmapOffset = -1;
        for (var i = 0; i < tables; i++)
        {
            var rec = 12 + i * 16;
            if (Encoding.ASCII.GetString(f, rec, 4) == "cmap") cmapOffset = (int)U32(rec + 8);
        }
        Assert.True(cmapOffset >= 0, "Không có bảng cmap.");
        var subtables = U16(cmapOffset + 2);
        for (var i = 0; i < subtables; i++)
        {
            var sub = cmapOffset + (int)U32(cmapOffset + 4 + i * 8 + 4);
            var format = U16(sub);
            if (format == 4)
            {
                var segX2 = U16(sub + 6);
                var ends = sub + 14; var starts = ends + segX2 + 2; var deltas = starts + segX2; var offsets = deltas + segX2;
                for (var s = 0; s < segX2 / 2; s++)
                {
                    int end = U16(ends + s * 2), start = U16(starts + s * 2), rangeOffset = U16(offsets + s * 2);
                    for (var c = start; c <= end && c < 0xFFFF; c++)
                    {
                        var glyph = rangeOffset == 0 ? (c + (short)U16(deltas + s * 2)) & 0xFFFF
                            : U16(offsets + s * 2 + rangeOffset + (c - start) * 2);
                        if (glyph != 0) result.codes.Add(c);
                    }
                }
            }
            else if (format == 12)
            {
                var groups = (int)U32(sub + 12);
                for (var g = 0; g < groups; g++)
                {
                    var o = sub + 16 + g * 12;
                    for (var c = U32(o); c <= U32(o + 4) && c < 0x10000; c++) result.codes.Add((int)c);
                }
            }
        }
        return result;
    }
}
