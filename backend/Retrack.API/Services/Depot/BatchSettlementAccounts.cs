using Retrack.API.DTOs.Depot;

namespace Retrack.API.Services.Depot;

public sealed partial class BatchSettlementService
{
    public async Task<BatchPaymentAccountOptions> PaymentAccountAsync(Guid owner, Guid depot, Guid id)
    {
        await scope.RequireOwnerAsync(owner, depot);
        var batch = await repository.DetailAsync(depot, id) ?? throw new KeyNotFoundException("Không tìm thấy lô trong kho.");
        var current = await repository.PaymentAccountJsonAsync(depot, id);
        var profile = BatchPaymentAccounts.Verified(await repository.PaymentOwnerAsync(owner));
        return new(BatchPaymentAccounts.Read(current), profile,
            batch.Batch.Status == "SETTLEMENT_ACCEPTED" && string.IsNullOrWhiteSpace(batch.Settlement?.PaymentReference) &&
            string.IsNullOrWhiteSpace(batch.Settlement?.PaymentProofUrl));
    }

    public async Task UpdatePaymentAccountAsync(Guid owner, Guid depot, Guid id, UpdateBatchPaymentAccountRequest dto)
    {
        await scope.RequireOwnerAsync(owner, depot);
        await using var tx = await work.BeginAsync(); await repository.LockDepotAsync(depot);
        var batch = await repository.LockBatchAsync(id) ?? throw new KeyNotFoundException("Không tìm thấy lô.");
        if (batch.DepotId != depot) throw new DepotForbiddenException();
        if (!BatchPaymentAccounts.CanEdit(batch)) throw new DepotConflictException("Chỉ đổi tài khoản sau khi chốt giá và trước khi nhà máy báo đã thanh toán.");
        var current = BatchPaymentAccounts.Read(batch.PaymentAccountJson);
        var next = BatchPaymentAccounts.Create(dto.Account, await repository.PaymentOwnerAsync(owner, true), (current?.Revision ?? 0) + 1);
        if (current != null && BatchPaymentAccounts.Same(current, next)) return;
        if ((current?.Revision ?? 0) != dto.ExpectedRevision)
            throw new DepotConflictException("Thông tin nhận tiền đã thay đổi. Tải lại để kiểm tra trước khi lưu.");
        batch.PaymentAccountJson = BatchPaymentAccounts.Write(next); batch.UpdatedAt = DateTime.UtcNow;
        repository.AddWorkflowEvent(Event(batch, owner, "PAYMENT_ACCOUNT_CHANGED", batch.Status, "Kho cập nhật thông tin nhận tiền cho lô; nhà máy cần đối chiếu lại trước khi thanh toán."));
        await repository.QueueFactoryBatchNoticeAsync(batch.TargetFactoryId!.Value, batch, "Kho thay đổi thông tin nhận tiền", $"Lô {batch.Code}: mở lại thông tin thanh toán và kiểm tra người nhận trước khi trả tiền.");
        await work.SaveAsync(); await tx.CommitAsync();
    }
}
