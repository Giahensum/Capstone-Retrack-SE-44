using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Retrack.API.Models;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Shipping;
using Xunit;

namespace Retrack.API.Tests;

public sealed class AhamoveClientTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }

    [Fact]
    public async Task QuoteExchangesTokenAndUsesStagingHostWithDaNangService()
    {
        var settings = new ShippingOptions
        {
            Mode = "AhamoveSandbox",
            ApiKey = "sk_test_fixture",
            Mobile = "0901234567",
            ServiceType = "DAD-TRUCK-1000",
            CityId = "DAD",
            PaymentMethod = "CASH"
        };
        var tokenCalls = 0;
        var handler = new Handler(async request =>
        {
            Assert.Equal("partner-apistg.ahamove.com", request.RequestUri!.Host);
            if (request.RequestUri.AbsolutePath == "/v3/accounts/token")
            {
                tokenCalls++;
                var tokenBody = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()).RootElement;
                Assert.Equal("84901234567", tokenBody.GetProperty("mobile").GetString());
                Assert.Equal("sk_test_fixture", tokenBody.GetProperty("api_key").GetString());
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { token = "jwt_stg_token" }))
                };
            }

            Assert.Equal("/v3/orders/estimates", request.RequestUri.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("jwt_stg_token", request.Headers.Authorization.Parameter);
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("DAD-TRUCK-1000", payload.RootElement.GetProperty("services")[0].GetProperty("_id").GetString());
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new[]
                {
                    new { service_id = "DAD-TRUCK-1000", data = new { distance = 8.45, total_price = 265000, currency = "VND" } }
                }))
            };
        });

        var client = new AhamoveSandboxProvider(new HttpClient(handler), Options.Create(settings), new AhamoveTokenCache());
        var result = await client.QuoteAsync(new(Guid.NewGuid(), "PET", 1000, "Kho Đà Nẵng", 16.05m, 108.2m, "Nhà máy Hòa Khánh", 16.08m, 108.15m), "DAD-TRUCK-1000", default);
        Assert.Equal(1, tokenCalls);
        Assert.Equal(265000m, result.Amount);
        Assert.Equal(8.45m, result.DistanceKm);
    }

    [Fact]
    public async Task ProductionKeysCannotBeUsedEvenWithStagingClient()
    {
        var client = new AhamoveSandboxProvider(
            new HttpClient(new Handler(_ => throw new Exception("Không được gửi HTTP"))),
            Options.Create(new ShippingOptions { Mode = "AhamoveSandbox", ApiKey = "sk_live_fixture", ServiceType = "DAD-BIKE" }),
            new AhamoveTokenCache());
        await Assert.ThrowsAsync<DepotConflictException>(() => client.ServicesAsync(default));
    }

    [Fact]
    public async Task BookGetAndCancelMapOrderFieldsAndStatuses()
    {
        var settings = new ShippingOptions { Mode = "AhamoveSandbox", ApiKey = "sk_test_direct", ServiceType = "DAD-BIKE" };
        var operationId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var route = new ShippingRoute(Guid.NewGuid(), "PET", 500, "Kho", 16.05m, 108.2m, "Nhà máy", 16.08m, 108.15m);
        var quote = new ShippingQuote { SnapshotJson = JsonSerializer.Serialize(route), ServiceType = "DAD-TRUCK-ECO-1500", Amount = 50000 };
        var contacts = new ShippingContacts("Chủ kho", "+84901234567", "Nhà máy", "+84912345678", "Giao giờ hành chính");
        var cancelCalled = false;

        var handler = new Handler(async request =>
        {
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("sk_test_direct", request.Headers.Authorization.Parameter);
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/v3/orders")
            {
                using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                Assert.Equal("DAD-TRUCK-ECO-1500", payload.RootElement.GetProperty("service_id").GetString());
                var path = payload.RootElement.GetProperty("path");
                Assert.Equal("84901234567", path[0].GetProperty("mobile").GetString());
                Assert.Equal(operationId.ToString(), path[1].GetProperty("tracking_number").GetString());
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        order_id = "AHA-DAD-001",
                        status = "ASSIGNING",
                        shared_link = "https://expressstg.ahamove.com/s/AHA-DAD-001",
                        order = new
                        {
                            _id = "AHA-DAD-001",
                            total_price = 52000,
                            path = new object[] { new { }, new { tracking_number = operationId.ToString() } }
                        }
                    }))
                };
            }
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/v3/orders/AHA-DAD-001")
            {
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        _id = "AHA-DAD-001",
                        status = "IN PROCESS",
                        shared_link = "https://expressstg.ahamove.com/s/AHA-DAD-001",
                        total_price = 0,
                        total_pay = 0,
                        path = new object[] { new { }, new { tracking_number = operationId.ToString() } }
                    }))
                };
            }
            if (request.Method == HttpMethod.Delete && request.RequestUri!.AbsolutePath == "/v3/orders/AHA-DAD-001")
            {
                cancelCalled = true;
                return new(HttpStatusCode.OK) { Content = new StringContent("{}") };
            }
            throw new Exception("Unexpected request: " + request.Method + " " + request.RequestUri);
        });

        var client = new AhamoveSandboxProvider(new HttpClient(handler), Options.Create(settings), new AhamoveTokenCache());
        var booked = await client.BookAsync(quote, contacts, operationId, batchId, default);
        Assert.Equal("AHA-DAD-001", booked.Id);
        Assert.Equal("ASSIGNING_DRIVER", booked.Status);
        Assert.Equal("https://expressstg.ahamove.com/s/AHA-DAD-001", booked.ShareLink);
        Assert.Equal(52000m, booked.Amount);
        Assert.Equal(operationId.ToString(), booked.OperationId);

        var fetched = await client.GetAsync(new ExternalShipment { ProviderOrderId = "AHA-DAD-001" }, default);
        Assert.Equal("PICKED_UP", fetched.Status);
        Assert.Null(fetched.Amount);

        await client.CancelAsync(new ExternalShipment { ProviderOrderId = "AHA-DAD-001" }, default);
        Assert.True(cancelCalled);
    }

    [Theory]
    [InlineData("IDLE", "ASSIGNING_DRIVER")]
    [InlineData("ASSIGNING", "ASSIGNING_DRIVER")]
    [InlineData("ACCEPTED", "ON_GOING")]
    [InlineData("IN PROCESS", "PICKED_UP")]
    [InlineData("IN_PROCESS", "PICKED_UP")]
    [InlineData("COMPLETED", "COMPLETED")]
    [InlineData("CANCELLED", "CANCELED")]
    public void StatusMappingCoversAhamoveLifecycle(string ahamoveStatus, string expected) =>
        Assert.Equal(expected, AhamoveSandboxProvider.MapStatus(ahamoveStatus));

    [Fact]
    public async Task DemoProgressionAndCancelAreIndependentOfDriverMobile()
    {
        var demo = new DemoShippingProvider(Options.Create(new ShippingOptions { DemoStepSeconds = 15 }));
        var shipment = new ExternalShipment { ProviderOrderId = "RT-TEST", CreatedAt = DateTime.UtcNow.AddSeconds(-31) };
        Assert.Equal("PICKED_UP", (await demo.GetAsync(shipment, default)).Status);
        shipment.CreatedAt = DateTime.UtcNow.AddSeconds(-46);
        Assert.Equal("COMPLETED", (await demo.GetAsync(shipment, default)).Status);
    }
}
