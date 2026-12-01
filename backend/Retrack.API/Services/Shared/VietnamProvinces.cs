using System.Text.Json;

namespace Retrack.API.Services.Shared;

public static class VietnamProvinces
{
    // Cùng nguồn với vnAdministrative.js; snapshot danh mục lấy ngày 01/12/2026.
    private static readonly IReadOnlyDictionary<int, string> Names = Load();
    private static Dictionary<int, string> Load()
    {
        using var stream = typeof(VietnamProvinces).Assembly.GetManifestResourceStream("Retrack.Provinces")!;
        return JsonSerializer.Deserialize<Dictionary<int, string>>(stream)!;
    }
    public static string? Name(int? code) => code.HasValue && Names.TryGetValue(code.Value, out var name) ? name : null;
    public static void Validate(int? code)
    {
        if (code.HasValue && !Names.ContainsKey(code.Value)) throw new ArgumentException("Tỉnh/thành phố không có trong danh mục. Vui lòng tải lại và chọn lại.");
    }
}
