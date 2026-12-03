using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;

namespace Retrack.API.Services.Realtime;

public static class RealtimeScopes
{
    public const string Liquidation = "liquidation";
    public const string Pickup = "pickup";
    public const string Batch = "batch";
    public const string Partnership = "partnership";
    /// <summary>Thông báo mới của một tài khoản; Id là mã tài khoản.</summary>
    public const string Notification = "notification";
    /// <summary>Ca làm/khu vực điều phối; Id là mã khu vực.</summary>
    public const string Shift = "shift";
    /// <summary>Giá thu mua của kho; Id là mã kho.</summary>
    public const string Price = "price";
    /// <summary>Việc chờ Admin xử lý (xác minh, gói dịch vụ, hoàn tiền, báo bỏ mua).</summary>
    public const string Admin = "admin";
    public static readonly Guid AdminQueue = new("a0000000-0000-0000-0000-00000000ad01");
    /// <summary>Nội bộ: thay đổi chuyến vận chuyển, phát đi dưới dạng <see cref="Batch"/> của lô tương ứng.</summary>
    public const string Transport = "transport";
}

/// <summary>Một đối tượng nghiệp vụ vừa đổi. <paramref name="ListChanged"/>: danh sách chung (phiên đấu giá, chợ lô) cũng đổi.</summary>
public sealed record RealtimeSignal(string Scope, Guid Id, bool ListChanged = false);

public interface IRealtimeSignalQueue
{
    void Enqueue(RealtimeSignal signal);
}

/// <summary>Người nhận tín hiệu: danh sách tài khoản, và (nếu có) mọi tài khoản của một vai trò.</summary>
public sealed record RealtimeAudience(string Scope, Guid Id, IReadOnlyList<Guid> UserIds, string? BroadcastRole = null);

