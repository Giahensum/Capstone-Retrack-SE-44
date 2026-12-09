using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Shared;

namespace Retrack.API.Services.Depot;

public sealed partial class DepotStockService(IDepotStockRepository repository, IDepotBatchRepository batches,
    IDepotUnitOfWork work, IDepotService scope,
    IDepotSubscriptionService? subscriptions = null) : IDepotStockService
{
    private static void ValidatePage(DepotQuery query)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100 || query.Search?.Length > 255)
            throw new ArgumentException("Phân trang hoặc từ khóa không hợp lệ.");
    }
    private async Task<bool> RequireAccessAsync(Guid userId, Guid depotId)
    {
        try { await scope.RequireOwnerAsync(userId, depotId); return true; }
        catch (DepotForbiddenException) { if (await repository.IsActiveStaffAsync(userId, depotId)) return false; throw; }
    }
    public async Task<PagedResult<StockReceiptDto>> ListAsync(Guid userId, Guid depotId, DepotQuery query)
    {
        var isOwner = await RequireAccessAsync(userId, depotId);
        ValidatePage(query);
        if (query.Status is not (null or "" or "DRAFT" or "SUBMITTED" or "POSTED" or "REJECTED" or "VOIDED")) throw new ArgumentException("Trạng thái phiếu không hợp lệ.");
        var page = await repository.ListAsync(depotId, query);
        return new() { Page = page.Page, PageSize = page.PageSize, TotalCount = page.TotalCount,
            Items = page.Items.Select(x => Map(x, isOwner)).ToList() };
    }
    public async Task<StockReceiptDto> GetAsync(Guid userId, Guid depotId, Guid receiptId)
    {
        var isOwner = await RequireAccessAsync(userId, depotId);
        var receipt = await repository.FindReceiptAsync(receiptId);
        if (receipt == null || receipt.DepotId != depotId) throw new KeyNotFoundException("Không tìm thấy phiếu nhập trong kho.");
        return Map(receipt, isOwner);
    }
    public async Task<StockReceiptDto> CreateAsync(Guid userId, Guid depotId, CreateStockReceiptDto dto)
    {
        var isOwner = await RequireAccessAsync(userId, depotId);
        ValidateReceipt(dto, isOwner);
        if (dto.ConfirmBulkReceived && (!isOwner || !dto.PostImmediately || !dto.BulkAgreementId.HasValue))
            throw new ArgumentException("Nhận lô và nhập kho một bước chỉ dành cho chủ kho, có thỏa thuận liên kết và ghi kho ngay.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(dto))));
        await using var tx = await work.BeginAsync();
        await batches.LockDepotAsync(depotId);
        var old = await repository.FindReceiptAsync(dto.OperationId);
        if (old != null)
        {
            if (old.DepotId != depotId || old.CreatedBy != userId || old.RequestHash != hash)
                throw new DepotConflictException("Mã thao tác đã dùng cho phiếu khác. Hãy tải lại dữ liệu.");
            return Map(old, isOwner);
        }
        var purchaseCost = dto.PurchaseCost;
        // Nhận lô đã mua vẫn được hoàn tất khi gói hết hạn; nguồn nhập mới cần gói đang dùng.
        if (!dto.BulkAgreementId.HasValue && subscriptions != null) await subscriptions.RequireAccessAsync(depotId);
        LiquidationAgreement? receivedAgreement = null;
        if (dto.BulkAgreementId.HasValue)
        {
            var source = await repository.LockBulkSourceAsync(dto.BulkAgreementId.Value);
            if (source == null || source.DepotId != depotId || source.BuyerId != userId && isOwner) throw new DepotForbiddenException();
            if (source.Resolution == "CANCELLED" || source.AbandonReportedAt != null && source.Resolution == null)
                throw new DepotConflictException("Thỏa thuận đã hủy hoặc đang chờ xử lý tranh chấp, không được nhập kho.");
            if (source.PaymentConfirmedAt == null || source.SellerHandedOverAt == null ||
                source.OwnerCollectedAt == null && !dto.ConfirmBulkReceived || dto.SourceType != "BULK_PURCHASE")
                throw new DepotConflictException("Lô trúng cần xác nhận đủ tiền và Seller bàn giao đủ; chủ kho xác nhận thực nhận khi ghi kho.");
            if (await repository.HasBulkReceiptAsync(dto.BulkAgreementId.Value)) throw new DepotConflictException("Thỏa thuận đã có phiếu nhập đang hoạt động; không được nhập cả lô lần hai.");
            if (dto.PurchaseCost != 0 && dto.PurchaseCost != source.Amount) throw new ArgumentException("Giá mua phải bằng giá trúng trọn lô, không tính lại theo kg.");
            purchaseCost = source.Amount;
            if (dto.ConfirmBulkReceived && source.OwnerCollectedAt == null) receivedAgreement = source;
        }
        var costs = await AllocateReceiptCostsAsync(depotId,dto.BulkAgreementId,purchaseCost,dto.SourceRevision,dto.Lines,dto.Expenses.Sum(x=>x.Amount),dto.CostsConfirmed);
        var receipt = new DepotStockReceipt { Id = dto.OperationId, DepotId = depotId, CreatedBy = userId,
            SourceType = dto.SourceType, Reference = dto.Reference.Trim(), ReceivedAt = dto.ReceivedAt,
            PurchaseCost = purchaseCost, CostsConfirmed = dto.CostsConfirmed, RequestHash = hash, BulkAgreementId = dto.BulkAgreementId, SourceRevision = dto.SourceRevision,
            Lines = dto.Lines.Select((x, i) => new DepotStockLine { Kind = x.Kind, MaterialType = x.MaterialType,
                Name = x.Name.Trim(), Unit = x.Unit, Quantity = x.Quantity, ReferencePrice = x.ReferencePrice, AgreementItemId = x.AgreementItemId,
                DirectCost = x.DirectCost, ConditionNote = x.ConditionNote, AllocatedCost = costs?[i], Position = i }).ToList(),
            Expenses = dto.Expenses.Select(x => new DepotStockExpense { Category = x.Category, Description = x.Description.Trim(), Amount = x.Amount }).ToList() };
        if (dto.PostImmediately)
        {
            receipt.Status = "POSTED"; receipt.PostedAt = DateTime.UtcNow; receipt.PostedBy = userId;
            receipt.ReviewedAt = receipt.PostedAt; receipt.ReviewedBy = userId;
        }
        repository.AddReceipt(receipt);
        if (receivedAgreement != null)
        {
            receivedAgreement.OwnerCollectedAt = receipt.PostedAt;
            if(receipt.SourceRevision!=null)receipt.SourceRevision=Retrack.API.Helpers.LiquidationSourceRevision.For(receivedAgreement);
            var notice = Notification.ForLiquidation(receivedAgreement.Lot.SellerId, receivedAgreement.LotId,
                "Chủ kho đã nhận đủ lô và nhập kho", $"Kho xác nhận nhận đủ lô {receivedAgreement.Lot.Title} và đã ghi nhận hàng vào kho.");
            if (receivedAgreement.FormatVersion == 2) notice.TargetType = "LIQUIDATION_V2";
            repository.AddNotice(notice);
        }
        await work.SaveAsync(); await tx.CommitAsync();
        return Map(receipt, isOwner);
    }
    public async Task<StockReceiptDto> UpdateCostsAsync(Guid ownerId, Guid depotId, Guid id, UpdateStockCostsDto dto)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        Money(dto.PurchaseCost);
        if (dto.Lines == null || dto.Expenses == null || dto.Expenses.Count > 30 || dto.Lines.Count is < 1 or > 50 ||
            dto.Lines.Any(x => x == null) || dto.Expenses.Any(x => x == null) || dto.Lines.Select(x => x.Id).Distinct().Count() != dto.Lines.Count)
            throw new ArgumentException("Dữ liệu chi phí không hợp lệ.");
        foreach (var x in dto.Lines) { Money(x.ReferencePrice); Money(x.DirectCost); }
        foreach (var x in dto.Expenses)
        {
            Money(x.Amount);
            if (x.Category is not ("LABOR" or "FUEL" or "TRANSPORT" or "HANDLING" or "NON_RECOVERABLE_TAX" or "OTHER") ||
                string.IsNullOrWhiteSpace(x.Description) || x.Description.Length > 255)
                throw new ArgumentException("Chi phí cần nhóm và mô tả rõ.");
        }
        await using var tx = await work.BeginAsync(); await batches.LockDepotAsync(depotId);
        var receipt = await repository.ReloadReceiptAsync(id);
        if (receipt == null || receipt.DepotId != depotId) throw new KeyNotFoundException("Không tìm thấy phiếu trong kho.");
        if (receipt.Status is not ("DRAFT" or "SUBMITTED")) throw new DepotConflictException("Chỉ cập nhật chi phí trước khi ghi sổ; không sửa ngầm giá vốn đã xuất.");
        if (receipt.BulkAgreementId.HasValue && dto.PurchaseCost != (await repository.BulkSourceAsync(receipt.BulkAgreementId.Value))?.Amount)
            throw new ArgumentException("Giá mua lô trúng phải giữ nguyên tổng tiền trong thỏa thuận.");
        if (dto.Lines.Count != receipt.Lines.Count || receipt.Lines.Any(x => !dto.Lines.Any(l => l.Id == x.Id)))
            throw new ArgumentException("Các dòng chi phí phải khớp đủ dòng hàng của phiếu.");
        var ordered = receipt.Lines.OrderBy(x => x.Position).ToList();
        var inputs = ordered.Select(x => dto.Lines.Single(l => l.Id == x.Id)).ToList();
        var costLines=ordered.Select((x,i)=>new StockLineInput {AgreementItemId=x.AgreementItemId,Quantity=x.Quantity,
            ReferencePrice=inputs[i].ReferencePrice,DirectCost=inputs[i].DirectCost}).ToList();
        var costs=await AllocateReceiptCostsAsync(depotId,receipt.BulkAgreementId,dto.PurchaseCost,receipt.SourceRevision,costLines,dto.Expenses.Sum(x=>x.Amount),dto.CostsConfirmed);
        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].ReferencePrice = inputs[i].ReferencePrice; ordered[i].DirectCost = inputs[i].DirectCost;
            ordered[i].AllocatedCost = costs?[i];
        }
        receipt.PurchaseCost = dto.PurchaseCost; receipt.CostsConfirmed = dto.CostsConfirmed;
        repository.ReplaceExpenses(receipt, dto.Expenses);
        await work.SaveAsync(); await tx.CommitAsync(); return Map(receipt, true);
    }
    public async Task<StockReceiptDto> ReviewAsync(Guid userId, Guid depotId, Guid id, string action, string? reason = null)
    {
        var isOwner = await RequireAccessAsync(userId, depotId);
        if (action != "SUBMITTED" && !isOwner) throw new DepotForbiddenException();
        if (action is not ("SUBMITTED" or "POSTED" or "REJECTED" or "VOIDED")) throw new ArgumentException("Thao tác không hợp lệ.");
        if (action is "REJECTED" or "VOIDED" && (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000)) throw new ArgumentException("Cần lý do tối đa 1.000 ký tự.");
        await using var tx = await work.BeginAsync(); await batches.LockDepotAsync(depotId);
        var receipt = await repository.ReloadReceiptAsync(id);
        if (receipt == null || receipt.DepotId != depotId) throw new KeyNotFoundException("Không tìm thấy phiếu trong kho.");
        if (receipt.Status == action) return Map(receipt, isOwner);
        if (action == "VOIDED")
        {
            if (receipt.Status != "POSTED") throw new DepotConflictException("Chỉ đảo phiếu đã ghi sổ còn nguyên hàng chưa sử dụng.");
            foreach (var material in receipt.Lines.Where(x => x.Kind == "MATERIAL").Select(x => x.MaterialType!).Distinct())
            {
                var available = await repository.AvailableLayersAsync(depotId, material);
                if (receipt.Lines.Where(x => x.MaterialType == material).Any(x => available.SingleOrDefault(s => s.Id == x.Id)?.Quantity != x.Quantity))
                    throw new DepotConflictException("Hàng trong phiếu đã giữ/xuất, không được đảo phiếu nhập.");
            }
            foreach (var line in receipt.Lines.Where(x => x.Kind == "REUSABLE"))
                if (await repository.SoldAsync(line.Id) > 0) throw new DepotConflictException("Đồ trong phiếu đã bán một phần, không được đảo phiếu nhập.");
        }
        else if (receipt.Status is not ("DRAFT" or "SUBMITTED") || (action == "SUBMITTED" && receipt.Status != "DRAFT"))
            throw new DepotConflictException("Phiếu đã chốt, không được ghi sổ lại hoặc sửa lịch sử.");
        if (action == "POSTED" && receipt.Lines.Any(x => x.AgreementItemId.HasValue))
        {
            // Phiếu nháp có thể nằm chờ trong lúc nguồn bị tranh chấp/hủy; kiểm lại ngay trong khóa kho trước khi tăng tồn.
            await AllocateReceiptCostsAsync(depotId, receipt.BulkAgreementId, receipt.PurchaseCost, receipt.SourceRevision,
                receipt.Lines.Select(x => new StockLineInput { AgreementItemId = x.AgreementItemId, Quantity = x.Quantity,
                    ReferencePrice = x.ReferencePrice, DirectCost = x.DirectCost }).ToList(),
                receipt.Expenses.Sum(x => x.Amount), receipt.CostsConfirmed);
        }
        if (action == "POSTED") { receipt.PostedAt = DateTime.UtcNow; receipt.PostedBy = userId; }
        receipt.Status = action; receipt.ReviewedBy = userId; receipt.ReviewedAt = DateTime.UtcNow; receipt.ReviewNote = reason?.Trim();
        // Nếu là phiếu bàn giao ca thu gom của nhân viên: ghi sổ (POSTED) sẽ mở khóa thanh toán cho các đơn liên kết; từ chối (REJECTED) giữ khóa thanh toán.
        if (receipt.SourceRevision != null && receipt.SourceRevision.StartsWith("EMPLOYEE_SHIFT_HANDOVER:", StringComparison.Ordinal))
        {
            if (action == "POSTED")
            {
                var unlocked = await repository.MarkShiftHandoverPickupsAsync(depotId, receipt.Id, "SHIFT_INTAKE_VERIFIED");
                if (unlocked > 0)
                {
                    repository.AddNotice(Notification.ForDepot(await repository.OwnerIdAsync(depotId), depotId, "PAYMENT",
                        "Đã kiểm đếm nhập kho — sẵn sàng thanh toán",
                        $"Đã ghi sổ phiếu {receipt.Reference}. {unlocked} đơn thu gom đã được mở khóa để thanh toán cho người bán.",
                        targetType: "RECEIPT", targetId: receipt.Id));
                }
            }
            else if (action == "REJECTED")
            {
                await repository.MarkShiftHandoverPickupsAsync(depotId, receipt.Id, "SHIFT_INTAKE_REJECTED");
            }
        }
        if (action == "SUBMITTED" && !isOwner)
            repository.AddNotice(Notification.ForDepot(await repository.OwnerIdAsync(depotId), depotId, "STOCK",
                "Phiếu nhập kho đang chờ duyệt", $"Nhân viên đã gửi phiếu {receipt.Reference}. Vui lòng kiểm tra hàng thực nhận và chi phí trước khi ghi sổ.", targetType: "RECEIPT", targetId: receipt.Id));
        await work.SaveAsync(); await tx.CommitAsync();
        return Map(receipt, isOwner);
    }
    public async Task<PagedResult<ReusableStockDto>> ReusableAsync(Guid userId, Guid depotId, DepotQuery query)
    {
        if (query.Status is not (null or "" or "AVAILABLE" or "SOLD_OUT")) throw new ArgumentException("Trạng thái tồn đồ cũ không hợp lệ.");
        await scope.RequireOwnerAsync(userId, depotId); ValidatePage(query);
        return await repository.ReusableAsync(depotId, query);
    }
    public async Task<ReuseSaleDto> SellAsync(Guid userId, Guid depotId, Guid lineId, CreateReuseSaleDto dto)
    {
        await scope.RequireOwnerAsync(userId, depotId);
        if (dto.OperationId == Guid.Empty || dto.Quantity <= 0 || dto.Quantity > 1_000_000_000 || decimal.Truncate(dto.Quantity) != dto.Quantity ||
            string.IsNullOrWhiteSpace(dto.Note) || dto.Note.Length > 1000) throw new ArgumentException("Cần lượng bán nguyên dương và ghi chú giao hàng thực tế.");
        Money(dto.UnitPrice); Money(dto.SellingCost); Money(dto.UnitPrice*dto.Quantity);
        await using var tx = await work.BeginAsync(); await batches.LockDepotAsync(depotId);
        var old = await repository.FindSaleAsync(dto.OperationId);
        if (old != null)
        {
            if (old.Line.Receipt.DepotId != depotId || old.LineId != lineId || old.Quantity != dto.Quantity ||
                old.UnitPrice != dto.UnitPrice || old.SellingCost != dto.SellingCost || old.Note != dto.Note.Trim())
                throw new DepotConflictException("Mã thao tác đã dùng cho lần bán khác.");
            return Sale(old);
        }
        await scope.RequireTradingAsync(userId, depotId);
        var line = await repository.FindLineAsync(depotId, lineId) ?? throw new KeyNotFoundException("Không tìm thấy món đồ trong kho.");
        if (line.Kind != "REUSABLE" || line.Receipt.Status != "POSTED" || dto.Quantity > line.Quantity - await repository.SoldAsync(lineId))
            throw new DepotConflictException("Đồ chưa nhập hoặc số lượng bán vượt lượng còn lại.");
        var sale = new DepotReuseSale { Id = dto.OperationId, Line = line, LineId = line.Id, Quantity = dto.Quantity,
            UnitPrice = dto.UnitPrice, SellingCost = dto.SellingCost, Note = dto.Note.Trim(), CreatedBy = userId };
        var totalCost = await repository.CurrentLineCostAsync(lineId);
        var usage = await repository.ReuseCostUsageAsync(lineId);
        sale.UnitCost = DepotMoney.UnitCost(totalCost, line.Quantity);
        sale.CostAmount = DepotMoney.TakeCost(totalCost, line.Quantity, usage.Quantity, usage.Cost, dto.Quantity);
        repository.AddSale(sale); await work.SaveAsync(); await tx.CommitAsync(); return Sale(sale);
    }
    public async Task<PagedResult<ReuseSaleDto>> SalesAsync(Guid userId, Guid depotId, DepotQuery query)
    {
        await scope.RequireOwnerAsync(userId, depotId); ValidatePage(query); return await repository.SalesAsync(depotId, query);
    }
    // Chỉ gọi bên trong transaction và khóa depot của BatchService.
    public async Task ReserveCostsAsync(Guid depotId, Guid batchId, string material, decimal quantity)
    {
        var layers = await repository.AvailableLayersAsync(depotId, material);
        var take = DepotCosting.Take(quantity, layers.Select(x => new CostingSource(x.Id, x.Quantity, x.UnitCost)).ToArray());
        var layersById = layers.ToDictionary(x => x.Id);
        repository.AddAllocations(take.Select(x => { var source = layersById[x.Id]; return new DepotBatchCostSource {
            BatchId = batchId, SourceId = x.Id, SourceType = source.SourceType, SourceLabel = source.Label,
            Quantity = x.Quantity, UnitCost = DepotMoney.UnitCost(source.TotalCost, source.TotalQuantity),
            CostAmount = DepotMoney.TakeCost(source.TotalCost, source.TotalQuantity, source.UsedQuantity, source.UsedCost, x.Quantity) }; }));
    }
    public async Task<BatchCostDto> BatchCostsAsync(Guid ownerId, Guid depotId, Guid batchId, int? sourcePage = null, int? expensePage = null)
    {
        await scope.RequireOwnerAsync(ownerId, depotId);
        var batch = await repository.FindBatchAsync(depotId, batchId) ?? throw new KeyNotFoundException("Không tìm thấy lô trong kho.");
        if (sourcePage is < 1 || expensePage is < 1) throw new ArgumentException("Trang phải từ 1 trở lên.");
        var paged = sourcePage.HasValue || expensePage.HasValue;
        var totals = await repository.BatchCostTotalsAsync(batchId);
        var sources = await repository.BatchSourcesAsync(batchId, paged ? new DepotQuery { Page = sourcePage ?? 1 } : null);
        var expenses = await repository.BatchExpensesAsync(batchId, paged ? new DepotQuery { Page = expensePage ?? 1 } : null);
        var quantityMatches = totals.SourceCount > 0 && totals.Quantity == batch.DeclaredWeightKg;
        var originalComplete = quantityMatches && totals.MissingOriginal == 0;
        var complete = quantityMatches && totals.MissingEffective == 0;
        decimal? cost = originalComplete ? DepotMoney.Round(totals.OriginalCost) : null;
        decimal? adjustedCost = complete ? DepotMoney.Round(totals.EffectiveCost) : null;
        var selling = totals.SellingCosts;
        var settled = batch.SettledAt != null;
        var outputVat = batch.VatAmount ?? 0;
        var freight = await repository.FreightAsync(batchId);
        var late = await repository.HasLateCostsAsync(batchId) || freight.IsPending;
        return new(sources, expenses, complete, cost, selling, settled ? batch.GrossAmount : null,
            settled && !late ? batch.NetAmount - outputVat - adjustedCost - selling : null, settled,
            "FIFO theo nguồn nhận; nguồn pickup cũ thiếu nhật ký dùng mốc ước tính. Snapshot ban đầu giữ nguyên. Vốn sau đối soát cộng các bút toán bổ sung theo tỷ lệ lượng hàng từ nguồn; không thay đổi tiền mua/bán đã thỏa thuận. Chưa gồm thuế thu nhập/hàng trả/chi phí chưa ghi.", late, adjustedCost,
            totals.SourceCount, totals.ExpenseCount, totals.HasReconciliation,
            settled ? batch.VatAmount : null, settled ? batch.NetAmount : null, freight,
            complete && !late ? DepotMoney.Round((adjustedCost!.Value + selling) / batch.DeclaredWeightKg, 2) : null);
    }
    public async Task AddBatchExpenseAsync(Guid ownerId, Guid depotId, Guid batchId, CreateBatchExpenseDto dto)
    {
        await scope.RequireOwnerAsync(ownerId, depotId); Money(dto.Amount);
        if (dto.OperationId == Guid.Empty || string.IsNullOrWhiteSpace(dto.Description) || dto.Description.Length > 255)
            throw new ArgumentException("Cần mã thao tác và mô tả chi phí.");
        await using var tx = await work.BeginAsync(); await batches.LockDepotAsync(depotId);
        var batch = await repository.FindBatchAsync(depotId, batchId) ?? throw new KeyNotFoundException("Không tìm thấy lô.");
        if (dto.Source is not ("OTHER" or "INTERNAL_SHIPPING")) throw new ArgumentException("Nguồn chi phí không hợp lệ.");
        var freightId = FreightIdentity.InternalExpense(batchId);
        if (dto.Source == "INTERNAL_SHIPPING")
        {
            if (batch.ShippingMethod != "INTERNAL") throw new DepotConflictException("Lô đang thuê ngoài; cước được lấy từ vận đơn đã giao. Không ghi lại cước ở đây.");
            if (batch.Status is "DRAFT" or "LISTED" or "MARKETPLACE" or "PENDING_APPROVAL" or "PENDING_FACTORY" or "TRANSPORT_READY" or "ACCEPTED" or "READY_FOR_PICKUP" or "CANCELLED")
                throw new DepotConflictException("Chỉ xác nhận chi phí thực tế xe kho khi lô đã bắt đầu vận chuyển. Trước đó dùng báo giá dự kiến.");
            dto = dto with { OperationId = freightId, Description = "Vận chuyển bằng xe kho — chi phí đã xác nhận" };
        }
        else if (dto.OperationId == freightId) throw new ArgumentException("Mã này dành riêng cho chi phí xe kho.");
        var old = await repository.FindExpenseAsync(dto.OperationId);
        if (old != null)
        {
            if (old.BatchId != batchId || old.Amount != dto.Amount || old.Description != dto.Description.Trim())
                throw new DepotConflictException("Mã thao tác đã dùng cho khoản chi khác.");
            return;
        }
        repository.AddExpense(new() { Id = dto.OperationId, BatchId = batchId, Description = dto.Description.Trim(), Amount = dto.Amount, CreatedBy = ownerId });
        await work.SaveAsync(); await tx.CommitAsync();
    }
    private static void ValidateReceipt(CreateStockReceiptDto dto, bool isOwner)
    {
        if (dto.OperationId == Guid.Empty || dto.SourceType is not ("EXTERNAL_PURCHASE" or "OPENING_BALANCE" or "BULK_PURCHASE") ||
            string.IsNullOrWhiteSpace(dto.Reference) || dto.Reference.Length > 255 || dto.Lines is null || dto.Expenses is null ||
            dto.Lines.Count is < 1 or > 50 || dto.Expenses.Count > 30 || dto.Lines.Any(x => x == null) || dto.Expenses.Any(x => x == null) || dto.ReceivedAt.Kind != DateTimeKind.Utc ||
            dto.ReceivedAt < new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc) || dto.ReceivedAt > DateTime.UtcNow.AddMinutes(5))
            throw new ArgumentException("Cần nguồn, ngày nhận thực tế, mã tham chiếu và từ 1 đến 50 dòng hàng.");
        // Nhân viên chỉ lập số nhận; chủ kho lập/chốt dữ liệu chi phí nội bộ.
        if (!isOwner && (dto.PostImmediately || dto.CostsConfirmed || dto.PurchaseCost != 0 || dto.Expenses.Count != 0 || dto.Lines.Any(x => x.DirectCost != 0 || x.ReferencePrice != 0)))
            throw new DepotForbiddenException();
        Money(dto.PurchaseCost);
        foreach (var x in dto.Lines)
        {
            if (x.Kind is not ("MATERIAL" or "REUSABLE") || string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 255 ||
                x.Quantity <= 0 || x.Quantity > 1_000_000_000 || decimal.Round(x.Quantity, 3) != x.Quantity || x.ConditionNote?.Length > 1000)
                throw new ArgumentException("Tên, số lượng hoặc tình trạng dòng hàng không hợp lệ.");
            if (x.Kind == "MATERIAL") { x.MaterialType = MaterialCatalog.RequireCode(x.MaterialType ?? ""); x.Unit = "kg"; }
            else if (x.Unit is not ("cái" or "bộ") || decimal.Truncate(x.Quantity) != x.Quantity || x.MaterialType != null)
                throw new ArgumentException("Đồ tái sử dụng đếm nguyên cái/bộ và không đồng thời là dòng vật liệu.");
            Money(x.ReferencePrice); Money(x.DirectCost);
        }
        foreach (var x in dto.Expenses)
        {
            if (x.Category is not ("LABOR" or "FUEL" or "TRANSPORT" or "HANDLING" or "NON_RECOVERABLE_TAX" or "OTHER") ||
                string.IsNullOrWhiteSpace(x.Description) || x.Description.Length > 255) throw new ArgumentException("Chi phí cần nhóm và mô tả rõ.");
            Money(x.Amount);
        }
    }
    private static void Money(decimal value)
    {
        if (value < 0 || value > 1_000_000_000_000 || decimal.Truncate(value) != value)
            throw new ArgumentException("Số tiền phải là số nguyên VND từ 0 đến 1.000 tỷ.");
    }
    private static StockReceiptDto Map(DepotStockReceipt x, bool includeCost) => new(x.Id, x.SourceType, x.Reference,
        x.Status, x.ReceivedAt, includeCost ? x.PurchaseCost : 0, includeCost && x.CostsConfirmed,
        includeCost ? x.PurchaseCost + x.Expenses.Sum(e => e.Amount) + x.Lines.Sum(l => l.DirectCost) : 0, x.ReviewNote,
        x.Lines.OrderBy(l => l.Position).Select(l => new StockLineDto(l.Id, l.Kind, l.MaterialType, l.Name, l.Unit,
            l.Quantity, includeCost ? l.ReferencePrice : 0, includeCost ? l.DirectCost : 0, includeCost ? l.AllocatedCost : null, l.ConditionNote, l.AgreementItemId)).ToList(),
        includeCost ? x.Expenses.Select(e => new StockExpenseInput(e.Category, e.Description, e.Amount)).ToList() : [], x.BulkAgreementId, Revision(x), x.SourceRevision);
    private static ReuseSaleDto Sale(DepotReuseSale x)
    {
        var cost = x.CostAmount ?? x.UnitCost * x.Quantity;
        return new(x.Id, x.LineId, x.Line.Name, x.Quantity, x.Quantity * x.UnitPrice, x.SellingCost, cost,
            x.Quantity * x.UnitPrice - x.SellingCost - cost, x.Note, x.CreatedAt);
    }
}
