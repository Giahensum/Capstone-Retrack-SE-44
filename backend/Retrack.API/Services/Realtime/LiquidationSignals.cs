using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;

namespace Retrack.API.Services.Realtime;

/// <summary>Một phiên thanh lý vừa đổi. <paramref name="ListChanged"/> = phiên mới hoặc đổi trạng thái: danh sách của mọi chủ kho cũng đổi.</summary>
public sealed record LiquidationSignal(Guid LotId, bool ListChanged);

public interface ILiquidationSignalQueue
{
    void Enqueue(LiquidationSignal signal);
}

public sealed record LiquidationAudience(IReadOnlyList<Guid> UserIds, bool AllDepotOwners);

/// <summary>
/// Gom tín hiệu rồi phát ở nền, để request nghiệp vụ không chờ và không bị lỗi vì realtime.
/// Nhiều thay đổi sát nhau của cùng một phiên (ví dụ trả giá liên tiếp) được gộp thành một tín hiệu.
/// </summary>
public sealed class LiquidationSignalPublisher(IServiceScopeFactory scopes, IHubContext<RealtimeHub> hub, ILogger<LiquidationSignalPublisher> logger)
    : BackgroundService, ILiquidationSignalQueue
{
    private static readonly TimeSpan Batch = TimeSpan.FromMilliseconds(250);
    private readonly Channel<LiquidationSignal> channel = Channel.CreateBounded<LiquidationSignal>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });

    public void Enqueue(LiquidationSignal signal) => channel.Writer.TryWrite(signal);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await channel.Reader.WaitToReadAsync(stoppingToken))
        {
            await Task.Delay(Batch, stoppingToken);
            var pending = new Dictionary<Guid, bool>();
            while (channel.Reader.TryRead(out var signal))
                pending[signal.LotId] = signal.ListChanged || pending.GetValueOrDefault(signal.LotId);
            foreach (var (lotId, listChanged) in pending)
            {
                try { await PublishAsync(new(lotId, listChanged), stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Mất tín hiệu không ảnh hưởng dữ liệu: giao diện vẫn tự tải lại định kỳ.
                    logger.LogWarning(ex, "Không phát được tín hiệu realtime cho phiên {LotId}.", lotId);
                }
            }
        }
    }

    public async Task PublishAsync(LiquidationSignal signal, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var audience = await AudienceAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), signal, ct);
        var groups = audience.UserIds.Select(RealtimeHub.UserGroup).ToList();
        if (audience.AllDepotOwners) groups.Add(RealtimeHub.RoleGroup("DEPOT_OWNER"));
        if (groups.Count == 0) return;
        await hub.Clients.Groups(groups).SendAsync(RealtimeHub.ChangedEvent, new { scope = "liquidation", lotId = signal.LotId }, ct);
    }

    /// <summary>Người cần biết: Seller của phiên, chủ kho đã đăng ký tham gia hoặc có thỏa thuận; phiên mới/đổi trạng thái thì thêm mọi chủ kho.</summary>
    public static async Task<LiquidationAudience> AudienceAsync(AppDbContext db, LiquidationSignal signal, CancellationToken ct = default)
    {
        var seller = await db.LiquidationLots.AsNoTracking().Where(x => x.Id == signal.LotId).Select(x => (Guid?)x.SellerId).SingleOrDefaultAsync(ct);
        if (seller == null) return new([], false);
        var participants = await db.LiquidationParticipations.AsNoTracking().Where(x => x.LotId == signal.LotId).Select(x => x.OwnerId).ToListAsync(ct);
        var buyers = await db.LiquidationAgreements.AsNoTracking().Where(x => x.LotId == signal.LotId).Select(x => x.BuyerId).ToListAsync(ct);
        return new(participants.Concat(buyers).Append(seller.Value).Distinct().ToList(), signal.ListChanged);
    }
}
