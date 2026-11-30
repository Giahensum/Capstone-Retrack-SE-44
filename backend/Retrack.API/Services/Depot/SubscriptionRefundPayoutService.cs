using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Retrack.API.Data;
using Retrack.API.Models;
using Retrack.API.Services.Payout;

namespace Retrack.API.Services.Depot;

/// <summary>Trạng thái chuyển tiền tự động của một yêu cầu hoàn tiền gói (cột payout_status).</summary>
public static class SubscriptionPayoutStatuses
{
    /// <summary>Chưa gửi được (thiếu số dư, không kiểm tra được số dư, nhà cung cấp không ghi nhận lệnh). Admin bấm Thử lại.</summary>
    public const string Pending = "PENDING";
    /// <summary>Đã/đang gửi lệnh, chờ nhà cung cấp xác nhận tiền đã tới.</summary>
    public const string Processing = "PROCESSING";
    /// <summary>Tiền đã chuyển thành công; yêu cầu hoàn đồng thời sang REFUNDED.</summary>
    public const string Paid = "PAID";
    /// <summary>Nhà cung cấp từ chối rõ ràng: chắc chắn chưa chuyển. Thử lại dùng khóa mới code-N.</summary>
    public const string Failed = "FAILED";
    /// <summary>Timeout/lỗi mạng: không biết lệnh đã được nhận chưa. Chỉ đối soát bằng CÙNG khóa, không gửi lệnh mới.</summary>
    public const string Unknown = "UNKNOWN";
    /// <summary>Admin đã chuyển tay và ghi nhận thay cho lệnh tự động.</summary>
    public const string Manual = "MANUAL";
}

/// <summary>
/// Chuyển tiền hoàn gói Depot tự động qua chi hộ (payOS hoặc mô phỏng). Chỉ cho hoàn tiền GÓI; RETRACK không giữ tiền hàng.
/// Giao thức an toàn lấy lại từ RefundEngine cũ: mã lệnh dạng chữ SR-yymmdd-XXXXXXXX là referenceId và khóa idempotency;
/// chỉ dùng code-N sau lỗi RÕ RÀNG khi Admin bấm Thử lại; gọi nhà cung cấp NGOÀI transaction; mọi chuyển trạng thái là CAS trên
/// (status, payout_status, payout_version); Unknown/timeout thành UNKNOWN và chỉ đối soát bằng cùng khóa; thiếu số dư hoặc không kiểm
/// tra được số dư thì để PENDING, không gọi nhà cung cấp. Hoàn tất (PAID → REFUNDED) khóa dòng depot như các thao tác hoàn tiền gói khác.
/// Hệ quả nghiệp vụ (rút kỳ, đóng đơn chuyển thiếu) vẫn gắn với lúc Admin DUYỆT như trước; lúc tiền tới chỉ đổi sang REFUNDED.
/// </summary>
public sealed class SubscriptionRefundPayoutService(AppDbContext db, IPayoutProviderResolver providers, TimeProvider clock, ILogger<SubscriptionRefundPayoutService> log)
{
    public sealed record BankSnapshot(string BankName, string Bin, string Account, string Holder);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    /// <summary>Nhà cung cấp không biết mã tham chiếu quá khoảng này kể từ lần gửi thì coi là chưa nhận lệnh.</summary>
    public static readonly TimeSpan NotFoundGrace = TimeSpan.FromMinutes(10);
    public const string BankHint = "Hãy để chủ kho nhập tài khoản ngân hàng ở trang Gói quản lý kho rồi Admin duyệt tài khoản đó, hoặc chuyển tay và ghi nhận mã giao dịch.";
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ============================ QUY TẮC THUẦN ============================

