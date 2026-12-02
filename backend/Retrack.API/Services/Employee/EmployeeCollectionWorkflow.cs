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
            var ownerId = await repository.OwnerIdAsync(pickup.TargetDepotId, ct);
            Notify(ownerId, "Đơn thu gom chờ thanh toán", $"Đơn #{code}: người bán đã đồng ý kết quả cân. Nhân viên đã bàn giao, vui lòng kiểm tra và thanh toán.", pickup.Id);
            Notify(pickup.SellerId, "Đang chờ chủ kho thanh toán", $"Đơn #{code} đã được bàn giao cho chủ kho để thực hiện thanh toán.", pickup.Id);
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
}

public sealed record CollectionSubmissionSnapshot(IReadOnlyList<ClassificationItemDto> Items,
    decimal GrossAmount, decimal NetAmount);
