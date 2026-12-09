using System.Text.Json;
using Retrack.API.DTOs.Employee;
using Retrack.API.Models;
using Retrack.API.Services.Depot;

namespace Retrack.API.Services.Employee;

public sealed partial class EmployeeCollectionService
{
    public async Task<EmployeeCollectionDto> TransitionAsync(Guid userId, Guid pickupId, string action, int revision, CancellationToken ct)
    {
        if (revision < 0 || action is not ("SUBMITTED" or "HANDED_OVER" or "REOPENED"))
            throw new ArgumentException("Thao tác hoặc phiên bản không hợp lệ.");
        await using var transaction = await work.BeginAsync(ct);
        var pickup = await OwnAsync(userId, pickupId, true, ct);
        var checkIn = await repository.FindCheckInAsync(pickupId, ct)
            ?? throw new DepotConflictException("Đơn chưa có bằng chứng check-in.");
        if (checkIn.EmployeeId != userId) throw new DepotConflictException("Bằng chứng check-in không thuộc nhân viên đang xử lý.");
        if (await repository.HasEventAsync(pickupId, action, revision, ct))
        {
            var existing = await Snapshot(pickup, ct);
            await transaction.CommitAsync(ct);
            return existing;
        }
        if (checkIn.Revision != revision) throw new DepotConflictException("Kết quả cân đã thay đổi. Hãy tải lại trước khi xác nhận.");
        if (action != "REOPENED" && !await repository.ActiveSellerAsync(pickup.SellerId, ct))
            throw new DepotConflictException("Tài khoản người bán không còn hoạt động. Liên hệ chủ kho để xử lý.");
        var from = pickup.Status;
        var snapshot = await Snapshot(pickup, ct);
        var submitted = await repository.SubmittedAsync(pickupId, revision, ct);
        var code = pickup.Id.ToString("N")[..8].ToUpperInvariant();
        if (action == "SUBMITTED")
        {
            if (from != "IN_PROGRESS" || snapshot.Items.Count == 0 || string.IsNullOrWhiteSpace(pickup.CheckinImageUrl))
                throw new DepotConflictException("Cần check-in và lưu ít nhất một dòng cân hợp lệ trước khi gửi.");
            var items = CollectionValidation.Items(snapshot.Items.Select(i => new ClassificationItemInput(i.MaterialType, i.WeightKg, i.PricePerKg)).ToList());
            pickup.GrossAmount = items.Sum(i => CollectionValidation.SubTotal(i.WeightKg, i.PricePerKg));
            pickup.NetAmount = pickup.GrossAmount;
            pickup.Status = "WEIGHED";
            Notify(pickup.SellerId, "Kết quả cân chờ xác nhận", $"Đơn #{code}: nhân viên đã gửi kết quả cân. Vui lòng xem và xác nhận giá.", pickup.Id);
        }
        else if (action == "REOPENED")
        {
            // Tương thích Seller hiện trả SCHEDULED khi từ chối. Không giả lập quyết định Seller.
            if (from != "SCHEDULED" || submitted == null)
                throw new DepotConflictException("Chỉ mở lại đơn đã gửi cân và được trả về trạng thái đã nhận.");
            pickup.Status = "IN_PROGRESS";
            checkIn.Revision++;
        }
        else
        {
            if (from != "SELLER_CONFIRMED" || submitted == null)
                throw new DepotConflictException("Chỉ bàn giao khi người bán đã xác nhận kết quả cân được gửi từ ứng dụng.");
            var sent = JsonSerializer.Deserialize<CollectionSubmissionSnapshot>(submitted.SnapshotJson)
                ?? throw new DepotConflictException("Thiếu dữ liệu đối soát kết quả cân.");
            if (sent.GrossAmount != pickup.GrossAmount || sent.NetAmount != pickup.NetAmount || !sent.Items.SequenceEqual(snapshot.Items))
                throw new DepotConflictException("Kết quả cân không còn khớp bản đã gửi. Liên hệ chủ kho để kiểm tra.");
            pickup.Status = "AWAITING_PAYMENT";
            pickup.StockReceivedAt ??= DateTime.UtcNow;
            var isShiftIntake = pickup.TargetDepotId.HasValue
                && await repository.HasShiftTodayAsync(userId, pickup.TargetDepotId.Value, DateTime.UtcNow, ct);
            if (isShiftIntake)
            {
                pickup.DispatchReviewReason = "SHIFT_INTAKE_PENDING";
            }
            var ownerId = await repository.OwnerIdAsync(pickup.TargetDepotId, ct);
            Notify(ownerId,
                isShiftIntake ? "Đơn thu gom chờ hàng về kho kiểm đếm" : "Đơn thu gom chờ thanh toán",
                isShiftIntake
                    ? $"Đơn #{code}: người bán đã đồng ý kết quả cân. Hàng đang trên xe nhân viên, vui lòng kiểm đếm nhập kho khi nhân viên chở hàng về rồi mới thanh toán."
                    : $"Đơn #{code}: người bán đã đồng ý kết quả cân. Nhân viên đã bàn giao, vui lòng kiểm tra và thanh toán.",
                pickup.Id);
            Notify(pickup.SellerId, "Đang chờ chủ kho thanh toán",
                isShiftIntake
                    ? $"Đơn #{code} đã hoàn tất thu gom. Chủ kho sẽ thanh toán cho bạn ngay sau khi nhận hàng về kho kiểm đếm."
                    : $"Đơn #{code} đã được bàn giao cho chủ kho để thực hiện thanh toán.",
                pickup.Id);
        }
        pickup.UpdatedAt = DateTime.UtcNow;
        repository.AddEvent(new EmployeeCollectionEvent
        {
            PickupRequestId = pickupId, EmployeeId = userId, Kind = action, Revision = revision,
            FromStatus = from, ToStatus = pickup.Status,
            SnapshotJson = JsonSerializer.Serialize(new CollectionSubmissionSnapshot(snapshot.Items,
                pickup.GrossAmount, pickup.NetAmount))
        });
        var employeeTitle = action == "SUBMITTED"
            ? "Đã gửi kết quả cân"
            : action == "REOPENED"
                ? "Đã mở lại kết quả cân"
                : "Đã bàn giao cho chủ kho";
        var employeeMessage = action == "SUBMITTED"
            ? $"Đơn #{code} đã được gửi cho người bán xác nhận."
            : action == "REOPENED"
                ? $"Đơn #{code} đã được mở lại để cân và định giá lại."
                : $"Đơn #{code} đã bàn giao thành công. Chủ kho sẽ thanh toán cho người bán.";
        Notify(userId, employeeTitle, employeeMessage, pickup.Id);
        await work.SaveAsync(ct);
        var result = await Snapshot(pickup, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private void Notify(Guid userId, string title, string message, Guid pickupId) =>
        repository.AddNotification(Notification.ForPickup(userId, pickupId, title, message));

    private static readonly string[] SupportedQuickMaterials =
        ["PET", "HDPE", "PVC", "PAPER", "CARDBOARD", "ALUMINUM", "IRON", "STEEL", "COPPER", "ELECTRONIC_WASTE"];

    private static readonly decimal[] QuickSampleWeights = [5m, 6m, 8m, 9m, 10m, 12m, 14m, 15m, 16m, 18m, 20m, 22m, 25m];

    // Hoàn tất nhanh bước hiện trường (Demo): chọn ngẫu nhiên 2–3 phế liệu theo giá kho, chuyển AWAITING_PAYMENT
    // và gắn SHIFT_INTAKE_PENDING để vẫn đi qua đúng quy trình: báo đầy xe/ngừng ca -> Chủ kho kiểm đếm nhập kho -> mở khóa thanh toán.
    public async Task<EmployeeCollectionDto> QuickCompleteAsync(Guid userId, Guid pickupId, CancellationToken ct)
    {
        await using var transaction = await work.BeginAsync(ct);
        var pickup = await OwnAsync(userId, pickupId, true, ct);
        if (pickup.Status is "AWAITING_PAYMENT" or "PAYMENT_SENT" or "DONE")
        {
            var alreadyDone = await Snapshot(pickup, ct);
            await transaction.CommitAsync(ct);
            return alreadyDone;
        }
        if (pickup.Status is not ("SCHEDULED" or "IN_PROGRESS" or "WEIGHED" or "SELLER_CONFIRMED"))
            throw new DepotConflictException("Đơn không ở trạng thái cho phép hoàn tất nhanh.");

        var now = DateTime.UtcNow;
        if (pickup.Status == "SCHEDULED")
        {
            PickupSchedule.RequireCheckIn(pickup, now);
            if (pickup.CollectionDate.HasValue
                && !await repository.CanStartShiftAsync(userId, pickup.TargetDepotId!.Value, now, ct))
                throw new DepotConflictException("Ca chưa sẵn sàng hoặc đã đầy/ngừng. Hãy cập nhật ca trước khi hoàn tất đơn.");
        }
        if (!await repository.ActiveSellerAsync(pickup.SellerId, ct))
            throw new DepotConflictException("Tài khoản người bán không còn hoạt động. Liên hệ chủ kho để xử lý.");

        var from = pickup.Status;
        var checkIn = await repository.FindCheckInAsync(pickupId, ct);
        if (checkIn == null)
        {
            var img = !string.IsNullOrWhiteSpace(pickup.RequestImageUrl) ? pickup.RequestImageUrl : "/demo/collection-checkin.svg";
            checkIn = new PickupCheckIn
            {
                PickupRequestId = pickupId,
                EmployeeId = userId,
                ImageUrl = img,
                PhotoTakenAt = now,
                CheckedInAt = now,
                Revision = 1,
            };
            repository.AddCheckIn(checkIn);
            pickup.CheckinImageUrl = img;
        }
        else if (checkIn.EmployeeId != userId)
        {
            throw new DepotConflictException("Bằng chứng check-in không thuộc nhân viên đang xử lý.");
        }

        var existingItems = await repository.ItemsAsync(pickupId, ct);
        List<PickupRequestItem> finalItems;
        if (existingItems.Count > 0)
        {
            finalItems = existingItems;
        }
        else
        {
            var depotPrices = await repository.DepotBuyingPricesAsync(pickup.TargetDepotId!.Value, ct);
            var available = SupportedQuickMaterials
                .Where(code => depotPrices.TryGetValue(code, out var bp) && bp.PricePerKg > 0)
                .Select(code => (Code: code, Price: decimal.Truncate(depotPrices[code].PricePerKg)))
                .ToList();
            if (available.Count == 0)
            {
                available = [("PET", 10000m), ("IRON", 7500m), ("CARDBOARD", 4000m)];
            }

            var pickCount = Math.Min(available.Count, Random.Shared.Next(2, 4)); // Ngẫu nhiên 2 hoặc 3 loại phế liệu
            var shuffled = available.OrderBy(_ => Random.Shared.Next()).Take(pickCount).ToList();
            var generated = new List<PickupRequestItem>(shuffled.Count);
            foreach (var chosen in shuffled)
            {
                var weightKg = QuickSampleWeights[Random.Shared.Next(QuickSampleWeights.Length)];
                generated.Add(new PickupRequestItem
                {
                    PickupRequestId = pickupId,
                    MaterialType = chosen.Code,
                    WeightKg = weightKg,
                    PricePerKg = chosen.Price,
                    SubTotal = CollectionValidation.SubTotal(weightKg, chosen.Price),
                });
            }
            repository.ReplaceItems(existingItems, generated);
            finalItems = generated;
        }

        var gross = finalItems.Sum(i => i.SubTotal);
        var code = pickup.Id.ToString("N")[..8].ToUpperInvariant();
        pickup.CheckinImageUrl ??= checkIn.ImageUrl;
        pickup.GrossAmount = gross;
        pickup.NetAmount = gross;
        pickup.Status = "AWAITING_PAYMENT";
        pickup.StockReceivedAt ??= now;
        pickup.UpdatedAt = now;
        var isShiftIntake = pickup.TargetDepotId.HasValue
            && await repository.HasShiftTodayAsync(userId, pickup.TargetDepotId.Value, now, ct);
        if (isShiftIntake)
        {
            pickup.DispatchReviewReason = "SHIFT_INTAKE_PENDING";
        }

        var snapshotItems = finalItems
            .OrderBy(i => i.MaterialType, StringComparer.Ordinal)
            .Select(i => new ClassificationItemDto(i.Id, i.MaterialType, i.WeightKg, i.PricePerKg, i.SubTotal))
            .ToList();
        var snapshotJson = JsonSerializer.Serialize(new CollectionSubmissionSnapshot(snapshotItems, gross, gross));
        var revision = Math.Max(1, checkIn.Revision);
        checkIn.Revision = revision;

        if (!await repository.HasEventAsync(pickupId, "SUBMITTED", revision, ct))
        {
            repository.AddEvent(new EmployeeCollectionEvent
            {
                PickupRequestId = pickupId,
                EmployeeId = userId,
                Kind = "SUBMITTED",
                Revision = revision,
                FromStatus = from,
                ToStatus = "WEIGHED",
                SnapshotJson = snapshotJson,
                CreatedAt = now,
            });
        }
        if (!await repository.HasEventAsync(pickupId, "HANDED_OVER", revision, ct))
        {
            repository.AddEvent(new EmployeeCollectionEvent
            {
                PickupRequestId = pickupId,
                EmployeeId = userId,
                Kind = "HANDED_OVER",
                Revision = revision,
                FromStatus = "SELLER_CONFIRMED",
                ToStatus = "AWAITING_PAYMENT",
                SnapshotJson = snapshotJson,
                CreatedAt = now,
            });
        }

        var ownerId = await repository.OwnerIdAsync(pickup.TargetDepotId, ct);
        Notify(ownerId,
            isShiftIntake ? "Đơn thu gom chờ hàng về kho kiểm đếm" : "Đơn thu gom chờ thanh toán",
            isShiftIntake
                ? $"Đơn #{code} đã hoàn tất thu gom ({finalItems.Sum(i => i.WeightKg):0.##} kg · {gross:N0} đ). Chờ nhân viên chở hàng về kho kiểm đếm nhập kho trước khi thanh toán."
                : $"Đơn #{code} đã hoàn tất thu gom ({finalItems.Sum(i => i.WeightKg):0.##} kg · {gross:N0} đ), chờ thanh toán.",
            pickup.Id);
        Notify(pickup.SellerId, "Đang chờ chủ kho thanh toán",
            $"Đơn #{code} đã hoàn tất thu gom ({finalItems.Sum(i => i.WeightKg):0.##} kg · {gross:N0} đ). Chủ kho sẽ thanh toán sau khi hàng về kho kiểm đếm.",
            pickup.Id);
        Notify(userId, "Đã hoàn tất thu gom tại điểm bán",
            $"Đơn #{code} ({finalItems.Sum(i => i.WeightKg):0.##} kg) đang chờ báo đầy xe / ngừng ca để mang về kho kiểm đếm và mở thanh toán.",
            pickup.Id);

        await work.SaveAsync(ct);
        var result = await Snapshot(pickup, ct);
        await transaction.CommitAsync(ct);
        return result;
    }
}

public sealed record CollectionSubmissionSnapshot(IReadOnlyList<ClassificationItemDto> Items,
    decimal GrossAmount, decimal NetAmount);
