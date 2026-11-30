using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Retrack.API.Controllers.Depot;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Interfaces;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>Kiểm thử chữ ký PayOS, địa chỉ quay về và webhook của tiền gói quản lý kho.</summary>
public sealed class DepotPayOsTests
{
    private const string Key = "test-checksum-key";

    // ---------- chữ ký (vector tính độc lập bằng HMAC-SHA256 ở Python) ----------
    [Fact]
    public void Create_request_signature_matches_known_vector()
    {
        var payload = PayOsClient.CreateRequestPayload(150000, "https://x.test/cancel", "RETRACK 09/2026", 1700000000123, "https://x.test/return");
        Assert.Equal("6e23126d11dd1863842fbfe635d18552f5db44476412cd0ef54dec6dcc591f1e", PayOsClient.Sign(Key, payload));
    }

    [Fact]
    public void Webhook_payload_sorts_keys_and_verifies_known_signature()
    {
        var client = NewClient();
        using var doc = JsonDocument.Parse("""{"reference":"FT123","orderCode":1700000000123,"desc":"success","code":"00","amount":150000}""");
        Assert.Equal("amount=150000&code=00&desc=success&orderCode=1700000000123&reference=FT123", PayOsClient.WebhookPayload(doc.RootElement));
        Assert.True(client.VerifyWebhookData(doc.RootElement, "6c56fa92168fb66e9c09b6e02e68ab5707dbeab6643d59d22612cfcf38392cde"));
        Assert.False(client.VerifyWebhookData(doc.RootElement, "0000"));
        Assert.False(client.VerifyWebhookData(doc.RootElement, ""));
    }

    [Fact]
    public void Webhook_verification_fails_when_not_configured()
    {
        var client = new PayOsClient(new HttpClient(), Options.Create(new PayOsOptions()));
        using var doc = JsonDocument.Parse("""{"amount":1}""");
        Assert.False(client.VerifyWebhookData(doc.RootElement, PayOsClient.Sign(Key, "amount=1")));
    }

    // ---------- webhook gói quản lý kho ----------
    private static JsonElement Signed(string? signature = null)
    {
        const string data = """{"orderCode":123,"amount":2000,"code":"00","desc":"success"}""";
        using var doc = JsonDocument.Parse(data);
        signature ??= PayOsClient.Sign(Key, PayOsClient.WebhookPayload(doc.RootElement));
        return JsonDocument.Parse($$"""{"code":"00","success":true,"data":{{data}},"signature":"{{signature}}"}""").RootElement.Clone();
    }

    private static PayOsWebhookController Webhook(bool handledBySubscription) => new(
        Fake<IDepotSubscriptionService>((method, _) => method == nameof(IDepotSubscriptionService.WebhookAsync)
            ? Task.FromResult(handledBySubscription) : throw new NotSupportedException(method)), NewClient());

    [Fact]
    public async Task Webhook_handled_by_subscription_is_acknowledged() =>
        Assert.IsType<OkObjectResult>(await Webhook(true).Webhook(Signed()));

    [Fact]
    public async Task Webhook_with_valid_signature_for_unknown_order_is_acknowledged() =>
        Assert.IsType<OkObjectResult>(await Webhook(false).Webhook(Signed()));

    [Fact]
    public async Task Webhook_with_bad_signature_is_rejected() =>
        Assert.IsType<BadRequestObjectResult>(await Webhook(false).Webhook(Signed("deadbeef")));

    // ---------- địa chỉ quay về ----------
    [Fact]
    public void Subscription_redirect_uses_the_subscription_page_on_the_configured_origin()
    {
        var options = new PayOsOptions { ReturnUrl = "https://app.test/anything?x=1", CancelUrl = "https://app.test/cancel" };
        Assert.Equal(("https://app.test/depot/subscription?payos=return", "https://app.test/depot/subscription?payos=cancel"),
            options.Redirects(PayOsRedirect.Subscription));
        Assert.Equal((options.ReturnUrl, options.CancelUrl), options.Redirects(PayOsRedirect.Default));
        Assert.Throws<PayOsException>(() => new PayOsOptions().Redirects(PayOsRedirect.Subscription));
    }

    // ---------- fixture & fakes ----------
    private static PayOsClient NewClient() => new(new HttpClient(), Options.Create(new PayOsOptions
        { ClientId = "id", ApiKey = "key", ChecksumKey = Key, ReturnUrl = "https://x.test/return", CancelUrl = "https://x.test/cancel" }));

    /// <summary>Tạo bản giả của interface bằng DispatchProxy, tránh phụ thuộc thư viện mock.</summary>
    private static T Fake<T>(Func<string, object?[], object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, FakeProxy>();
        ((FakeProxy)(object)proxy).Handler = handler;
        return proxy;
    }

    public class FakeProxy : DispatchProxy
    {
        public Func<string, object?[], object?> Handler = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!.Name, args ?? []);
    }
}
