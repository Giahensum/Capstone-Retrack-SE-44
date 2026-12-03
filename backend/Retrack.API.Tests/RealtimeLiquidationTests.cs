using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Retrack.API.Controllers;
using Retrack.API.Data;
using Retrack.API.Services.Realtime;
using Xunit;

namespace Retrack.API.Tests;

public sealed class RealtimeTicketTests
{
    [Fact]
    public void Ticket_works_once_and_expires()
    {
        var clock = new ManualClock(DateTime.UtcNow);
        var store = new RealtimeTicketStore(clock);
        var identity = new RealtimeIdentity(Guid.NewGuid(), "SELLER");
        var ticket = store.Issue(identity);
        Assert.Equal(identity, store.Consume(ticket));
        Assert.Null(store.Consume(ticket)); // dùng một lần
        var late = store.Issue(identity);
        clock.Advance(RealtimeTicketStore.Lifetime + TimeSpan.FromSeconds(1));
        Assert.Null(store.Consume(late));
        Assert.Null(store.Consume(null));
        Assert.Null(store.Consume("khong-ton-tai"));
    }

    [Fact]
    public void Pending_tickets_per_user_are_limited()
    {
        var clock = new ManualClock(DateTime.UtcNow);
        var store = new RealtimeTicketStore(clock);
        var identity = new RealtimeIdentity(Guid.NewGuid(), "DEPOT_OWNER");
        var issued = new List<string>();
        for (var i = 0; i < RealtimeTicketStore.MaxPendingPerUser + 3; i++) { issued.Add(store.Issue(identity)); clock.Advance(TimeSpan.FromMilliseconds(1)); }
        Assert.Equal(RealtimeTicketStore.MaxPendingPerUser, issued.Count(t => store.Consume(t) != null));
    }

    [Fact]
    public void Ticket_endpoint_requires_a_seller_or_depot_owner_login()
    {
        var authorize = typeof(RealtimeController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.Equal("SELLER,DEPOT_OWNER,FACTORY,ADMIN", authorize?.Roles);
    }
}

/// <summary>Tín hiệu realtime trên luồng đấu giá thật (dùng lại fixture PostgreSQL của đấu giá nhiều hạng mục).</summary>
public sealed partial class LiquidationV2PostgresTests
{
    private sealed class CapturedSignals : IRealtimeSignalQueue
    {
        public List<RealtimeSignal> Items { get; } = [];
        public List<RealtimeSignal> Notices { get; } = [];
        public void Enqueue(RealtimeSignal signal) { lock (Items) (signal.Scope == RealtimeScopes.Notification ? Notices : Items).Add(signal); }
    }

