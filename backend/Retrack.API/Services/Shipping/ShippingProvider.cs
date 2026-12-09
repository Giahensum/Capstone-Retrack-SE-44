using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Retrack.API.Models;
using Retrack.API.Services.Depot;

namespace Retrack.API.Services.Shipping;

public sealed class ShippingOptions
{
    public string Mode { get; set; } = "Disabled";
    public string ApiKey { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string ServiceType { get; set; } = "";
    public string CityId { get; set; } = "DAD";
    public string PaymentMethod { get; set; } = "CASH";
    public decimal MaxWeightKg { get; set; } = 2500;
    public decimal InternalFactor { get; set; } = .90m;
    public int DemoStepSeconds { get; set; } = 45;
}

public sealed record ShippingRoute(Guid FactoryId, string MaterialType, decimal WeightKg,
    string FromAddress, decimal FromLat, decimal FromLng, string ToAddress, decimal ToLat, decimal ToLng);
public sealed record QuoteRequest(Guid FactoryId, string MaterialType, decimal WeightKg, string Method = "INTERNAL", string? ServiceType = null);
public sealed record ShippingContacts(string SenderName, string SenderPhone, string RecipientName, string RecipientPhone, string? Note, string? NotificationEmail = null);
public sealed record BookShippingRequest(Guid OperationId, Guid QuoteId, ShippingContacts Contacts);
public sealed record ProviderQuote(string Id, decimal Amount, decimal DistanceKm, DateTime ExpiresAt, string Json);
public sealed record ProviderOrder(string Id, string Status, string? ShareLink, decimal? Amount, string? OperationId = null);
public sealed record ShippingVehicleOption(string Id, string Name, int? MaxWeightKg);

public interface IShippingProvider
{
    string Name { get; }
    Task<ProviderQuote> QuoteAsync(ShippingRoute route, string? serviceType, CancellationToken ct);
    Task<ProviderOrder> BookAsync(ShippingQuote quote, ShippingContacts contacts, Guid operation, Guid batchId, CancellationToken ct);
    Task<ProviderOrder> GetAsync(ExternalShipment shipment, CancellationToken ct);
    Task CancelAsync(ExternalShipment shipment, CancellationToken ct);
}

// Cache token đăng nhập Ahamove Staging trong bộ nhớ tiến trình, tránh gọi /v3/accounts/token ở mỗi request.
public sealed class AhamoveTokenCache
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private string? token;
    private string? cacheKey;
    private DateTime expiresAt;

    public async Task<string> GetOrCreateAsync(string key, Func<CancellationToken, Task<string>> factory, bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh && token != null && cacheKey == key && expiresAt > DateTime.UtcNow)
            return token;
        await gate.WaitAsync(ct);
        try
        {
            if (!forceRefresh && token != null && cacheKey == key && expiresAt > DateTime.UtcNow)
                return token;
            token = await factory(ct);
            cacheKey = key;
            expiresAt = DateTime.UtcNow.AddMinutes(30);
            return token;
        }
        finally
        {
            gate.Release();
        }
    }
}

// Chỉ cho phép môi trường Staging của Ahamove (partner-apistg.ahamove.com). Không gọi production từ implementation này.
public sealed class AhamoveSandboxProvider(HttpClient http, IOptions<ShippingOptions> settings, AhamoveTokenCache tokenCache) : IShippingProvider
{
    private const string StagingHost = "https://partner-apistg.ahamove.com";
    public string Name => "AHAMOVE_SANDBOX";
    private ShippingOptions Options => settings.Value;

    public Task<JsonElement> ServicesAsync(CancellationToken ct, string? deliveryType = "TRUCK")
    {
        var city = string.IsNullOrWhiteSpace(Options.CityId) ? "DAD" : Options.CityId.Trim().ToUpperInvariant();
        var query = $"/v3/services?city_id={Uri.EscapeDataString(city)}";
        if (!string.IsNullOrWhiteSpace(deliveryType))
            query += $"&delivery_type={Uri.EscapeDataString(deliveryType.Trim().ToUpperInvariant())}";
        return SendAsync(HttpMethod.Get, query, null, ct);
    }

