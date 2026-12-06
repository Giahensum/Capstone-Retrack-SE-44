using System.Security.Cryptography;
using System.Text;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.Models;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Shared;

namespace Retrack.API.Services.Employee;

public sealed record AvailabilityInput(string Status, string? Reason);

public sealed class EmployeeDispatchService(IEmployeeDispatchRepository repository, IStaffUnitOfWork work, TimeProvider? clock = null)
{
    // Giới hạn hỗ trợ từ địa điểm Seller tới tâm vùng nhận (8 km: phủ các vùng lân cận cùng cụm mà không kéo sang ngoại thành xa như Túy Loan).
    public const double MaxSupportDistanceMeters = 8000;
    // Khi điều phối hỗ trợ sang vùng lân cận, mỗi đơn đang phụ trách cộng tương đương 1 km để san tải đều giữa các vùng gần nhau.
    public const double SupportWorkloadPenaltyMeters = 1000;
    private const string HeldByFullPrefix = "HELD_BY_FULL:";
    // Các tiến trình điều phối dùng cùng khóa; check-in vẫn khóa bản ghi pickup.
    public Task LockAsync(CancellationToken ct) => repository.LockAsync(ct);

    public async Task<object> MineAsync(Guid userId, CancellationToken ct)
    {
        if (!await repository.HasStaffAsync(userId, null, ct)) throw new DepotForbiddenException();
        return await repository.MineAsync(userId, (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime, ct);
    }

    public async Task ChangeAvailabilityAsync(Guid userId, Guid shiftId, AvailabilityInput input, CancellationToken ct)
    {
        if (input.Status is not ("AVAILABLE" or "FULL" or "STOPPED"))
            throw new ArgumentException("Trạng thái phải là AVAILABLE, FULL hoặc STOPPED.");
        var reason = input.Reason?.Trim();
        if (input.Status != "AVAILABLE" && (reason == null || reason.Length is < 10 or > 1000))
            throw new ArgumentException("Hãy nhập lý do từ 10 đến 1.000 ký tự.");
        await using var tx = await work.BeginAsync(ct);
        await LockAsync(ct);
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var shift = await repository.FindShiftAsync(shiftId, userId, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy ca của bạn.");
        var area = await repository.AreaAsync(shift.AreaId, ct);
        if (!await repository.HasStaffAsync(userId, area.DepotId, ct)) throw new DepotForbiddenException();
        if (shift.StartsAt > now || shift.EndsAt <= now) throw new DepotConflictException("Ca chưa bắt đầu hoặc đã kết thúc.");
        if (shift.Availability == "STOPPED" && input.Status != "STOPPED")
            throw new DepotConflictException("Ca đã ngừng. Chủ kho cần bố trí ca mới.");
        if (shift.Availability == input.Status) { await tx.CommitAsync(ct); return; }
        shift.Availability = input.Status;
        shift.Reason = input.Status == "AVAILABLE" ? null : reason;
        shift.UpdatedAt = now;
        await work.SaveAsync(ct);
        // Tạm dừng chở hàng về (FULL): giữ tạm đơn chưa check-in để khi nhân viên mở lại (AVAILABLE) trả về đúng pool của họ, KHÔNG đẩy sang người khác.
        // Ngừng hẳn ca (STOPPED): chuyển ngay đơn chưa check-in (kể cả đơn từng giữ tạm khi FULL) sang nhân viên lân cận cùng kho; đơn đã check-in vẫn giữ lại.
        var unstartedIds = await repository.UnstartedAsync(area.DepotId, userId, ct);
        if (input.Status == "FULL")
        {
            var holdMarker = $"{HeldByFullPrefix}{userId:N}";
            foreach (var id in unstartedIds)
            {
                var pickup = await repository.LockPickupAsync(id, ct);
                if (pickup == null || pickup.Status != "SCHEDULED" || pickup.AcceptedCollectorId != userId
                    || !string.IsNullOrEmpty(pickup.CheckinImageUrl) || await repository.HasCheckInAsync(id, ct))
                    continue;
                pickup.AcceptedCollectorId = null;
                pickup.Status = "PENDING";
                pickup.UpdatedAt = now;
                repository.AddEvent(new EmployeeDispatchEvent
                {
                    PickupId = id,
                    FromEmployeeId = userId,
                    ToEmployeeId = null,
                    Reason = reason!,
                    CreatedAt = now,
                });
                await TouchQueue(id, holdMarker, now, ct);
            }
            await work.SaveAsync(ct);
            await CreateShiftHandoverDraftAsync(area.DepotId, shift.Id, userId, input.Status, now, ct);
        }
        else if (input.Status == "STOPPED")
        {
            var heldIds = await repository.HeldByEmployeeAsync(area.DepotId, userId, ct);
            foreach (var id in unstartedIds.Concat(heldIds).Distinct())
            {
                await AssignLockedAsync(id, now, reason!, ct);
                // Cập nhật tải công việc trong cùng transaction trước khi chọn người cho đơn tiếp theo.
                await work.SaveAsync(ct);
            }
            // Gom toàn bộ đơn đã hoàn tất trong ca của nhân viên thành 1 phiếu nhập nháp (chưa cộng tồn kho) để chủ kho kiểm đếm thực tế.
            await CreateShiftHandoverDraftAsync(area.DepotId, shift.Id, userId, input.Status, now, ct);
        }
        else if (input.Status == "AVAILABLE")
        {
            var heldIds = await repository.HeldByEmployeeAsync(area.DepotId, userId, ct);
            foreach (var id in heldIds)
            {
                await AssignLockedAsync(id, now, "Nhân viên mở nhận đơn lại, tiếp tục xử lý đơn đã tạm giữ", ct);
                await work.SaveAsync(ct);
            }
        }
        var owner = await repository.OwnerIdAsync(area.DepotId, ct);
        var empName = await repository.EmployeeNameAsync(userId, ct);
        repository.AddNotification(new Notification { UserId = owner, DepotId = area.DepotId, Category = "PICKUP", Title = "Cập nhật ca thu gom",
            Message = $"Nhân viên {empName}: {(input.Status == "FULL" ? "Báo đầy xe" : input.Status == "STOPPED" ? "Ngừng ca" : "Sẵn sàng nhận đơn")}. {reason}" });
        await work.SaveAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static readonly Dictionary<string, string> MaterialNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PET"] = "Nhựa PET", ["HDPE"] = "Nhựa HDPE", ["PVC"] = "Nhựa PVC",
        ["PAPER"] = "Giấy", ["CARDBOARD"] = "Giấy carton", ["ALUMINUM"] = "Nhôm",
        ["IRON"] = "Sắt", ["STEEL"] = "Thép", ["COPPER"] = "Đồng",
        ["ELECTRONIC_WASTE"] = "Rác thải điện tử", ["OTHER"] = "Phế liệu khác",
    };

    private async Task CreateShiftHandoverDraftAsync(Guid depotId, Guid shiftId, Guid employeeId, string availability, DateTime now, CancellationToken ct)
    {
        var pickups = await repository.PendingShiftIntakePickupsAsync(depotId, employeeId, ct);
        var withItems = pickups.Where(p => p.Items.Count > 0).ToList();
        if (withItems.Count == 0) return;

        var empName = await repository.EmployeeNameAsync(employeeId, ct);
        var vnTime = now.AddHours(7);
        var receiptId = Guid.NewGuid();
        var grouped = withItems
            .SelectMany(p => p.Items.Select(i => new { PickupId = p.Id, Material = MaterialCatalog.Normalize(i.MaterialType), i.WeightKg, i.SubTotal }))
            .GroupBy(x => x.Material, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (grouped.Count == 0) return;

        var lines = new List<DepotStockLine>(grouped.Count);
        decimal totalPurchaseCost = 0;
        decimal totalKg = 0;
        for (var i = 0; i < grouped.Count; i++)
        {
            var g = grouped[i];
            var qty = decimal.Round(g.Sum(x => x.WeightKg), 3, MidpointRounding.AwayFromZero);
            if (qty <= 0) continue;
            var cost = decimal.Round(g.Sum(x => x.SubTotal), 0, MidpointRounding.AwayFromZero);
            var refPrice = decimal.Round(cost / qty, 0, MidpointRounding.AwayFromZero);
            var orderGroups = g.GroupBy(x => x.PickupId).ToList();
            static string ShortCode(Guid pid)
            {
                var hex = pid.ToString("N").ToUpperInvariant();
                return hex[20..28] == "00000000" ? $"#{hex[^4..]}" : $"#{hex[..8]}";
            }
            var orderLines = orderGroups.Select(og => $"• {ShortCode(og.Key)}: {og.Sum(x => x.WeightKg):0.##} kg");
            var note = $"NV khai báo {qty:0.##} kg từ {orderGroups.Count} đơn:\n{string.Join("\n", orderLines)}";
            if (note.Length > 1000) note = note[..1000];
            var label = MaterialNames.GetValueOrDefault(g.Key, g.Key);
            lines.Add(new DepotStockLine
            {
                ReceiptId = receiptId,
                Kind = "MATERIAL",
                MaterialType = g.Key,
                Name = label,
                Unit = "kg",
                Quantity = qty,
                ReferencePrice = refPrice,
                DirectCost = 0,
                AllocatedCost = cost,
                ConditionNote = note,
                Position = lines.Count,
            });
            totalPurchaseCost += cost;
            totalKg += qty;
        }
        if (lines.Count == 0) return;

        var actionText = availability == "FULL" ? "đầy xe" : "ngừng ca";
        var reference = $"Bàn giao ca thu gom ({actionText}) — {empName} ({withItems.Count} đơn · {vnTime:HH:mm dd/MM})";
        if (reference.Length > 255) reference = reference[..255];
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{receiptId:N}:{reference}:{totalPurchaseCost}")));

        var receipt = new DepotStockReceipt
        {
            Id = receiptId,
            DepotId = depotId,
            CreatedBy = employeeId,
            SourceType = "EXTERNAL_PURCHASE",
            SourceRevision = $"EMPLOYEE_SHIFT_HANDOVER:{shiftId:N}",
            Reference = reference,
            Status = "DRAFT",
            ReceivedAt = now,
            PurchaseCost = totalPurchaseCost,
            CostsConfirmed = true,
            RequestHash = hash,
            Lines = lines,
            Expenses = [],
        };
        repository.AddStockReceipt(receipt);
        foreach (var p in withItems)
        {
            p.DispatchReviewReason = $"SHIFT_INTAKE_DRAFTED:{receiptId:N}";
            p.UpdatedAt = now;
        }
        var owner = await repository.OwnerIdAsync(depotId, ct);
        repository.AddNotification(Notification.ForDepot(owner, depotId, "STOCK",
            "Hàng thu gom về kho — chờ kiểm đếm nhập kho",
            $"Nhân viên {empName} đã {(availability == "FULL" ? "báo đầy xe" : "ngừng ca")} mang về {withItems.Count} đơn ({totalKg:0.##} kg). Vui lòng kiểm tra khối lượng thực tế và xác nhận nhập kho.",
            targetType: "RECEIPT", targetId: receiptId));
    }

    public async Task DispatchAsync(CancellationToken ct)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        // Ngày nghiệp vụ Việt Nam. Đơn hẹn ngày mai không bị giao từ hôm nay.
        var endDay = now.AddHours(7).Date.AddDays(1).AddHours(-7);
        var ids = await repository.DueAsync(endDay, ct);
        foreach (var id in ids)
        {
            await using var tx = await work.BeginAsync(ct);
            await LockAsync(ct);
            await AssignLockedAsync(id, now, "Phân công tự động theo khu vực và ca", ct);
            await work.SaveAsync(ct);
            await tx.CommitAsync(ct);
            work.ClearTracking();
        }
    }

    private async Task AssignLockedAsync(Guid id, DateTime now, string reason, CancellationToken ct)
    {
        var pickup = await repository.LockPickupAsync(id, ct);
        if (pickup == null) return;
        if (pickup.Status is not ("PENDING" or "SCHEDULED")
            || !string.IsNullOrEmpty(pickup.CheckinImageUrl)
            || await repository.HasCheckInAsync(id, ct)) return;
        if(pickup.RequiresOwnerReview) return;
        if(now>=PickupSchedule.End(pickup)) {
            var previous=pickup.AcceptedCollectorId;
            pickup.AcceptedCollectorId=null;pickup.Status="PENDING";pickup.RequiresOwnerReview=true;
            pickup.DispatchReviewReason=PickupSchedule.Day(pickup)<PickupSchedule.Today(now) ? "Đơn tồn từ ngày trước, cần liên hệ người bán và hẹn lại." : "Đã hết khung thu gom, cần chủ kho xác nhận lịch mới với người bán.";
            pickup.UpdatedAt=now;
            repository.AddEvent(new EmployeeDispatchEvent {PickupId=id,FromEmployeeId=previous,Reason=pickup.DispatchReviewReason,CreatedAt=now});
            if(previous.HasValue) Notify(previous.Value,id,"Đơn đã chuyển về chủ kho",pickup.DispatchReviewReason,pickup.TargetDepotId);
            if(pickup.TargetDepotId.HasValue) Notify(await repository.OwnerIdAsync(pickup.TargetDepotId,ct),id,"Đơn thu gom quá hẹn",pickup.DispatchReviewReason,pickup.TargetDepotId);
            await TouchQueue(id,pickup.DispatchReviewReason,now,ct);return;
        }
        // Owner xử lý ngoại lệ (ví dụ thiếu tọa độ). Giữ phân công tay khi ca/membership còn hợp lệ;
        // không giữ khi nhân viên báo đầy/ngừng ca hoặc hết giờ để TV3 tiếp tục điều phối lại.
        if (await repository.KeepManualAsync(pickup, now, ct)) return;
        var priorQueue = await repository.QueueAsync(id, ct);
        Guid? heldById = null;
        if (priorQueue?.Reason != null
            && priorQueue.Reason.StartsWith(HeldByFullPrefix, StringComparison.Ordinal)
            && Guid.TryParse(priorQueue.Reason[HeldByFullPrefix.Length..], out var parsedHolder))
        {
            heldById = parsedHolder;
            if (pickup.AcceptedCollectorId == null
                && pickup.Status == "PENDING"
                && pickup.TargetDepotId.HasValue
                && await repository.HasActiveFullShiftAsync(parsedHolder, pickup.TargetDepotId.Value, now, ct))
            {
                // Nhân viên chỉ tạm dừng chở hàng về kho (FULL) -> giữ đơn chờ họ mở lại ca, không đẩy sang nhân viên khác.
                return;
            }
        }
        var areas = await repository.AreasAsync(pickup.TargetDepotId, ct);
        if (pickup.TargetDepotId == null && pickup.Latitude.HasValue && pickup.Longitude.HasValue)
        {
            var depotIds = areas.Select(a => a.DepotId).Distinct().ToArray();
            var depots = await repository.DepotLocationsAsync(depotIds, ct);
            var withinRange = depots.Where(d => d.Latitude.HasValue && d.Longitude.HasValue
                && CollectionValidation.Distance((double)pickup.Latitude, (double)pickup.Longitude,
                    (double)d.Latitude, (double)d.Longitude) <= 20000).Select(d => d.Id).ToHashSet();
            areas = areas.Where(a => withinRange.Contains(a.DepotId)).ToList();
        }
        var home = pickup.Latitude.HasValue && pickup.Longitude.HasValue
            ? areas.Select(a => new { Area = a, Distance = CollectionValidation.Distance((double)pickup.Latitude,
                (double)pickup.Longitude, a.Latitude, a.Longitude) })
                // Kho được chọn vẫn tiếp nhận ngoài vùng; vùng là ưu tiên điều phối, không phải hàng rào nhận đơn.
                .Where(a => pickup.TargetDepotId.HasValue || a.Distance <= a.Area.RadiusMeters).OrderBy(a => a.Distance)
                .ThenBy(a => a.Area.Id).Select(a => a.Area).FirstOrDefault() : null;
        var old = pickup.AcceptedCollectorId;
        EmployeeDispatchShift? chosen = null;
        if (home != null)
        {
            var depotId = home.DepotId;
            // Đơn broadcast trong vùng phục vụ được đưa vào hàng điều phối của kho đó,
            // kể cả lúc chưa có người rảnh, để Owner nhìn thấy và xử lý.
            if (pickup.TargetDepotId == null) { pickup.TargetDepotId = depotId; pickup.UpdatedAt = now; }
            var areaIds = areas.Where(a => a.DepotId == depotId).Select(a => a.Id).ToArray();
            var shifts = await repository.AvailableShiftsAsync(areaIds, depotId, now, ct);
            double DistanceToShift(EmployeeDispatchShift shift)
            {
                var recipientArea = areas.Single(a => a.Id == shift.AreaId);
                return CollectionValidation.Distance((double)pickup.Latitude!.Value,
                    (double)pickup.Longitude!.Value, recipientArea.Latitude, recipientArea.Longitude);
            }
            bool CoversOrSupports(EmployeeDispatchShift shift) => shift.AreaId == home.Id
                || DistanceToShift(shift) <= MaxSupportDistanceMeters;
            var counts = await repository.WorkloadAsync(depotId, ct);
            if (old.HasValue && shifts.Any(s => s.EmployeeId == old && CoversOrSupports(s)
                && PickupSchedule.Start(pickup) < s.EndsAt))
            {
                await TouchQueue(id, "ASSIGNED", now, ct);
                return;
            }
            // Nếu đơn đang tạm giữ khi FULL và chính nhân viên đó đã mở lại AVAILABLE -> trả lại thẳng cho họ.
            chosen = heldById.HasValue
                ? shifts.FirstOrDefault(s => s.EmployeeId == heldById.Value
                    && (s.IsAutomatic || counts.GetValueOrDefault(s.EmployeeId) < s.MaxPendingOrders)
                    && PickupSchedule.Start(pickup) < s.EndsAt)
                : null;
            // Chỉ xét ca AVAILABLE; khi chuyển hỗ trợ vùng lân cận, kết hợp khoảng cách + tải hiện tại để san tải hợp lý giữa các vùng gần nhất.
            chosen ??= shifts.Where(s => s.EmployeeId != old
                && CoversOrSupports(s)
                && (s.IsAutomatic || counts.GetValueOrDefault(s.EmployeeId) < s.MaxPendingOrders)
                && PickupSchedule.Start(pickup) < s.EndsAt)
                .OrderBy(s => s.AreaId == home.Id ? 0 : 1)
                .ThenBy(s => s.AreaId == home.Id
                    ? DistanceToShift(s)
                    : DistanceToShift(s) + counts.GetValueOrDefault(s.EmployeeId) * SupportWorkloadPenaltyMeters)
                .ThenBy(s => DistanceToShift(s))
                .ThenBy(s => s.StartsAt)
                .ThenBy(s => s.Id).FirstOrDefault();
            if (chosen != null) pickup.TargetDepotId = depotId;
        }
        var next = chosen?.EmployeeId;
        var waitingReason = home == null ? "Đơn vẫn chờ kho tiếp nhận; cần Owner bố trí vùng/ca hoặc kiểm tra tọa độ."
            : "Chưa có nhân viên cùng kho còn ca và khả năng nhận đơn. Chờ nhân viên sẵn sàng hoặc Owner xử lý ngoại lệ.";
        if (next != old)
        {
            pickup.AcceptedCollectorId = next;
            pickup.Status = next == null ? "PENDING" : "SCHEDULED";
            pickup.UpdatedAt = now;
            repository.AddEvent(new EmployeeDispatchEvent { PickupId = id, FromEmployeeId = old,
                ToEmployeeId = next, ShiftId = chosen?.Id, Reason = reason, CreatedAt = now });
            if (old.HasValue) Notify(old.Value, id, "Đơn đã được điều phối lại", reason, pickup.TargetDepotId);
            if (next.HasValue)
            {
                Notify(next.Value, id, "Đơn thu gom được phân công", pickup.Address, pickup.TargetDepotId);
                Notify(pickup.SellerId, id, "Đã phân công nhân viên thu gom", "Nhân viên kho sẽ liên hệ để thu gom.", pickup.TargetDepotId);
            }
        }
        if (next == null && priorQueue?.Reason != waitingReason && pickup.TargetDepotId.HasValue)
        {
            var owner = await repository.OwnerIdAsync(pickup.TargetDepotId, ct);
            Notify(owner, id, "Đơn đang chờ điều phối", waitingReason, pickup.TargetDepotId);
        }
        await TouchQueue(id, next == null ? waitingReason : "ASSIGNED", now, ct);
    }

    private async Task TouchQueue(Guid id, string reason, DateTime now, CancellationToken ct)
    {
        var queue = await repository.QueueAsync(id, ct);
        if (queue == null) { queue = new EmployeeDispatchQueue { PickupId = id }; repository.AddQueue(queue); }
        queue.Reason = reason; queue.UpdatedAt = now;
    }
    private void Notify(Guid userId, Guid pickupId, string title, string message, Guid? depotId) =>
        repository.AddNotification(new Notification { UserId = userId, PickupRequestId = pickupId, DepotId = depotId,
            Category = "PICKUP", TargetType = "PICKUP_REQUEST", TargetId = pickupId, Title = title, Message = message });
}

// Polling bền vững từ DB: không phụ thuộc app đang mở, không sửa luồng tạo đơn của Seller.
public sealed class EmployeeDispatchWorker(IServiceScopeFactory scopes, ILogger<EmployeeDispatchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<EmployeeDailyPlanService>().PrepareAsync(DateTime.UtcNow, stoppingToken);
                await scope.ServiceProvider.GetRequiredService<EmployeeDispatchService>().DispatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Điều phối thu gom chưa thực hiện được; kiểm tra schema và kết nối DB."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
