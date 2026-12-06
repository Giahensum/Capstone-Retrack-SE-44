using System.Globalization;

namespace Retrack.API.DTOs.Depot;

// Bổ sung chuỗi decimal chính xác cho UI; giữ các trường số cũ để tương thích consumer hiện có.
public static class ExactAmounts
{
    public static Dictionary<string,string?> From(params (string Name,decimal? Value)[] values) =>
        values.ToDictionary(x => x.Name,x => x.Value?.ToString(CultureInfo.InvariantCulture));
}