    private void ValidateStagingKey()
    {
        var key = Options.ApiKey?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(key) || key.StartsWith("sk_live", StringComparison.OrdinalIgnoreCase))
            throw new DepotConflictException("Chưa cấu hình khóa Ahamove Staging hợp lệ. Liên hệ người quản trị.");
    }

    private static string NormalizeMobile(string mobile)
    {
        var digits = new string((mobile ?? "").Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0", StringComparison.Ordinal) && digits.Length == 10)
            return "84" + digits[1..];
        return digits;
    }

    private async Task<string> ResolveBearerTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        ValidateStagingKey();
        var key = Options.ApiKey.Trim();
        var mobile = NormalizeMobile(Options.Mobile);
        if (string.IsNullOrWhiteSpace(mobile))
            return key;

        return await tokenCache.GetOrCreateAsync($"{mobile}:{key}", async tokenCt =>
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, StagingHost + "/v3/accounts/token")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { mobile, api_key = key }), Encoding.UTF8, "application/json")
            };
            using var res = await http.SendAsync(req, tokenCt);
            if (!res.IsSuccessStatusCode)
                throw new HttpRequestException($"Xác thực Ahamove Staging thất bại (HTTP {(int)res.StatusCode}). Kiểm tra API key và số điện thoại đăng ký.");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(tokenCt));
            var root = doc.RootElement;
            var jwt = Text(root, "token");
            if (string.IsNullOrWhiteSpace(jwt) && root.TryGetProperty("data", out var data))
                jwt = Text(data, "token");
            if (string.IsNullOrWhiteSpace(jwt))
                throw new HttpRequestException("Ahamove Staging không trả về token xác thực.");
            return jwt;
        }, forceRefresh, ct);
    }

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? payload, CancellationToken ct)
    {
        var requestId = Guid.NewGuid();
        var body = payload == null ? null : JsonSerializer.Serialize(payload);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var bearer = await ResolveBearerTokenAsync(forceRefresh: attempt > 0, ct);
            using var request = new HttpRequestMessage(method, StagingHost + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (body != null)
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0 && !string.IsNullOrWhiteSpace(Options.Mobile))
                continue;
            // Không ghi payload, thông tin liên hệ hoặc Authorization vào log.
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Dịch vụ vận chuyển Ahamove trả mã {(int)response.StatusCode}. Mã tra cứu {requestId}.", null, response.StatusCode);
            if (response.StatusCode == HttpStatusCode.NoContent) return default;
            var raw = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(raw)) return default;
            using var json = JsonDocument.Parse(raw);
            return json.RootElement.Clone();
        }
        throw new HttpRequestException($"Dịch vụ vận chuyển Ahamove từ chối xác thực. Mã tra cứu {requestId}.");
    }

    private static string Text(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : "";

    private static decimal? OptionalNumber(JsonElement e, params string[] keys)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in keys)
        {
            if (e.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null)
            {
                if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var num)) return num;
                if (decimal.TryParse(v.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            }
        }
        return null;
    }

    private static decimal? ExtractPrice(JsonElement root, bool requirePositive = false)
    {
        static decimal? FirstMatch(JsonElement e, bool positiveOnly)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            foreach (var key in new[] { "total_price", "total_fee", "subtotal_price", "total_pay", "distance_fee", "distance_price" })
            {
                var value = OptionalNumber(e, key);
                if (value.HasValue && (!positiveOnly || value.Value > 0)) return value.Value;
            }
            return null;
        }

        var amount = FirstMatch(root, requirePositive);
        if (!amount.HasValue && root.TryGetProperty("order", out var order))
            amount = FirstMatch(order, requirePositive);
        if (!amount.HasValue) return null;
        if (amount.Value < 0 || amount.Value > 1_000_000_000m)
            throw new HttpRequestException("Giá vận chuyển vượt phạm vi cho phép.");
        return amount.Value;
    }

    public static string MapStatus(string raw) => (raw ?? "").Trim().ToUpperInvariant() switch
    {
        "IDLE" or "ASSIGNING" or "CONFIRMING" or "PAYING" => "ASSIGNING_DRIVER",
        "ACCEPTED" => "ON_GOING",
        "IN PROCESS" or "IN_PROCESS" => "PICKED_UP",
        "COMPLETED" => "COMPLETED",
        "CANCELLED" or "CANCELED" => "CANCELED",
        "REJECTED" => "REJECTED",
        "EXPIRED" => "EXPIRED",
        _ => raw ?? ""
    };

    private static readonly int[] StandardTruckCapacities = [500, 1000, 1500, 2000, 3000, 5000];

    public async Task<List<ShippingVehicleOption>> VehiclesAsync(CancellationToken ct, string? deliveryType = "TRUCK")
    {
        var raw = await ServicesAsync(ct, deliveryType);
        var list = raw.ValueKind == JsonValueKind.Array ? raw
            : raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data
            : default;
        var parsed = new List<ShippingVehicleOption>();
        if (list.ValueKind != JsonValueKind.Array) return parsed;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var id = Text(item, "_id");
            if (string.IsNullOrWhiteSpace(id)) id = Text(item, "id");
            if (string.IsNullOrWhiteSpace(id)) continue;
            var name = Text(item, "name");
            if (string.IsNullOrWhiteSpace(name)) name = Text(item, "name_vi_vn");
            if (string.IsNullOrWhiteSpace(name)) name = id;
            parsed.Add(new ShippingVehicleOption(id, name, ParseCapacityKg(id, name)));
        }

        // Chỉ giữ đúng 1 đại diện cho mỗi mức tải trọng chuẩn (500, 1000, 1500, 2000, 3000, 5000 kg).
        static int Priority(string id) =>
            id.Contains("TRUCK-ECO", StringComparison.OrdinalIgnoreCase) ? 0
            : id.Contains("TRUCK", StringComparison.OrdinalIgnoreCase) ? 1
            : 2;

        var selected = new List<ShippingVehicleOption>();
        foreach (var cap in StandardTruckCapacities)
        {
            var match = parsed
                .Where(v => v.MaxWeightKg == cap)
                .OrderBy(v => Priority(v.Id))
                .ThenBy(v => v.Id, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (match != null)
            {
                var label = $"Xe tải tối đa {cap.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} kg";
                selected.Add(new ShippingVehicleOption(match.Id, label, cap));
            }
        }

        return selected.Count > 0
            ? selected
            : parsed.OrderBy(v => v.MaxWeightKg ?? int.MaxValue).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static int? ParseCapacityKg(string id, string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(id, @"(\d{3,5})(?!\d)");
        if (match.Success && int.TryParse(match.Groups[1].Value, out var fromId) && fromId is >= 100 and <= 50000)
            return fromId;
        var nameMatch = System.Text.RegularExpressions.Regex.Match(name, @"(\d{3,5})\s*kg", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (nameMatch.Success && int.TryParse(nameMatch.Groups[1].Value, out var fromName) && fromName is >= 100 and <= 50000)
            return fromName;
        return null;
    }

    private string ResolveServiceId(string? requested)
    {
        var serviceId = string.IsNullOrWhiteSpace(requested) ? Options.ServiceType?.Trim() ?? "" : requested.Trim();
        if (string.IsNullOrWhiteSpace(serviceId))
            throw new DepotConflictException("Chưa chọn loại xe vận chuyển Ahamove.");
        if (serviceId.Length > 64 || !System.Text.RegularExpressions.Regex.IsMatch(serviceId, @"^[A-Za-z0-9_-]+$"))
            throw new ArgumentException("Mã loại xe vận chuyển không hợp lệ.");
        return serviceId;
    }

    public async Task<ProviderQuote> QuoteAsync(ShippingRoute route, string? serviceType, CancellationToken ct)
    {
        var serviceId = ResolveServiceId(serviceType);
        var paymentMethod = string.IsNullOrWhiteSpace(Options.PaymentMethod) ? "CASH" : Options.PaymentMethod.Trim().ToUpperInvariant();
        var payload = new
        {
            order_time = 0,
            path = new object[]
            {
                new { lat = (double)route.FromLat, lng = (double)route.FromLng, address = route.FromAddress },
                new { lat = (double)route.ToLat, lng = (double)route.ToLng, address = route.ToAddress }
            },
            services = new[] { new { _id = serviceId, requests = Array.Empty<object>() } },
            payment_method = paymentMethod
        };

        var root = await SendAsync(HttpMethod.Post, "/v3/orders/estimates", payload, ct);
        JsonElement estimate = default;
        var list = root.ValueKind == JsonValueKind.Array ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data
            : default;

        if (list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var id = Text(item, "service_id");
                if (string.IsNullOrEmpty(id)) id = Text(item, "_id");
                if (string.Equals(id, serviceId, StringComparison.OrdinalIgnoreCase))
                {
                    estimate = item;
                    break;
                }
                if (estimate.ValueKind == JsonValueKind.Undefined) estimate = item;
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            estimate = root.TryGetProperty("data", out var dataObj) && dataObj.ValueKind == JsonValueKind.Object ? dataObj : root;
        }

        if (estimate.ValueKind != JsonValueKind.Object)
            throw new HttpRequestException("Báo giá Ahamove không hợp lệ.");

        if (estimate.TryGetProperty("error", out var errorObj) && errorObj.ValueKind == JsonValueKind.Object)
        {
            var title = Text(errorObj, "title");
            var description = Text(errorObj, "description");
            var detail = string.IsNullOrWhiteSpace(description) ? title : $"{title}: {description}";
            throw new DepotConflictException($"Ahamove không báo giá được dịch vụ {serviceId} ({detail}). Kiểm tra Shipping__ServiceType qua /api/depot/shipping/services.");
        }

        var estimateData = estimate.TryGetProperty("data", out var nestedData) && nestedData.ValueKind == JsonValueKind.Object
            ? nestedData
            : estimate;

        var price = ExtractPrice(estimateData) ?? throw new HttpRequestException("Thiếu giá vận chuyển từ Ahamove.");
        var distanceKm = OptionalNumber(estimateData, "distance") ?? throw new HttpRequestException("Thiếu khoảng cách vận chuyển từ Ahamove.");
        if (distanceKm < 0) throw new HttpRequestException("Khoảng cách vận chuyển không hợp lệ.");

        return new ProviderQuote(
            Guid.NewGuid().ToString("N"),
            decimal.Ceiling(price),
            decimal.Round(distanceKm, 2),
            DateTime.UtcNow.AddMinutes(5),
            estimate.GetRawText());
    }

    public async Task<ProviderOrder> BookAsync(ShippingQuote quote, ShippingContacts c, Guid operation, Guid batchId, CancellationToken ct)
    {
        var serviceId = ResolveServiceId(quote.ServiceType);
        var route = JsonSerializer.Deserialize<ShippingRoute>(quote.SnapshotJson)!;
        var paymentMethod = string.IsNullOrWhiteSpace(Options.PaymentMethod) ? "CASH" : Options.PaymentMethod.Trim().ToUpperInvariant();
        var payload = new
        {
            order_time = 0,
            service_id = serviceId,
            payment_method = paymentMethod,
            path = new object[]
            {
                new
                {
                    lat = (double)route.FromLat,
                    lng = (double)route.FromLng,
                    address = route.FromAddress,
                    name = c.SenderName,
                    mobile = NormalizeMobile(c.SenderPhone)
                },
                new
                {
                    lat = (double)route.ToLat,
                    lng = (double)route.ToLng,
                    address = route.ToAddress,
                    name = c.RecipientName,
                    mobile = NormalizeMobile(c.RecipientPhone),
                    tracking_number = operation.ToString(),
                    remarks = c.Note ?? ""
                }
            },
            remarks = string.IsNullOrWhiteSpace(c.Note)
                ? $"Lo {batchId} - {route.MaterialType} {route.WeightKg.ToString(CultureInfo.InvariantCulture)}kg"
                : c.Note
        };

        var data = await SendAsync(HttpMethod.Post, "/v3/orders", payload, ct);
        var order = ParseOrder(data);
        if (string.IsNullOrWhiteSpace(order.ShareLink))
        {
            var sharedLink = await TryFetchSharedLinkAsync(order.Id, ct);
            if (!string.IsNullOrWhiteSpace(sharedLink)) order = order with { ShareLink = sharedLink };
        }
        return order;
    }

    private async Task<string?> TryFetchSharedLinkAsync(string orderId, CancellationToken ct)
    {
        try
        {
            var root = await SendAsync(HttpMethod.Get, "/v3/orders/" + Uri.EscapeDataString(orderId) + "/shared-link", null, ct);
            var data = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object
                ? wrapped
                : root;
            var link = Text(data, "shared_link");
            if (string.IsNullOrWhiteSpace(link)) link = Text(data, "share_link");
            if (string.IsNullOrWhiteSpace(link)) link = Text(data, "url");
            return Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https" ? link : null;
        }
        catch
        {
            return null;
        }
    }

    private static ProviderOrder ParseOrder(JsonElement root)
    {
        var data = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object
            ? wrapped
            : root;
        var orderObj = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("order", out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested
            : data;

        var id = Text(data, "order_id");
        if (string.IsNullOrWhiteSpace(id)) id = Text(orderObj, "_id");
        if (string.IsNullOrWhiteSpace(id)) id = Text(data, "_id");
        if (string.IsNullOrWhiteSpace(id)) throw new HttpRequestException("Thiếu mã vận đơn từ Ahamove.");

        var rawStatus = Text(data, "status");
        if (string.IsNullOrWhiteSpace(rawStatus)) rawStatus = Text(orderObj, "status");

        var link = Text(data, "shared_link");
        if (string.IsNullOrWhiteSpace(link)) link = Text(orderObj, "shared_link");
        var shareLink = Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https" ? link : null;

        string? operationId = null;
        if (orderObj.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array)
        {
            foreach (var stop in path.EnumerateArray())
            {
                var tracking = Text(stop, "tracking_number");
                if (!string.IsNullOrWhiteSpace(tracking))
                {
                    operationId = tracking;
                    break;
                }
            }
        }

        // Chỉ cập nhật cước phí khi Ahamove trả giá > 0; tránh ghi đè 0 đ lên giá báo giá ở môi trường Staging.
        return new ProviderOrder(id, MapStatus(rawStatus), shareLink, ExtractPrice(data, requirePositive: true), operationId);
    }

    public async Task<ProviderOrder> GetAsync(ExternalShipment s, CancellationToken ct)
    {
        var order = ParseOrder(await SendAsync(HttpMethod.Get, "/v3/orders/" + Uri.EscapeDataString(s.ProviderOrderId!), null, ct));
        if (string.IsNullOrWhiteSpace(order.ShareLink) && string.IsNullOrWhiteSpace(s.ShareLink))
        {
            var sharedLink = await TryFetchSharedLinkAsync(order.Id, ct);
            if (!string.IsNullOrWhiteSpace(sharedLink)) order = order with { ShareLink = sharedLink };
        }
        return order;
    }

    public async Task CancelAsync(ExternalShipment s, CancellationToken ct) =>
        await SendAsync(HttpMethod.Delete, "/v3/orders/" + Uri.EscapeDataString(s.ProviderOrderId!), new { comment = "Chủ kho yêu cầu hủy đơn vận chuyển" }, ct);
}

// Nhà cung cấp demo độc lập, được bật rõ bằng cấu hình; không tự fallback khi API lỗi.
public sealed class DemoShippingProvider(IOptions<ShippingOptions> settings) : IShippingProvider
{
    public string Name => "DEMO";
    public Task<ProviderQuote> QuoteAsync(ShippingRoute r, string? serviceType, CancellationToken ct)
    {
        var km = (decimal)Retrack.API.Services.Employee.CollectionValidation.Distance((double)r.FromLat, (double)r.FromLng, (double)r.ToLat, (double)r.ToLng) / 1000m;
        // Khoảng cách quy đổi dùng riêng cho demo, không phải tuyến đường giao thông.
        km = decimal.Round(km * 1.3m, 2);
        return Task.FromResult(new ProviderQuote(Guid.NewGuid().ToString(), decimal.Ceiling(250000m + km * 18000m), km, DateTime.UtcNow.AddMinutes(5), "{}"));
    }
    public Task<ProviderOrder> BookAsync(ShippingQuote q, ShippingContacts c, Guid op, Guid batch, CancellationToken ct) =>
        Task.FromResult(new ProviderOrder("RT-" + op.ToString("N")[..16].ToUpperInvariant(), "ASSIGNING_DRIVER", null, q.Amount));
    public Task<ProviderOrder> GetAsync(ExternalShipment s, CancellationToken ct)
    {
        var step = (DateTime.UtcNow - s.CreatedAt).TotalSeconds / Math.Clamp(settings.Value.DemoStepSeconds, 15, 600);
        return Task.FromResult(new ProviderOrder(s.ProviderOrderId!, step < 1 ? "ASSIGNING_DRIVER" : step < 2 ? "ON_GOING" : step < 3 ? "PICKED_UP" : "COMPLETED", null, s.Amount));
    }
    public Task CancelAsync(ExternalShipment s, CancellationToken ct) => Task.CompletedTask;
}