    /// <summary>SR-yymmdd-XXXXXXXX (ngày giờ Việt Nam). Trùng thì thêm hậu tố chữ -B, -C; KHÔNG dùng hậu tố số vì code-N là khóa gửi lại.</summary>
    public static string Code(DateTime nowUtc, string hex8, int collisionIndex = 0)
    {
        var vn = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc).AddHours(7);
        var code = $"SR-{vn:yyMMdd}-{hex8.ToUpperInvariant()}";
        return collisionIndex <= 0 ? code : code + "-" + (char)('A' + collisionIndex);
    }

    /// <summary>Khóa idempotency và referenceId: code ở lần gửi đầu, code-N từ lần thứ hai (chỉ tăng sau lỗi rõ ràng).</summary>
    public static string KeyFor(string code, int attempt) => attempt <= 1 ? code : $"{code}-{attempt}";

    /// <summary>Mô tả lệnh chi tối đa 20 ký tự (giới hạn payOS): "RETRACK HOAN " + 6 ký tự đầu phần hex của mã (19 ký tự).</summary>
    public static string Description(string code)
    {
        var parts = code.Split('-');
        var hex = parts.Length >= 3 ? parts[2] : code;
        return "RETRACK HOAN " + hex[..Math.Min(6, hex.Length)];
    }

    /// <summary>Ghi chú thân thiện cho chủ kho; không lộ mã lệnh, khóa idempotency hay lỗi nội bộ.</summary>
    public static string? OwnerNote(string? payoutStatus) => payoutStatus switch
    {
        SubscriptionPayoutStatuses.Paid => "Đã chuyển tiền hoàn về tài khoản ngân hàng đã duyệt của bạn.",
        SubscriptionPayoutStatuses.Pending or SubscriptionPayoutStatuses.Processing or SubscriptionPayoutStatuses.Unknown =>
            "RETRACK đang chuyển tiền hoàn về tài khoản ngân hàng đã duyệt của bạn.",
        SubscriptionPayoutStatuses.Failed => "Chuyển tiền hoàn chưa thành công, RETRACK đang kiểm tra và xử lý lại.",
        SubscriptionPayoutStatuses.Manual => "Admin đã chuyển tiền hoàn thủ công.",
        _ => null,
    };

    /// <summary>Thông điệp cho Admin sau khi bấm chuyển tự động/thử lại/đối soát.</summary>
    public static string AdminMessage(string refundStatus, string? payoutStatus) => refundStatus == "REFUNDED" && payoutStatus is SubscriptionPayoutStatuses.Paid
        ? "Tiền hoàn đã chuyển thành công; yêu cầu đã chuyển sang Đã chuyển tiền hoàn."
        : payoutStatus switch
        {
            SubscriptionPayoutStatuses.Processing => "Đã gửi lệnh chuyển tiền hoàn. Hệ thống tự đối soát và chuyển sang Đã chuyển tiền hoàn khi tiền tới.",
            SubscriptionPayoutStatuses.Pending => "Lệnh chuyển chưa gửi được (xem lý do trong chi tiết). Xử lý rồi bấm Thử lại.",
            SubscriptionPayoutStatuses.Failed => "Nhà cung cấp từ chối lệnh chuyển. Kiểm tra rồi Thử lại, hoặc chuyển tay và ghi nhận.",
            SubscriptionPayoutStatuses.Unknown => "Chưa rõ kết quả lệnh chuyển. Hệ thống sẽ đối soát bằng cùng mã lệnh; không chuyển tay khi chưa đối soát.",
            _ => "Đã cập nhật lệnh chuyển tiền hoàn.",
        };

    public static BankSnapshot? ParseSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<BankSnapshot>(json, Json);
            return s != null && PayoutBankRules.IsValidBin(s.Bin) && PayoutBankRules.IsValidAccountNumber(s.Account) ? s : null;
        }
        catch (JsonException) { return null; }
    }

    private static string SnapshotJson(User u) =>
        JsonSerializer.Serialize(new BankSnapshot(u.BankName ?? "", u.BankBin ?? "", u.BankAccountNumber ?? "", u.BankAccountName ?? ""), Json);

    // ============================ ĐIỀU KIỆN ============================

    /// <summary>
    /// Kiểm tra trước khi Admin bấm "Duyệt và chuyển tự động": nhà cung cấp dùng được (PAYOS thiếu khóa thì 409, không tự về mô phỏng)
    /// và chủ kho có tài khoản ngân hàng đã được Admin duyệt. Không đổi dữ liệu.
    /// </summary>
    public async Task EnsureCanAutoTransferAsync(Guid adminId, Guid refundId, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        var depotId = await db.DepotSubscriptionRefunds.AsNoTracking().Where(x => x.Id == refundId).Select(x => (Guid?)x.DepotId).FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Không tìm thấy yêu cầu hoàn tiền.");
        await providers.ResolveCurrentAsync(ct);
        await RequireOwnerBankAsync(depotId, ct);
    }

    private async Task RequireAdminAsync(Guid adminId, CancellationToken ct)
    {
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == adminId && u.IsActive && u.Role == "ADMIN", ct)) throw new DepotForbiddenException();
    }

    private async Task<User> RequireOwnerBankAsync(Guid depotId, CancellationToken ct)
    {
        var owner = await (from d in db.Depots join u in db.Users on d.OwnerId equals u.Id where d.Id == depotId select u).AsNoTracking().FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Không tìm thấy kho.");
        if (!owner.IsActive || owner.Role != "DEPOT_OWNER")
            throw new DepotConflictException("Tài khoản chủ kho không còn hoạt động nên không chuyển tự động được. Hãy chuyển tay và ghi nhận mã giao dịch nếu vẫn hoàn tiền.");
        var bank = PayoutBankRules.CheckBank(owner.BankBin, owner.BankAccountNumber, owner.BankAccountName, owner.BankStatus);
        if (!bank.Ready) throw new DepotConflictException($"{bank.Reason} Không thể chuyển tự động. {BankHint}");
        return owner;
    }

    // ============================ TẠO VÀ GỬI LỆNH ============================

    /// <summary>
    /// Tạo lệnh chuyển tự động cho yêu cầu đã APPROVED rồi gửi ngay. Idempotent: đã có lệnh (hoặc đã REFUNDED) thì trả về trạng thái hiện tại,
    /// nhiều request đồng thời chỉ một request tạo được lệnh (CAS trên payout_status IS NULL và payout_version).
    /// </summary>
    public async Task<DepotSubscriptionRefund> StartAsync(Guid refundId, Guid adminId, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        var r = await LoadAsync(refundId, ct);
        if (r.PayoutStatus != null || r.Status == "REFUNDED") return r;
        if (r.Status != "APPROVED") throw new DepotConflictException("Chỉ chuyển tự động cho yêu cầu hoàn tiền đã được duyệt.");
        if (r.ApprovedAmount is not > 0) throw new DepotConflictException("Yêu cầu hoàn chưa có số tiền duyệt.");
        var provider = await providers.ResolveCurrentAsync(ct);
        var owner = await RequireOwnerBankAsync(r.DepotId, ct);
        var snapshot = SnapshotJson(owner);
        var now = Now;
        string? code = null;
        for (var i = 0; i < 5 && code == null; i++)
        {
            var candidate = await NextCodeAsync(ct);
            try
            {
                var rows = await db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE depot_subscription_refunds SET payout_code = {candidate}, payout_provider = {provider.Name},
                    payout_status = 'PROCESSING', payout_attempt = 1, payout_bank_snapshot = CAST({snapshot} AS jsonb), payout_requested_by = {adminId},
                    payout_requested_at = {now}, payout_last_attempt_at = NULL, payout_fail_reason = NULL, payout_gateway_status = NULL, payout_provider_ref = NULL,
                    payout_version = payout_version + 1
                    WHERE id = {r.Id} AND status = 'APPROVED' AND payout_status IS NULL AND payout_version = {r.PayoutVersion}", ct);
                if (rows == 0) return await LoadAsync(refundId, ct); // request khác vừa tạo lệnh hoặc vừa chuyển tay
                code = candidate;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation) { /* trùng mã: sinh mã khác */ }
        }
        if (code == null) throw new InvalidOperationException("Không sinh được mã lệnh hoàn tiền duy nhất.");
        await AuditAsync(adminId, "SUBSCRIPTION_REFUND_PAYOUT_STARTED", r.Id,
            new { code, provider = provider.Name, amount = r.ApprovedAmount, account = PayoutBankRules.Mask(owner.BankAccountNumber), bin = owner.BankBin }, ct);
        return await DispatchAsync(r.Id, code, ct);
    }

    private async Task<DepotSubscriptionRefund> DispatchAsync(Guid id, string code, CancellationToken ct)
    {
        try { return await SubmitAsync(id, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            log.LogWarning(ex, "Gửi lệnh hoàn gói {Code} thất bại, worker đối soát sẽ xử lý.", code);
            return await LoadAsync(id, CancellationToken.None);
        }
    }

    /// <summary>
    /// Gửi lệnh đang PROCESSING chưa từng gửi ở lần thử này (payout_gateway_status NULL). Không mở transaction:
    /// chiếm lượt gửi (CAS, đặt SUBMITTING) → kiểm tra số dư → gọi nhà cung cấp → ghi kết quả (CAS).
    /// Accepted: giữ PROCESSING kèm mã nhà cung cấp. DefiniteFailure: FAILED. Unknown: UNKNOWN. Thiếu/không kiểm tra được số dư: PENDING, chưa gọi.
    /// </summary>
    public async Task<DepotSubscriptionRefund> SubmitAsync(Guid refundId, CancellationToken ct = default)
    {
        var r = await LoadAsync(refundId, ct);
        if (r.Status != "APPROVED" || r.PayoutStatus != SubscriptionPayoutStatuses.Processing || r.PayoutGatewayStatus != null) return r;
        var snap = ParseSnapshot(r.PayoutBankSnapshot);
        if (snap == null)
        {
            if (await CasAsync(r, SubscriptionPayoutStatuses.Failed, "Thiếu thông tin tài khoản ngân hàng của chủ kho trong lệnh.", null, gateway: "INVALID", setGateway: true))
                await OnFailedAsync(r, CancellationToken.None);
            return await LoadAsync(refundId, ct);
        }
        IPayoutProvider provider;
        try { provider = providers.GetByName(r.PayoutProvider ?? "SIMULATED"); }
        catch (DepotConflictException ex)
        {
            await CasAsync(r, SubscriptionPayoutStatuses.Pending, ex.Message, null);
            return await LoadAsync(refundId, ct);
        }
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE depot_subscription_refunds SET payout_gateway_status = 'SUBMITTING',
            payout_last_attempt_at = {Now}, payout_version = payout_version + 1
            WHERE id = {r.Id} AND status = 'APPROVED' AND payout_status = 'PROCESSING' AND payout_gateway_status IS NULL AND payout_version = {r.PayoutVersion}", ct);
        if (claimed == 0) return await LoadAsync(refundId, ct);
        r.PayoutVersion++; r.PayoutGatewayStatus = "SUBMITTING";
        var amount = r.ApprovedAmount!.Value;

        decimal balance;
        try { balance = await provider.GetBalanceAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Không kiểm tra được số dư trước khi hoàn gói {Code}.", r.PayoutCode);
            await CasAsync(r, SubscriptionPayoutStatuses.Pending, "Không kiểm tra được số dư tài khoản chi, chưa gửi lệnh. Hãy thử lại sau.", null, gateway: null, setGateway: true);
            return await LoadAsync(refundId, CancellationToken.None);
        }
        if (balance < amount)
        {
            if (await CasAsync(r, SubscriptionPayoutStatuses.Pending,
                    $"Số dư tài khoản chi ({MoneyFormat.Vnd(balance)} đ) không đủ cho lệnh {r.PayoutCode} ({MoneyFormat.Vnd(amount)} đ). Chưa gửi lệnh.", null, gateway: null, setGateway: true))
                await NotifyAdminsAsync(r, "Lệnh hoàn gói chờ do thiếu số dư",
                    $"Lệnh {r.PayoutCode} ({MoneyFormat.Vnd(amount)} đ) chưa gửi được vì số dư tài khoản chi không đủ. Nạp tiền rồi bấm Thử lại.", CancellationToken.None);
            return await LoadAsync(refundId, CancellationToken.None);
        }

        var key = KeyFor(r.PayoutCode!, r.PayoutAttempt);
        PayoutResult result;
        try { result = await provider.PayoutAsync(new(key, key, amount, Description(r.PayoutCode!), snap.Bin, snap.Account), ct); }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Gọi nhà cung cấp chi cho lệnh hoàn gói {Code} bị gián đoạn, coi là chưa rõ.", r.PayoutCode);
            result = new(PayoutOutcome.Unknown, null, "EXCEPTION", "Không nhận được phản hồi từ nhà cung cấp chi.");
        }
        switch (result.Outcome)
        {
            case PayoutOutcome.Accepted:
                await CasAsync(r, SubscriptionPayoutStatuses.Processing, null, result.ProviderRef, gateway: "ACCEPTED", setGateway: true);
                break;
            case PayoutOutcome.DefiniteFailure:
                if (await CasAsync(r, SubscriptionPayoutStatuses.Failed, Trim($"Nhà cung cấp từ chối lệnh chi: {result.Message ?? result.ErrorCode}"), null, gateway: "REJECTED", setGateway: true))
                    await OnFailedAsync(r, CancellationToken.None);
                break;
            default:
                await CasAsync(r, SubscriptionPayoutStatuses.Unknown, "Chưa rõ lệnh đã được nhận chưa (timeout/lỗi mạng). Đối soát bằng cùng khóa trước khi làm gì khác.",
                    null, gateway: "UNKNOWN", setGateway: true);
                break;
        }
        return await LoadAsync(refundId, CancellationToken.None);
    }

    // ============================ ĐỐI SOÁT ============================

    /// <summary>
    /// Hỏi nhà cung cấp về lệnh PROCESSING/UNKNOWN bằng CÙNG khóa. Succeeded → PAID và yêu cầu REFUNDED; Failed → FAILED;
    /// NotFound quá 10 phút kể từ lần gửi và chưa có mã nhà cung cấp → PENDING (Thử lại gửi lại cùng khóa).
    /// </summary>
    public async Task<DepotSubscriptionRefund> ReconcileAsync(Guid refundId, Guid? actorId = null, CancellationToken ct = default)
    {
        if (actorId.HasValue) await RequireAdminAsync(actorId.Value, ct);
        var r = await LoadAsync(refundId, ct);
        if (r.Status != "APPROVED" || r.PayoutStatus is not (SubscriptionPayoutStatuses.Processing or SubscriptionPayoutStatuses.Unknown)) return r;
        if (r.PayoutStatus == SubscriptionPayoutStatuses.Processing && r.PayoutGatewayStatus == null) return await SubmitAsync(refundId, ct);
        var provider = providers.GetByName(r.PayoutProvider ?? "SIMULATED");
        var status = await provider.GetPayoutAsync(KeyFor(r.PayoutCode!, r.PayoutAttempt), ct);
        switch (status.Status)
        {
            case PayoutStatus.Succeeded:
                await FinalizePaidAsync(r, status.ProviderRef, actorId, ct);
                break;
            case PayoutStatus.Failed:
                if (await CasAsync(r, SubscriptionPayoutStatuses.Failed, Trim($"Nhà cung cấp báo chuyển thất bại: {status.Message}"), status.ProviderRef, gateway: "FAILED", setGateway: true, actor: actorId))
                    await OnFailedAsync(r, ct);
                break;
            case PayoutStatus.Processing:
                if (r.PayoutStatus == SubscriptionPayoutStatuses.Unknown)
                    await CasAsync(r, SubscriptionPayoutStatuses.Processing, null, status.ProviderRef, gateway: "PROCESSING", setGateway: true, actor: actorId);
                else await SetGatewayAsync(r, "PROCESSING", status.ProviderRef);
                break;
            default:
                if (r.PayoutProviderRef == null && r.PayoutLastAttemptAt != null && Now - DateTime.SpecifyKind(r.PayoutLastAttemptAt.Value, DateTimeKind.Utc) >= NotFoundGrace)
                    await CasAsync(r, SubscriptionPayoutStatuses.Pending, "Nhà cung cấp không ghi nhận lệnh sau 10 phút: coi là chưa nhận. Thử lại sẽ gửi lại cùng khóa.",
                        null, gateway: "NOT_FOUND", setGateway: true, actor: actorId);
                else await SetGatewayAsync(r, "NOT_FOUND", null);
                break;
        }
        return await LoadAsync(refundId, ct);
    }

    /// <summary>Tiền đã tới: trong một transaction có khóa dòng depot, PAID + yêu cầu REFUNDED (mã giao dịch = mã nhà cung cấp), thông báo chủ kho.</summary>
    private async Task<bool> FinalizePaidAsync(DepotSubscriptionRefund r, string? providerRef, Guid? actorId, CancellationToken ct)
    {
        var reference = providerRef ?? r.PayoutProviderRef ?? KeyFor(r.PayoutCode!, r.PayoutAttempt);
        var now = Now;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Cùng khóa dòng depot với duyệt/ghi nhận chuyển tay để không chạy song song với Admin ghi nhận tay.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM depots WHERE id = {r.DepotId} FOR UPDATE", ct);
        var ownerId = await db.Depots.AsNoTracking().Where(d => d.Id == r.DepotId).Select(d => d.OwnerId).SingleAsync(ct);
        var rows = await db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE depot_subscription_refunds SET status = 'REFUNDED',
            refunded_by = COALESCE(payout_requested_by, decided_by), refunded_at = {now}, refund_reference = {reference},
            payout_status = 'PAID', payout_paid_at = {now}, payout_provider_ref = COALESCE(CAST({providerRef} AS varchar), payout_provider_ref),
            payout_gateway_status = 'SUCCEEDED', payout_fail_reason = NULL, payout_version = payout_version + 1
            WHERE id = {r.Id} AND status = 'APPROVED' AND payout_status = {r.PayoutStatus} AND payout_version = {r.PayoutVersion}", ct);
        if (rows == 0) { await tx.RollbackAsync(ct); return false; }
        var orderCode = await db.DepotSubscriptionOrders.AsNoTracking().Where(o => o.Id == r.OrderId).Select(o => o.OrderCode).SingleAsync(ct);
        db.Notifications.Add(Notification.ForDepot(ownerId, r.DepotId, "SUBSCRIPTION", "Đã chuyển tiền hoàn gói",
            $"Đơn gói #{orderCode}: RETRACK đã chuyển hoàn {MoneyFormat.Vnd(r.ApprovedAmount ?? 0)} đ về tài khoản ngân hàng đã duyệt của bạn, mã giao dịch {reference}. Liên hệ Admin nếu chưa nhận được.",
            targetType: "SUBSCRIPTION", targetId: r.DepotId));
        db.AuditLogs.Add(Audit(actorId, "SUBSCRIPTION_REFUND_PAYOUT_PAID", r.Id, new { from = r.PayoutStatus }, new { r.PayoutCode, r.ApprovedAmount, reference, refundStatus = "REFUNDED" }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return true;
    }

    // ============================ THAO TÁC CỦA ADMIN ============================

    /// <summary>
    /// FAILED: lần gửi mới với khóa mới code-N, chụp lại tài khoản hiện tại đã duyệt và nhà cung cấp đang chọn.
    /// PENDING: gửi lại CÙNG khóa và cùng tài khoản đã chụp (trừ khi lệnh chưa từng được gửi). Tài khoản chủ kho vẫn phải còn được duyệt.
    /// </summary>
    public async Task<DepotSubscriptionRefund> RetryAsync(Guid refundId, Guid adminId, CancellationToken ct = default)
    {
        await RequireAdminAsync(adminId, ct);
        var r = await LoadAsync(refundId, ct);
        if (r.Status != "APPROVED" || r.PayoutStatus is not (SubscriptionPayoutStatuses.Failed or SubscriptionPayoutStatuses.Pending))
            throw new DepotConflictException("Chỉ thử lại lệnh hoàn đang chờ gửi (PENDING) hoặc thất bại (FAILED). Lệnh đang chạy hoặc chưa rõ cần Đối soát.");
        var failed = r.PayoutStatus == SubscriptionPayoutStatuses.Failed;
        var owner = await RequireOwnerBankAsync(r.DepotId, ct);
        var providerName = failed ? (await providers.ResolveCurrentAsync(ct)).Name : providers.GetByName(r.PayoutProvider ?? "SIMULATED").Name;
        var snapshot = failed || r.PayoutLastAttemptAt == null ? SnapshotJson(owner) : null;
        if (!await CasAsync(r, SubscriptionPayoutStatuses.Processing, null, null, gateway: null, setGateway: true, bumpAttempt: failed, clearProviderRef: failed,
                snapshot: snapshot, providerName: providerName, actor: adminId))
            throw new DepotConflictException("Lệnh hoàn vừa được xử lý bởi thao tác khác. Hãy tải lại.");
        return await DispatchAsync(r.Id, r.PayoutCode!, ct);
    }

    /// <summary>Lệnh cần đối soát: PROCESSING/UNKNOWN có lần gửi cuối (hoặc lúc tạo) cũ hơn minAge, cũ nhất trước.</summary>
    public async Task<List<Guid>> DueForReconcileAsync(TimeSpan minAge, int take, CancellationToken ct = default)
    {
        var cutoff = Now - minAge;
        return await db.DepotSubscriptionRefunds.AsNoTracking()
            .Where(r => r.Status == "APPROVED" && (r.PayoutStatus == SubscriptionPayoutStatuses.Processing || r.PayoutStatus == SubscriptionPayoutStatuses.Unknown)
                && (r.PayoutLastAttemptAt ?? r.PayoutRequestedAt) <= cutoff)
            .OrderBy(r => r.PayoutLastAttemptAt ?? r.PayoutRequestedAt).ThenBy(r => r.Id).Take(Math.Clamp(take, 1, 200)).Select(r => r.Id).ToListAsync(ct);
    }

    // ============================ HỖ TRỢ NỘI BỘ ============================

    private async Task<DepotSubscriptionRefund> LoadAsync(Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        return await db.DepotSubscriptionRefunds.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new KeyNotFoundException("Không tìm thấy yêu cầu hoàn tiền.");
    }

    private async Task<string> NextCodeAsync(CancellationToken ct)
    {
        var hex = Guid.NewGuid().ToString("N")[..8];
        for (var i = 0; i < 25; i++)
        {
            var code = Code(Now, hex, i);
            if (!await db.DepotSubscriptionRefunds.AsNoTracking().AnyAsync(r => r.PayoutCode == code, ct)) return code;
        }
        throw new InvalidOperationException("Không sinh được mã lệnh hoàn tiền duy nhất.");
    }

    /// <summary>Compare-and-swap phần chuyển tiền trên (status APPROVED, payout_status, payout_version). Ghi audit mỗi lần đổi. Trả false nếu thao tác khác đã đổi lệnh.</summary>
    private async Task<bool> CasAsync(DepotSubscriptionRefund r, string to, string? reason, string? providerRef, string? gateway = null, bool setGateway = false,
        bool bumpAttempt = false, bool clearProviderRef = false, string? snapshot = null, string? providerName = null, Guid? actor = null)
    {
        var inc = bumpAttempt ? 1 : 0;
        var rows = await db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE depot_subscription_refunds SET payout_status = {to}, payout_fail_reason = CAST({reason} AS text),
            payout_provider_ref = CASE WHEN {clearProviderRef} THEN NULL ELSE COALESCE(CAST({providerRef} AS varchar), payout_provider_ref) END,
            payout_gateway_status = CASE WHEN {setGateway} THEN CAST({gateway} AS varchar) ELSE payout_gateway_status END,
            payout_bank_snapshot = COALESCE(CAST({snapshot} AS jsonb), payout_bank_snapshot),
            payout_provider = COALESCE(CAST({providerName} AS varchar), payout_provider),
            payout_attempt = payout_attempt + {inc}, payout_version = payout_version + 1
            WHERE id = {r.Id} AND status = 'APPROVED' AND payout_status = {r.PayoutStatus} AND payout_version = {r.PayoutVersion}", CancellationToken.None);
        if (rows != 1) return false;
        var from = r.PayoutStatus;
        r.PayoutStatus = to; r.PayoutVersion++; r.PayoutAttempt += inc;
        if (setGateway) r.PayoutGatewayStatus = gateway;
        if (clearProviderRef) r.PayoutProviderRef = null; else if (providerRef != null) r.PayoutProviderRef = providerRef;
        await AuditAsync(actor, "SUBSCRIPTION_REFUND_PAYOUT_" + to, r.Id,
            new { r.PayoutCode, from, to, attempt = r.PayoutAttempt, gateway, providerRef, reason }, CancellationToken.None);
        return true;
    }

    private Task SetGatewayAsync(DepotSubscriptionRefund r, string gateway, string? providerRef) =>
        db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE depot_subscription_refunds SET payout_gateway_status = {gateway},
            payout_provider_ref = COALESCE(payout_provider_ref, CAST({providerRef} AS varchar))
            WHERE id = {r.Id} AND payout_status = {r.PayoutStatus} AND payout_version = {r.PayoutVersion} AND payout_gateway_status IS NOT NULL");

    private async Task OnFailedAsync(DepotSubscriptionRefund r, CancellationToken ct)
    {
        var ownerId = await db.Depots.AsNoTracking().Where(d => d.Id == r.DepotId).Select(d => d.OwnerId).SingleAsync(ct);
        var orderCode = await db.DepotSubscriptionOrders.AsNoTracking().Where(o => o.Id == r.OrderId).Select(o => o.OrderCode).SingleAsync(ct);
        db.Notifications.Add(Notification.ForDepot(ownerId, r.DepotId, "SUBSCRIPTION", "Chuyển tiền hoàn gói chưa thành công",
            $"Đơn gói #{orderCode}: lần chuyển tiền hoàn {MoneyFormat.Vnd(r.ApprovedAmount ?? 0)} đ chưa thành công. RETRACK đang kiểm tra và xử lý lại, bạn không cần gửi lại yêu cầu.",
            targetType: "SUBSCRIPTION", targetId: r.DepotId));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        await NotifyAdminsAsync(r, "Lệnh hoàn gói thất bại",
            $"Lệnh {r.PayoutCode} ({MoneyFormat.Vnd(r.ApprovedAmount ?? 0)} đ) bị từ chối hoặc thất bại. Kiểm tra tài khoản chủ kho rồi Thử lại, hoặc chuyển tay.", ct);
    }

    private async Task NotifyAdminsAsync(DepotSubscriptionRefund r, string title, string message, CancellationToken ct)
    {
        var admins = await db.Users.AsNoTracking().Where(u => u.Role == "ADMIN" && u.IsActive).OrderBy(u => u.Id).Select(u => u.Id).Take(20).ToListAsync(ct);
        foreach (var a in admins)
            db.Notifications.Add(new Notification { UserId = a, Category = "SUBSCRIPTION", TargetType = "SUBSCRIPTION_REFUND", TargetId = r.Id, Title = title, Message = message, CreatedAt = Now });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private async Task AuditAsync(Guid? actor, string action, Guid id, object data, CancellationToken ct)
    {
        db.AuditLogs.Add(Audit(actor, action, id, null, data));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private AuditLog Audit(Guid? actor, string action, Guid id, object? oldData, object? newData) => new()
    {
        UserId = actor, Action = action, EntityName = "depot_subscription_refunds", EntityId = id,
        OldData = oldData == null ? null : JsonSerializer.Serialize(oldData, Json), NewData = newData == null ? null : JsonSerializer.Serialize(newData, Json), CreatedAt = Now,
    };

    private static string Trim(string? s) => s is { Length: > 500 } ? s[..500] : s ?? "";
}

/// <summary>Định kỳ đối soát lệnh hoàn gói PROCESSING/UNKNOWN (Payout:Worker; mặc định 30 giây, tuổi tối thiểu 30 giây). Mỗi lệnh một DbContext riêng.</summary>
public sealed class SubscriptionRefundPayoutWorker(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<PayoutWorkerOptions> options,
    ILogger<SubscriptionRefundPayoutWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        using var timer = new PeriodicTimer(options.Value.ReconcileInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception ex) { logger.LogWarning(ex, "Đối soát lệnh hoàn gói thất bại, sẽ thử lại ở lượt sau."); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Một lượt đối soát. Trả số lệnh đã chạm tới.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        List<Guid> ids;
        await using (var scope = scopes.CreateAsyncScope())
            ids = await scope.ServiceProvider.GetRequiredService<SubscriptionRefundPayoutService>().DueForReconcileAsync(options.Value.ReconcileMinAge, options.Value.ReconcileBatchSize, ct);
        var touched = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<SubscriptionRefundPayoutService>().ReconcileAsync(id, null, ct);
                touched++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Không đối soát được lệnh hoàn gói {RefundId}.", id); }
        }
        return touched;
    }
}
