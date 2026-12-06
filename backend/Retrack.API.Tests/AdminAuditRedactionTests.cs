using System.Text;
using System.Text.Json;
using Retrack.API.DTOs;
using Retrack.API.Services;
using Xunit;
using Retrack.API.Services.Admin;
using Retrack.API.DTOs.Admin;

namespace Retrack.API.Tests;

public class AdminAuditRedactionTests
{
    private static JsonElement Redacted(string raw) => JsonDocument.Parse(AdminAuditRedactor.Redact(raw)!).RootElement.Clone();

    [Theory]
    [InlineData("password")] [InlineData("Password")] [InlineData("passwordHash")] [InlineData("password_hash")]
    [InlineData("ContractTermsHash")] [InlineData("refreshToken")] [InlineData("clientSecret")]
    [InlineData("apiKey")] [InlineData("API_KEY")] [InlineData("api-key")] [InlineData("ChecksumKey")]
    public void SecretKeysAreHidden(string key)
    {
        var result = AdminAuditRedactor.Redact($$"""{"{{key}}":"gia-tri-bi-mat","note":"giữ nguyên"}""")!;
        Assert.DoesNotContain("gia-tri-bi-mat", result);
        Assert.Contains("giữ nguyên", result);
        Assert.Equal("***", JsonDocument.Parse(result).RootElement.GetProperty(key).GetString());
    }

    [Fact]
    public void NestedObjectsArraysAndEmbeddedJsonAreRedacted()
    {
        var inner = JsonSerializer.Serialize(new { token = "bi-mat-long", ok = 1 });
        var raw = JsonSerializer.Serialize(new
        {
            items = new object[] { new { secret = new { value = "bi-mat-trong-doi-tuong" } } },
            snapshot = inner,
            hasPassword = true,
            tokenExpiresAt = (string?)null
        });
        var result = AdminAuditRedactor.Redact(raw)!;
        Assert.DoesNotContain("bi-mat", result);
        var root = Redacted(raw);
        Assert.Equal("***", root.GetProperty("items")[0].GetProperty("secret").GetString());
        Assert.True(root.GetProperty("hasPassword").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("tokenExpiresAt").ValueKind);
    }

    [Fact]
    public void BankAccountNumbersKeepOnlyLastFourDigits()
    {
        var root = Redacted("""
            {"AccountNumber":"9704001234567","bankAccountNumber":1900123456,"account":"****4321",
             "toAccountNumber":"12 34 56 7890","bankAccount":{"accountNumber":"555566667777","accountName":"NGUYEN VAN A"},
             "bin":"970400"}
            """);
        Assert.Equal("****4567", root.GetProperty("AccountNumber").GetString());
        Assert.Equal("****3456", root.GetProperty("bankAccountNumber").GetString());
        Assert.Equal("****4321", root.GetProperty("account").GetString());
        Assert.Equal("****7890", root.GetProperty("toAccountNumber").GetString());
        Assert.Equal("****7777", root.GetProperty("bankAccount").GetProperty("accountNumber").GetString());
        Assert.Equal("NGUYEN VAN A", root.GetProperty("bankAccount").GetProperty("accountName").GetString());
        Assert.Equal("970400", root.GetProperty("bin").GetString());
    }

    [Fact]
    public void ConfigKeyValuePairsAreRedactedByConfigName()
    {
        var result = AdminAuditRedactor.Redact("""[{"key":"payos.apiKey","value":"khoa-that"},{"key":"payout.provider","value":"SIMULATED"}]""")!;
        Assert.DoesNotContain("khoa-that", result);
        Assert.Contains("SIMULATED", result);
    }

    [Theory]
    [InlineData("Đăng nhập password=SieuMat123 rồi", "SieuMat123")]
    [InlineData("https://x.test/f.png?token=abcDEF987&v=1", "abcDEF987")]
    [InlineData("Authorization: Bearer abcdefgh12345678", "abcdefgh12345678")]
    [InlineData("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.chuky123456", "chuky123456")]
    [InlineData("""{"passwordHash":"$2a$11$abcdefghijklmnopqrstuuVwXyZ0123456789abcdefghijkl","x":""", "abcdefghijklmnopqrstu")]
    [InlineData("""{"accountNumber":"9704001234567","bị cắt""", "9704001234567")]
    [InlineData("Chuyển vào số tài khoản 9704001234567 của khách", "9704001234567")]
    public void PlainTextAndBrokenJsonAreScrubbed(string raw, string secret) =>
        Assert.DoesNotContain(secret, AdminAuditRedactor.Redact(raw));

    [Fact]
    public void HarmlessTextStaysReadable()
    {
        const string text = "Dùng thử 14 ngày một lần cho kho. Giá 199000đ.";
        Assert.Equal(text, AdminAuditRedactor.Redact(text));
        Assert.Null(AdminAuditRedactor.Redact(null));
        // Tiếng Việt lưu dạng \uXXXX được trả về dạng đọc được.
        Assert.Contains("Nguyễn Đà", AdminAuditRedactor.Redact(JsonSerializer.Serialize(new { FullName = "Nguyễn Đà" })));
    }

    [Fact]
    public void LoggedSearchTermHidesLongNumbers()
    {
        Assert.Equal("****4567", AdminAuditRedactor.RedactSearchTerm("9704001234567"));
        Assert.Equal("PET", AdminAuditRedactor.RedactSearchTerm("PET"));
    }

    [Theory]
    [InlineData("=1+1")] [InlineData("+84900000000")] [InlineData("-2")] [InlineData("@SUM(A1)")]
    [InlineData("  =cmd|' /C calc'!A0")] [InlineData("\t=1")] [InlineData("\r=1")] [InlineData("\n=1")] [InlineData("＝1")]
    public void CsvCellNeutralizesFormulas(string value) =>
        Assert.StartsWith("\"'", AdminAuditCsv.Cell(value));

    [Fact]
    public void CsvCellQuotesAndKeepsNormalText()
    {
        Assert.Equal("\"a,\"\"b\"\"\"", AdminAuditCsv.Cell("a,\"b\""));
        Assert.Equal("\"\"", AdminAuditCsv.Cell(null));
        Assert.Equal("\"{\"\"x\"\":\"\"=1\"\"}\"", AdminAuditCsv.Cell("{\"x\":\"=1\"}"));
        Assert.True(AdminAuditCsv.Cell(new string('a', 40_000)).Length < 32_767);
    }

    [Fact]
    public void CsvHasBomHeaderAndSanitizedActorName()
    {
        var bytes = AdminAuditCsv.Build(new[]
        {
            new AuditLogDto { UserName = "=HYPERLINK(\"http://x.test\")", Action = "UPDATE", EntityName = "User", CreatedAt = new DateTime(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc) }
        });
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("\"Thời gian (giờ Việt Nam)\",\"Người thực hiện\"", lines[0]);
        Assert.StartsWith("\"2026-01-02 03:00:00\",\"'=HYPERLINK(\"\"http://x.test\"\")\"", lines[1]);
    }
}