/// <summary>
/// Gom tín hiệu rồi phát ở nền, để request nghiệp vụ không chờ và không bị lỗi vì realtime.
/// Nhiều thay đổi sát nhau của cùng một đối tượng được gộp thành một tín hiệu.
/// </summary>
public sealed class RealtimeSignalPublisher(IServiceScopeFactory scopes, IHubContext<RealtimeHub> hub, ILogger<RealtimeSignalPublisher> logger)
    : BackgroundService, IRealtimeSignalQueue
{
    private static readonly TimeSpan Batching = TimeSpan.FromMilliseconds(250);
    private readonly Channel<RealtimeSignal> channel = Channel.CreateBounded<RealtimeSignal>(
        new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropOldest });

    public void Enqueue(RealtimeSignal signal) => channel.Writer.TryWrite(signal);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await channel.Reader.WaitToReadAsync(stoppingToken))
        {
            await Task.Delay(Batching, stoppingToken);
            var pending = new Dictionary<(string Scope, Guid Id), bool>();
            while (channel.Reader.TryRead(out var signal))
            {
                var key = (signal.Scope, signal.Id);
                pending[key] = signal.ListChanged || pending.GetValueOrDefault(key);
            }
            foreach (var (key, listChanged) in pending)
            {
                try { await PublishAsync(new(key.Scope, key.Id, listChanged), stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Mất tín hiệu không ảnh hưởng dữ liệu: giao diện vẫn tự tải lại định kỳ.
                    logger.LogWarning(ex, "Không phát được tín hiệu realtime {Scope} {Id}.", key.Scope, key.Id);
                }
            }
        }
    }

    public async Task PublishAsync(RealtimeSignal signal, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var audience = await AudienceAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), signal, ct);
        var groups = audience.UserIds.Select(RealtimeHub.UserGroup).ToList();
        if (audience.BroadcastRole != null) groups.Add(RealtimeHub.RoleGroup(audience.BroadcastRole));
        if (groups.Count == 0) return;
        await hub.Clients.Groups(groups).SendAsync(RealtimeHub.ChangedEvent, new { scope = audience.Scope, id = audience.Id }, ct);
    }

    public static Task<RealtimeAudience> AudienceAsync(AppDbContext db, RealtimeSignal signal, CancellationToken ct = default) => signal.Scope switch
    {
        RealtimeScopes.Liquidation => LiquidationAsync(db, signal, ct),
        RealtimeScopes.Pickup => PickupAsync(db, signal, ct),
        RealtimeScopes.Batch => BatchAsync(db, signal, ct),
        RealtimeScopes.Transport => TransportAsync(db, signal, ct),
        RealtimeScopes.Partnership => PartnershipAsync(db, signal, ct),
        RealtimeScopes.Notification => Task.FromResult(To(signal.Scope, signal.Id, [signal.Id])),
        RealtimeScopes.Shift => ShiftAsync(db, signal, ct),
        RealtimeScopes.Price => PriceAsync(db, signal, ct),
        RealtimeScopes.Admin => Task.FromResult(new RealtimeAudience(signal.Scope, signal.Id, [], "ADMIN")),
        _ => Task.FromResult(Nobody(signal)),
    };

    private static RealtimeAudience Nobody(RealtimeSignal s) => new(s.Scope, s.Id, []);
    private static RealtimeAudience To(string scope, Guid id, IEnumerable<Guid?> users, string? role = null) =>
        new(scope, id, users.Where(x => x.HasValue && x.Value != Guid.Empty).Select(x => x!.Value).Distinct().ToList(), role);

    /// <summary>Seller của phiên, chủ kho đã đăng ký hoặc có thỏa thuận; phiên mới/đổi trạng thái thì thêm mọi chủ kho.</summary>
    private static async Task<RealtimeAudience> LiquidationAsync(AppDbContext db, RealtimeSignal s, CancellationToken ct)
    {
        var seller = await db.LiquidationLots.AsNoTracking().Where(x => x.Id == s.Id).Select(x => (Guid?)x.SellerId).SingleOrDefaultAsync(ct);
        if (seller == null) return Nobody(s);
        var participants = await db.LiquidationParticipations.AsNoTracking().Where(x => x.LotId == s.Id).Select(x => (Guid?)x.OwnerId).ToListAsync(ct);
        var buyers = await db.LiquidationAgreements.AsNoTracking().Where(x => x.LotId == s.Id).Select(x => (Guid?)x.BuyerId).ToListAsync(ct);
        return To(s.Scope, s.Id, participants.Concat(buyers).Append(seller), s.ListChanged ? "DEPOT_OWNER" : null);
    }

    /// <summary>Đơn thu gom: Seller tạo đơn và chủ của kho nhận đơn.</summary>
    private static async Task<RealtimeAudience> PickupAsync(AppDbContext db, RealtimeSignal s, CancellationToken ct)
    {
        var row = await db.PickupRequests.AsNoTracking().Where(p => p.Id == s.Id)
            .Select(p => new { Seller = (Guid?)p.SellerId, Owner = db.Depots.Where(d => d.Id == p.TargetDepotId).Select(d => (Guid?)d.OwnerId).FirstOrDefault() })
            .SingleOrDefaultAsync(ct);
        return row == null ? Nobody(s) : To(s.Scope, s.Id, [row.Seller, row.Owner]);
    }

    /// <summary>Lô hàng: chủ kho xuất lô và nhà máy được nhắm tới; lô vào/ra chợ chung thì thêm mọi nhà máy.</summary>
    private static async Task<RealtimeAudience> BatchAsync(AppDbContext db, RealtimeSignal s, CancellationToken ct)
    {
        var row = await db.InventoryBatches.AsNoTracking().Where(b => b.Id == s.Id)
            .Select(b => new
            {
                Owner = db.Depots.Where(d => d.Id == b.DepotId).Select(d => (Guid?)d.OwnerId).FirstOrDefault(),
                Target = db.Factories.Where(f => f.Id == b.TargetFactoryId).Select(f => (Guid?)f.OwnerId).FirstOrDefault(),
                Direct = db.Factories.Where(f => f.Id == b.DirectOfferFactoryId).Select(f => (Guid?)f.OwnerId).FirstOrDefault(),
            }).SingleOrDefaultAsync(ct);
        return row == null ? Nobody(s) : To(RealtimeScopes.Batch, s.Id, [row.Owner, row.Target, row.Direct], s.ListChanged ? "FACTORY" : null);
    }

    private static async Task<RealtimeAudience> TransportAsync(AppDbContext db, RealtimeSignal s, CancellationToken ct)
    {
        var batch = await db.TransportJobs.AsNoTracking().Where(j => j.Id == s.Id).Select(j => (Guid?)j.BatchId).SingleOrDefaultAsync(ct);
        return batch == null ? Nobody(s) : await BatchAsync(db, new(RealtimeScopes.Batch, batch.Value), ct);
    }

    private static async Task<RealtimeAudience> ShiftAsync(AppDbContext db, RealtimeSignal s, CancellationToken ct)
    {
        var owner = await db.EmployeeCollectionAreas.AsNoTracking().Where(a => a.Id == s.Id)
            .Select(a => db.Depots.Where(d => d.Id == a.DepotId).Select(d => (Guid?)d.OwnerId).FirstOrDefault()).SingleOrDefaultAsync(ct);
        return To(s.Scope, s.Id, [owner]);
    }

    private static async Task<RealtimeAudience> PriceAsync(AppDbContext db, RealtimeSignal s, CancellationToken ct) =>
        To(s.Scope, s.Id, [await db.Depots.AsNoTracking().Where(d => d.Id == s.Id).Select(d => (Guid?)d.OwnerId).SingleOrDefaultAsync(ct)]);

    private static async Task<RealtimeAudience> PartnershipAsync(AppDbContext db, RealtimeSignal s, CancellationToken ct)
    {
        var row = await db.FactoryDepotPartnerships.AsNoTracking().Where(p => p.Id == s.Id)
            .Select(p => new
            {
                Owner = db.Depots.Where(d => d.Id == p.DepotId).Select(d => (Guid?)d.OwnerId).FirstOrDefault(),
                Factory = db.Factories.Where(f => f.Id == p.FactoryId).Select(f => (Guid?)f.OwnerId).FirstOrDefault(),
            }).SingleOrDefaultAsync(ct);
        return row == null ? Nobody(s) : To(s.Scope, s.Id, [row.Owner, row.Factory]);
    }
}