    private AppDbContext OpenWith(RealtimeChangeInterceptor interceptor) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).AddInterceptors(interceptor).Options);

    [PostgresV2Fact]
    public async Task Realtime_signals_follow_real_auction_actions_and_skip_failures()
    {
        var signals = new CapturedSignals();
        var interceptor = new RealtimeChangeInterceptor(signals);

        Guid lotId;
        await using (var db = OpenWith(interceptor)) lotId = (await Service(db).CreateAsync(seller, Campaign(Guid.NewGuid()))).Campaign.Id;
        var created = Assert.Single(signals.Items);
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Liquidation, lotId, true), created); // phiên mới: danh sách của mọi chủ kho đổi

        var (lot, iron, _) = await OpenCampaignWithBothDepotsAsync();
        signals.Items.Clear();
        await using (var db = OpenWith(interceptor)) await Service(db).BidAsync(ownerA, depotA, lot, iron, new(Guid.NewGuid(), 3000, 0));
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Liquidation, lot, false), Assert.Single(signals.Items));

        signals.Items.Clear();
        await using (var db = OpenWith(interceptor))
            await Assert.ThrowsAnyAsync<Exception>(() => Service(db).BidAsync(ownerB, depotB, lot, iron, new(Guid.NewGuid(), 1, null)));
        Assert.Empty(signals.Items); // thao tác bị từ chối không phát tín hiệu

        clock.Advance(TimeSpan.FromHours(2));
        await using (var db = OpenWith(interceptor)) await Service(db).FinalizeAsync(lot);
        Assert.Contains(new RealtimeSignal(RealtimeScopes.Liquidation, lot, true), signals.Items); // đóng phiên đổi trạng thái

        await using var check = Open();
        var audience = await RealtimeSignalPublisher.AudienceAsync(check, new(RealtimeScopes.Liquidation, lot));
        Assert.Equal(new[] { seller, ownerA, ownerB }.OrderBy(x => x), audience.UserIds.OrderBy(x => x));
        Assert.DoesNotContain(adminUser, audience.UserIds);
        Assert.Null(audience.BroadcastRole);
        Assert.Empty((await RealtimeSignalPublisher.AudienceAsync(check, new(RealtimeScopes.Liquidation, Guid.NewGuid(), true))).UserIds);
    }

    [PostgresV2Fact]
    public async Task Realtime_signals_wait_for_commit_and_drop_on_rollback()
    {
        var (lot, _, _) = await OpenCampaignWithBothDepotsAsync();
        var signals = new CapturedSignals();
        await using var db = OpenWith(new RealtimeChangeInterceptor(signals));

        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            (await db.LiquidationLots.SingleAsync(x => x.Id == lot)).Title = "Đổi rồi hủy";
            await db.SaveChangesAsync();
            Assert.Empty(signals.Items);
            await tx.RollbackAsync();
        }
        Assert.Empty(signals.Items);
        db.ChangeTracker.Clear();

        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            (await db.LiquidationLots.SingleAsync(x => x.Id == lot)).Title = "Đổi và lưu";
            await db.SaveChangesAsync();
            Assert.Empty(signals.Items); // chưa commit thì chưa phát
            await tx.CommitAsync();
        }
        Assert.Equal(new RealtimeSignal(RealtimeScopes.Liquidation, lot, false), Assert.Single(signals.Items));

        signals.Items.Clear();
        (await db.Users.SingleAsync(x => x.Id == seller)).FullName = "Đổi tên không liên quan đấu giá";
        await db.SaveChangesAsync();
        Assert.Empty(signals.Items);
    }

    [PostgresV2Fact]
    public async Task Realtime_hub_delivers_only_to_the_audience_over_websocket()
    {
        var (lot, _, _) = await OpenCampaignWithBothDepotsAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddRealtime();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
        await using var app = builder.Build();
        app.MapRealtime();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var tickets = app.Services.GetRequiredService<RealtimeTicketStore>();
        var url = address.Replace("http://", "ws://") + RealtimeHub.Path + "?access_token=";

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var sellerTicket = tickets.Issue(new(seller, "SELLER"));
        using var sellerSocket = await Connect(url + sellerTicket, timeout.Token);
        using var strangerSocket = await Connect(url + tickets.Issue(new(Guid.NewGuid(), "SELLER")), timeout.Token);
        await Task.Delay(500, timeout.Token);

        app.Services.GetRequiredService<IRealtimeSignalQueue>().Enqueue(new(RealtimeScopes.Liquidation, lot));
        var message = await ReadUntil(sellerSocket, "\"changed\"", timeout.Token);
        Assert.Contains(lot.ToString(), message);
        Assert.DoesNotContain("Sắt vụn", message); // không đẩy dữ liệu nghiệp vụ

        using var quiet = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadUntil(strangerSocket, "\"changed\"", quiet.Token));

        // Vé đã dùng và vé bịa đều bị server cắt kết nối.
        foreach (var bad in new[] { sellerTicket, "ve-bia" })
        {
            var closed = false;
            try { using var socket = await Connect(url + bad, timeout.Token); await ReadUntil(socket, "\"changed\"", timeout.Token); }
            catch (Exception ex) when (ex is WebSocketException or IOException or InvalidOperationException) { closed = true; }
            Assert.True(closed);
        }
        await app.StopAsync();
    }

    // Client tối giản theo giao thức JSON của SignalR: mỗi bản tin kết thúc bằng ký tự 0x1E.
    private static async Task<ClientWebSocket> Connect(string url, CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(url), ct);
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"), WebSocketMessageType.Text, true, ct);
        return socket;
    }

    private static async Task<string> ReadUntil(ClientWebSocket socket, string marker, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Server đã đóng kết nối.");
            text.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            var all = text.ToString();
            // {"type":7} là bản tin đóng của SignalR.
            if (all.Contains("\"type\":7")) throw new InvalidOperationException("Server đã đóng kết nối.");
            if (all.Contains(marker)) return all;
        }
    }
}
