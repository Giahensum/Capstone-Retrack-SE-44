using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Retrack.API.Services.Admin;

/// <summary>
/// Che dữ liệu nhạy cảm trong old_data/new_data của nhật ký trước khi trả cho Admin (API, CSV và đối chiếu tìm kiếm).
/// Khóa chứa password/hash/token/secret/apiKey bị thay bằng ***; số tài khoản ngân hàng chỉ còn 4 số cuối.
/// Dữ liệu gốc trong database không bị sửa.
/// </summary>
public static class AdminAuditRedactor
{
    public const string Hidden = "***";

    private static readonly string[] SecretFragments =
        { "password", "passwd", "pwd", "hash", "token", "secret", "apikey", "privatekey", "checksumkey", "signature" };

    // JSON ghi ra giữ nguyên tiếng Việt để đọc và tìm kiếm được; kết quả chỉ trả trong JSON/CSV, không chèn vào HTML.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // NonBacktracking: dữ liệu nhật ký có thể rất dài, không để biểu thức chạy quá thời gian tuyến tính.
    private const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]*", Flags);
    private static readonly Regex Bearer = new(@"(bearer\s+)[A-Za-z0-9._~+/=-]{8,}", Flags);
    private static readonly Regex BcryptHash = new(@"\$2[aby]\$[0-9]{2}\$[./A-Za-z0-9]{20,}", Flags);

    // "password=abc", "?token=abc", hoặc JSON bị cắt cụt kiểu "passwordHash":"abc.
    private static readonly Regex SecretAssignment = new(
        @"(?<head>(?:password|passwd|pwd|mật khẩu|hash|token|secret|api[_-]?key|private[_-]?key|checksum[_-]?key|signature)[A-Za-z0-9_-]*[""']?\s*[:=]\s*)(?<value>""(?:\\.|[^""\\])*""?|'[^']*'?|[^\s""'&,;{}\[\]]+)", Flags);

    // Số tài khoản viết trong câu chữ hoặc trong JSON không parse được.
    private static readonly Regex AccountInText = new(
        @"(?<head>(?:số\s*tài\s*khoản|so\s*tai\s*khoan|stk|tài\s*khoản|account(?:[_ -]?(?:number|no))?)[""']?\s*(?:[:=]|là)?\s*[""']?)(?<value>[0-9](?:[ .-]?[0-9]){5,19})", Flags);

    private static readonly Regex LongDigits = new(@"[0-9](?:[ .-]?[0-9]){5,}", Flags);

    public static string? Redact(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw;
        return TryRewriteJson(raw, out var json) ? json : ScrubText(raw);
    }

    /// <summary>Dùng cho chuỗi tìm kiếm được ghi vào nhật ký xuất file: che thêm mọi dãy số dài (có thể là số tài khoản).</summary>
    public static string? RedactSearchTerm(string? term) =>
        string.IsNullOrEmpty(term) ? term : LongDigits.Replace(ScrubText(term), m => LastFour(m.Value));

    public static string ScrubText(string text)
    {
        text = Jwt.Replace(text, Hidden);
        text = Bearer.Replace(text, "${1}" + Hidden);
        text = BcryptHash.Replace(text, Hidden);
        text = SecretAssignment.Replace(text, m => m.Groups["value"].Value.Trim('"', '\'') == Hidden ? m.Value : m.Groups["head"].Value + Hidden);
        return AccountInText.Replace(text, m => m.Groups["head"].Value + LastFour(m.Groups["value"].Value));
    }

    private static bool TryRewriteJson(string raw, out string result)
    {
        result = string.Empty;
        var trimmed = raw.AsSpan().TrimStart();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '[')) return false;
        try
        {
            using var document = JsonDocument.Parse(raw);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions)) Write(writer, document.RootElement);
            result = Encoding.UTF8.GetString(buffer.ToArray());
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // JSON hỏng hoặc chuỗi chứa mã Unicode không hợp lệ: xử lý như văn bản thường.
            return false;
        }
    }

    private static string Normalize(string key) =>
        string.Concat(key.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static bool IsSecretKey(string key)
    {
        var k = Normalize(key);
        return k is "otp" or "otpcode" || SecretFragments.Any(k.Contains);
    }

    private static bool IsAccountKey(string key)
    {
        var k = Normalize(key);
        return k is "stk" or "sotaikhoan" || k.Contains("accountnumber") || k.EndsWith("accountno") || k.EndsWith("account");
    }

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                // Dạng cặp {"key": "payout.secret", "value": "..."}: tên cấu hình quyết định cách che giá trị.
                string? pairName = null;
                foreach (var p in element.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String && Normalize(p.Name) is "key" or "configkey")
                        pairName = p.Value.GetString();
                foreach (var p in element.EnumerateObject())
                {
                    writer.WritePropertyName(p.Name);
                    var name = pairName != null && Normalize(p.Name) is "value" or "configvalue" ? pairName : p.Name;
                    if (IsSecretKey(name)) WriteSecret(writer, p.Value);
                    else if (IsAccountKey(name)) WriteAccount(writer, p.Value);
                    else Write(writer, p.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) Write(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                var text = element.GetString()!;
                // Một số nhật ký lưu JSON lồng dưới dạng chuỗi.
                writer.WriteStringValue(TryRewriteJson(text, out var nested) ? nested : ScrubText(text));
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static void WriteSecret(Utf8JsonWriter writer, JsonElement value)
    {
        // null và đúng/sai (ví dụ hasPassword) không chứa bí mật.
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False) value.WriteTo(writer);
        else writer.WriteStringValue(Hidden);
    }

    private static void WriteAccount(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String: writer.WriteStringValue(LastFour(value.GetString()!)); break;
            case JsonValueKind.Number: writer.WriteStringValue(LastFour(value.GetRawText())); break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray()) WriteAccount(writer, item);
                writer.WriteEndArray();
                break;
            default: Write(writer, value); break; // Đối tượng tài khoản: che theo từng khóa bên trong.
        }
    }

    private static string LastFour(string value)
    {
        if (value.Length == 0) return value;
        var core = string.Concat(value.Where(char.IsLetterOrDigit));
        if (core.Length > 4) return "****" + core[^4..];
        // Đã che từ trước (****1234) thì giữ 4 số cuối; chuỗi quá ngắn thì che hết.
        return value.Contains('*') ? "****" + core : "****";
    }
}
