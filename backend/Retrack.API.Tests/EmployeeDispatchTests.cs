using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.Models;
using Retrack.API.Services.Employee;
using Retrack.API.Services.Depot;
using Xunit;

namespace Retrack.API.Tests;

public sealed class EmployeeDispatchTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private AppDbContext db = null!;
    private readonly User seller = NewUser("SELLER"), first = NewUser("DEPOT_EMPLOYEE"), second = NewUser("DEPOT_EMPLOYEE");
    private readonly Depot depot = new() { Owner = NewUser("DEPOT_OWNER"), VerificationStatus = "APPROVED" };
    private EmployeeCollectionArea area = null!, nearby = null!;
    private EmployeeDispatchShift a = null!, b = null!;
    private static DateTime TestNow => Retrack.API.Services.Employee.PickupSchedule.At(Retrack.API.Services.Employee.PickupSchedule.Today(DateTime.UtcNow),12);
    private EmployeeDispatchService Service => new(new Retrack.API.Repositories.EmployeeDispatchRepository(db),new Retrack.API.Repositories.StaffUnitOfWork(db),new DispatchTestClock(TestNow));
    private static User NewUser(string role) => new() { Email = $"{Guid.NewGuid():N}@test.local", Role = role, FullName = role };
    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        connection.CreateFunction("NOW", () => DateTime.UtcNow.ToString("O"));
        db = new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(seller);
        db.DepotStaffs.AddRange(new DepotStaff { User = first, Depot = depot, StaffType = first.Role },
            new DepotStaff { User = second, Depot = depot, StaffType = second.Role });
        area = new() { DepotId = depot.Id, Name = "Khu A", Latitude = 16.05, Longitude = 108.22 };
        nearby = new() { DepotId = depot.Id, Name = "Khu B", Latitude = 16.06, Longitude = 108.22 };
        db.EmployeeCollectionAreas.AddRange(area, nearby);
        a = Shift(first, area); b = Shift(second, nearby);
        db.EmployeeDispatchShifts.AddRange(a,b);
        await db.SaveChangesAsync();
    }
    private static EmployeeDispatchShift Shift(User user, EmployeeCollectionArea area) => new()
    {
        EmployeeId = user.Id, AreaId = area.Id, StartsAt = TestNow.AddMinutes(-1),
        EndsAt = TestNow.AddHours(7), MaxPendingOrders = 10
    };
    private async Task<Guid> Pickup(string status = "PENDING", Guid? employee = null, DateTime? preferred = null)
    {
        var p = new PickupRequest { SellerId = seller.Id, TargetDepotId = depot.Id, Latitude = 16.05m,
            Longitude = 108.22m, Address = "Điểm kiểm thử", Status = status, AcceptedCollectorId = employee, PreferredDatetime = preferred };
        db.PickupRequests.Add(p); await db.SaveChangesAsync(); return p.Id;
    }
    private Task<PickupRequest> Read(Guid id) => db.PickupRequests.AsNoTracking().SingleAsync(p => p.Id == id);
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }

    [Fact]
    public async Task AssignsHomeAreaAndDoesNotDuplicateOnRetry()
    {
        var id = await Pickup(); await Service.DispatchAsync(default); await Service.DispatchAsync(default);
        Assert.Equal(first.Id, (await Read(id)).AcceptedCollectorId);
        Assert.Equal("SCHEDULED", (await Read(id)).Status);
        Assert.Single(await db.EmployeeDispatchEvents.ToListAsync());
        Assert.Equal(2, await db.Notifications.CountAsync());
    }
    [Fact]
    public async Task DifferentSellerCoordinatesInSameAreaUseSameEmployee()
    {
        var one = await Pickup();
        var two = await Pickup();
        var moved = await db.PickupRequests.FindAsync(two);
        moved!.Longitude = 108.225m;
        await db.SaveChangesAsync();
        await Service.DispatchAsync(default);
        Assert.Equal(first.Id, (await Read(one)).AcceptedCollectorId);
        Assert.Equal(first.Id, (await Read(two)).AcceptedCollectorId);
    }

    [Fact]
    public async Task StoppedDoesNotTransferToDistantAreaInSameDepot()
    {
        nearby.Latitude = 16.15; await db.SaveChangesAsync();
        var id = await Pickup("SCHEDULED", first.Id);
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("STOPPED", "Ngừng ca do sự cố phương tiện"), default);
        Assert.Null((await Read(id)).AcceptedCollectorId);
        Assert.Equal("PENDING", (await Read(id)).Status);
    }

    [Fact]
    public async Task ChosenDepotAssignsOutsideAllAreasToNearestOwnArea()
    {
        var id = await Pickup();
        (await db.PickupRequests.FindAsync(id))!.Latitude = 16.3m;
        await db.SaveChangesAsync();
        await Service.DispatchAsync(default);
        Assert.Equal(second.Id, (await Read(id)).AcceptedCollectorId);
        Assert.Equal(depot.Id, (await Read(id)).TargetDepotId);
    }
    [Fact]
    public async Task FullHoldsUnstartedForResumeWhileStoppedTransfersToNearbyAndKeepsCargo()
    {
        var id = await Pickup("SCHEDULED", first.Id);
        var started = await Pickup("IN_PROGRESS", first.Id);

        // 1. Báo đầy xe (FULL) -> giữ tạm đơn chưa check-in cho chính nhân viên, worker chạy cũng KHÔNG đẩy sang người khác.
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("FULL", "Xe đã đầy, về bàn giao hàng"), default);
        await Service.DispatchAsync(default);
        Assert.Null((await Read(id)).AcceptedCollectorId);
        Assert.Equal("PENDING", (await Read(id)).Status);
        Assert.Equal(first.Id, (await Read(started)).AcceptedCollectorId);

        // Lý do chờ hiển thị cho Chủ kho phải thân thiện, có tên nhân viên, không lộ mã nội bộ HELD_BY_FULL:<guid>.
        var depotDispatchRepo = new Retrack.API.Repositories.DepotDispatchRepository(db);
        var pendingPage = await depotDispatchRepo.PickupsAsync(depot.Id, new Retrack.API.DTOs.Depot.DepotQuery { Status = "PENDING" });
        var pendingRow = Assert.Single(pendingPage.Items, x => x.Id == id);
        Assert.Equal($"Đang giữ đơn cho nhân viên {first.FullName} (tạm dừng ca về kho bàn giao hàng)", pendingRow.QueueReason);
        var pendingDetail = await depotDispatchRepo.DetailAsync(depot.Id, id);
        Assert.Equal(pendingRow.QueueReason, pendingDetail?.QueueReason);

        // 2. Mở nhận đơn lại (AVAILABLE) -> tự khôi phục đúng các đơn đã tạm giữ về pool của nhân viên.
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("AVAILABLE", null), default);
        Assert.Equal(first.Id, (await Read(id)).AcceptedCollectorId);
        Assert.Equal("SCHEDULED", (await Read(id)).Status);

        // 3. Ngừng hẳn ca (STOPPED) -> đẩy đơn chưa check-in sang nhân viên lân cận, giữ lại đơn đã check-in.
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("STOPPED", "Ngừng ca vì việc đột xuất"), default);
        Assert.Equal(second.Id, (await Read(id)).AcceptedCollectorId);
        Assert.Equal(first.Id, (await Read(started)).AcceptedCollectorId);
    }

    [Fact]
    public async Task NearbyEmployeeOfAnotherDepotCannotReceiveTransferredOrder()
    {
        var otherEmployee = NewUser("DEPOT_EMPLOYEE");
        var otherDepot = new Depot { Owner = NewUser("DEPOT_OWNER"), VerificationStatus = "APPROVED" };
        db.DepotStaffs.Add(new DepotStaff { User = otherEmployee, Depot = otherDepot, StaffType = otherEmployee.Role });
        var otherArea = new EmployeeCollectionArea { DepotId = otherDepot.Id, Name = "Vùng trùng tọa độ", Latitude = area.Latitude, Longitude = area.Longitude };
        db.EmployeeCollectionAreas.Add(otherArea);
        db.EmployeeDispatchShifts.Add(Shift(otherEmployee, otherArea));
        b.Availability = "STOPPED";
        await db.SaveChangesAsync();
        var id = await Pickup("SCHEDULED", first.Id);
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("STOPPED", "Xe hỏng cần dừng ca hôm nay"), default);
        await Service.DispatchAsync(default);
        Assert.Null((await Read(id)).AcceptedCollectorId);
        Assert.Equal(depot.Id, (await Read(id)).TargetDepotId);
        Assert.DoesNotContain(await db.EmployeeDispatchEvents.ToListAsync(), e => e.ToEmployeeId == otherEmployee.Id);
    }

    [Fact]
    public async Task NewNearbyOrderJoinsEmployeeWhoAlreadyHasCheckedInOrder()
    {
        var active = await Pickup("IN_PROGRESS", first.Id);
        var newId = await Pickup();
        (await db.PickupRequests.FindAsync(newId))!.Longitude = 108.225m;
        await db.SaveChangesAsync();
        await Service.DispatchAsync(default);
        Assert.Equal(first.Id, (await Read(active)).AcceptedCollectorId);
        Assert.Equal(first.Id, (await Read(newId)).AcceptedCollectorId);
        Assert.Equal("SCHEDULED", (await Read(newId)).Status);
    }
    [Fact]
    public async Task AllUnavailableQueuesAndNotifiesOwnerOnce()
    {
        a.Availability = b.Availability = "STOPPED"; await db.SaveChangesAsync();
        var id = await Pickup(); await Service.DispatchAsync(default); await Service.DispatchAsync(default);
        Assert.Null((await Read(id)).AcceptedCollectorId);
        Assert.Equal("PENDING",(await Read(id)).Status);
        Assert.Single(await db.Notifications.ToListAsync());
        Assert.NotEqual("ASSIGNED",(await db.EmployeeDispatchQueues.SingleAsync()).Reason);
    }
    [Fact]
    public async Task EmployeeExplicitlyResumingCanReceiveWaitingOrdersAgain()
    {
        var id = await Pickup(); await Service.DispatchAsync(default);
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("FULL", "Xe đã đầy cần bàn giao hàng"), default);
        await Service.DispatchAsync(default);
        Assert.Null((await Read(id)).AcceptedCollectorId);
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("AVAILABLE", null), default);
        Assert.Equal(first.Id, (await Read(id)).AcceptedCollectorId);
        Assert.Equal(3, await db.EmployeeDispatchEvents.CountAsync());
    }
    [Fact]
    public async Task FutureDayWaitsAndFreshImmediateRequestIsAssigned()
    {
        var future = await Pickup(preferred:DateTime.UtcNow.AddDays(2));
        var immediate = await Pickup();
        await Service.DispatchAsync(default);
        Assert.Null((await Read(future)).AcceptedCollectorId);
        Assert.Equal(first.Id,(await Read(immediate)).AcceptedCollectorId);
    }
    [Fact]
    public async Task WorkloadLimitFallsBackToNeighbor()
    {
        a.MaxPendingOrders = 1; await db.SaveChangesAsync();
        await Pickup("IN_PROGRESS",first.Id);
        var id = await Pickup(); await Service.DispatchAsync(default);
        Assert.Equal(second.Id,(await Read(id)).AcceptedCollectorId);
    }
    [Fact]
    public async Task BatchTransferRespectsRecipientLimit()
    {
        b.MaxPendingOrders = 1; await db.SaveChangesAsync();
        await Pickup("SCHEDULED", first.Id); await Pickup("SCHEDULED", first.Id);
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("STOPPED", "Ngừng ca cần chuyển đơn"), default);
        Assert.Equal(1, await db.PickupRequests.CountAsync(p => p.AcceptedCollectorId == second.Id));
        Assert.Equal(1, await db.PickupRequests.CountAsync(p => p.Status == "PENDING"));
    }
    [Fact]
    public async Task ExpiredShiftTransfersOrder()
    {
        a.EndsAt = TestNow.AddSeconds(-1); await db.SaveChangesAsync();
        var id = await Pickup("SCHEDULED",first.Id); await Service.DispatchAsync(default);
        Assert.Equal(second.Id,(await Read(id)).AcceptedCollectorId);
    }
    [Theory]
    [InlineData("WEIGHED")][InlineData("SELLER_CONFIRMED")][InlineData("DONE")][InlineData("CANCELLED")]
    public async Task LaterStatesNeverReassigned(string state)
    {
        var id = await Pickup(state,first.Id);
        await Service.ChangeAvailabilityAsync(first.Id,a.Id,new("STOPPED","Ngừng ca vì việc cá nhân"),default);
        await Service.DispatchAsync(default);
        Assert.Equal(first.Id,(await Read(id)).AcceptedCollectorId);
        Assert.Equal(state,(await Read(id)).Status);
    }
    [Fact]
    public async Task OtherAccountAndInvalidReasonCannotChangeShift()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.ChangeAvailabilityAsync(second.Id,a.Id,new("FULL","Xe đã đầy cần về kho"),default));
        await Assert.ThrowsAsync<ArgumentException>(() => Service.ChangeAvailabilityAsync(first.Id,a.Id,new("FULL",""),default));
        await Assert.ThrowsAsync<ArgumentException>(() => Service.ChangeAvailabilityAsync(first.Id,a.Id,new("INVALID",""),default));
    }
    [Fact]
    public async Task StoppedShiftCannotSelfResume()
    {
        await Service.ChangeAvailabilityAsync(first.Id,a.Id,new("STOPPED","Ngừng ca vì việc cá nhân"),default);
        await Assert.ThrowsAsync<DepotConflictException>(() => Service.ChangeAvailabilityAsync(first.Id,a.Id,new("AVAILABLE",null),default));
    }
    [Fact]
    public async Task UnverifiedDepotDoesNotReceiveNewOrders()
    {
        depot.VerificationStatus = "UNVERIFIED"; await db.SaveChangesAsync();
        var id = await Pickup(); await Service.DispatchAsync(default);
        Assert.Null((await Read(id)).AcceptedCollectorId);
    }
    [Fact] public async Task ExpiredAndYesterdayOrdersRequireOwnerAndDoNotMoveTomorrow(){
        var id=await Pickup("SCHEDULED",first.Id);
        var p=await db.PickupRequests.FindAsync(id);p!.CollectionDate=PickupSchedule.Today(TestNow).AddDays(-1);
        await db.SaveChangesAsync();await Service.DispatchAsync(default);await Service.DispatchAsync(default);
        p=await Read(id);Assert.True(p.RequiresOwnerReview);Assert.Null(p.AcceptedCollectorId);Assert.Equal("PENDING",p.Status);
        Assert.Single(await db.EmployeeDispatchEvents.ToListAsync());
    }
    [Fact] public async Task FutureSlotAssignedBeforeStartButExpiredSlotRequiresOwner(){
        var valid=await Pickup();var late=await Pickup();
        var today=PickupSchedule.Today(TestNow);
        foreach(var id in new[]{valid,late}) (await db.PickupRequests.FindAsync(id))!.CollectionDate=today;
        var p=await db.PickupRequests.FindAsync(valid);p!.PreferredDatetime=PickupSchedule.At(today,13);p.PreferredEndDatetime=PickupSchedule.At(today,15);
        p=await db.PickupRequests.FindAsync(late);p!.PreferredDatetime=PickupSchedule.At(today,9);p.PreferredEndDatetime=PickupSchedule.At(today,11);
        await db.SaveChangesAsync();await Service.DispatchAsync(default);
        Assert.Equal(first.Id,(await Read(valid)).AcceptedCollectorId);Assert.True((await Read(late)).RequiresOwnerReview);
    }
    [Fact] public async Task WaitingOrderAutomaticallyReturnsWhenEmployeeResumesBeforeWindowExpires(){
        var id=await Pickup();a.Availability=b.Availability="FULL";await db.SaveChangesAsync();await Service.DispatchAsync(default);
        Assert.Null((await Read(id)).AcceptedCollectorId);Assert.False((await Read(id)).RequiresOwnerReview);
        await Service.ChangeAvailabilityAsync(first.Id,a.Id,new("AVAILABLE",null),default);await Service.DispatchAsync(default);
        Assert.Equal(first.Id,(await Read(id)).AcceptedCollectorId);
    }

    [Fact]
    public async Task StoppedTransfersUnstartedWithin8KmAndBalancesAcrossNearbyAreas()
    {
        // Mô phỏng cụm Đà Nẵng: Hòa Quý (15.988, 108.235) -> Hòa Cường (~5.1 km) và Mỹ An – Mỹ Khê (~7.1 km).
        var third = NewUser("DEPOT_EMPLOYEE");
        db.DepotStaffs.Add(new DepotStaff { User = third, Depot = depot, StaffType = third.Role });
        var myAn = new EmployeeCollectionArea { DepotId = depot.Id, Name = "Mỹ An – Mỹ Khê", Latitude = 16.0506, Longitude = 108.2489 };
        db.EmployeeCollectionAreas.Add(myAn);
        db.EmployeeDispatchShifts.Add(Shift(third, myAn));
        area.Latitude = 15.9874; area.Longitude = 108.2562;
        nearby.Latitude = 16.0322; nearby.Longitude = 108.2213;
        await db.SaveChangesAsync();

        var unstartedIds = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            var pid = await Pickup("SCHEDULED", first.Id);
            var p = await db.PickupRequests.FindAsync(pid);
            p!.Latitude = 15.988m; p.Longitude = 108.235m;
            unstartedIds.Add(pid);
        }
        var started = await Pickup("IN_PROGRESS", first.Id);
        await db.SaveChangesAsync();

        // Nếu FULL trước rồi STOPPED -> toàn bộ đơn từng giữ tạm vẫn được giải phóng & chia tải cho cả 2 vùng gần nhất.
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("FULL", "Tạm dừng chở hàng về kho"), default);
        Assert.All(unstartedIds, id => Assert.Null(db.PickupRequests.AsNoTracking().Single(p => p.Id == id).AcceptedCollectorId));
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("STOPPED", "Ngừng ca vì việc đột xuất"), default);

        Assert.Equal(first.Id, (await Read(started)).AcceptedCollectorId);
        var secondCount = await db.PickupRequests.CountAsync(p => unstartedIds.Contains(p.Id) && p.AcceptedCollectorId == second.Id);
        var thirdCount = await db.PickupRequests.CountAsync(p => unstartedIds.Contains(p.Id) && p.AcceptedCollectorId == third.Id);
        Assert.Equal(6, secondCount + thirdCount);
        Assert.True(secondCount > 0 && thirdCount > 0, $"Kỳ vọng chia tải cho cả 2 nhân viên lân cận nhưng nhận second={secondCount}, third={thirdCount}");
    }

    [Fact]
    public async Task ShiftHandoverCreatesDraftReceiptAndOnlyAddsVerifiedWeightAfterOwnerPosts()
    {
        var pickup = new PickupRequest
        {
            SellerId = seller.Id,
            TargetDepotId = depot.Id,
            AcceptedCollectorId = first.Id,
            Latitude = 16.05m,
            Longitude = 108.22m,
            Address = "Điểm thu gom thực tế",
            Status = "DONE",
            DispatchReviewReason = "SHIFT_INTAKE_PENDING",
            GrossAmount = 100000m,
            NetAmount = 100000m,
            StockReceivedAt = TestNow,
            Items = [new PickupRequestItem { MaterialType = "PET", WeightKg = 10m, PricePerKg = 10000m, SubTotal = 100000m }],
        };
        db.PickupRequests.Add(pickup);
        await db.SaveChangesAsync();

        var scope = new DepotService(new Retrack.API.Repositories.DepotOwnerRepository(db), new Retrack.API.Repositories.DepotPaymentReadRepository(db));
        var stock = new DepotStockService(new Retrack.API.Repositories.DepotStockRepository(db), new Retrack.API.Repositories.DepotBatchRepository(db), new Retrack.API.Repositories.DepotUnitOfWork(db), scope);

        // 1. Đơn DONE từ ca thu gom chưa tự cộng vào tồn kho trước khi nhân viên chở về & chủ kho kiểm đếm.
        var autoStockCount = await db.PickupRequestItems
            .CountAsync(i => i.PickupRequest.TargetDepotId == depot.Id && i.PickupRequest.Status == "DONE"
                && (i.PickupRequest.DispatchReviewReason == null || !i.PickupRequest.DispatchReviewReason.StartsWith("SHIFT_INTAKE_")));
        Assert.Equal(0, autoStockCount);
        Assert.Empty(await db.DepotStockReceipts.Where(r => r.DepotId == depot.Id).ToListAsync());

        // 2. Nhân viên bấm Báo đầy xe (FULL) -> tự tạo phiếu nhập nháp 10 kg PET cho chủ kho (DRAFT, chưa cộng tồn).
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("FULL", "Xe đầy, chở hàng về kho kiểm đếm"), default);
        var draft = Assert.Single(await db.DepotStockReceipts.Include(r => r.Lines).Where(r => r.DepotId == depot.Id).ToListAsync());
        Assert.Equal("DRAFT", draft.Status);
        Assert.StartsWith("EMPLOYEE_SHIFT_HANDOVER:", draft.SourceRevision);
        Assert.Equal(100000m, draft.PurchaseCost);
        var draftLine = Assert.Single(draft.Lines);
        Assert.Equal("PET", draftLine.MaterialType);
        Assert.Equal(10m, draftLine.Quantity);
        Assert.Contains("NV khai báo", draftLine.ConditionNote);
        Assert.StartsWith("SHIFT_INTAKE_DRAFTED:", (await Read(pickup.Id)).DispatchReviewReason);
        Assert.Contains(await db.Notifications.ToListAsync(), n => n.UserId == depot.OwnerId && n.Category == "STOCK" && n.TargetId == draft.Id);

        // 3. Mở lại ca rồi ngừng ca lần 2 không tạo trùng phiếu nháp cho cùng đơn đã gom.
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("AVAILABLE", null), default);
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("STOPPED", "Ngừng ca kết thúc ngày"), default);
        Assert.Single(await db.DepotStockReceipts.Where(r => r.DepotId == depot.Id).ToListAsync());

        // 4. Chủ kho cân lại thực tế chỉ còn 5 kg -> sửa phiếu nháp 10 kg -> 5 kg và ghi sổ (POSTED).
        // Đồng hồ giả lập của ca là 12:00 hôm nay (giờ VN) nên mốc nhận của phiếu nháp có thể còn ở tương lai so với giờ thật khi test chạy
        // trước 12:00 (CI lúc 00:00–12:00 giờ VN), trong khi DepotStockService từ chối nhận hàng ở tương lai. Chủ kho kiểm đếm sau khi hàng về,
        // nên lùi mốc nhận về quá khứ để test không phụ thuộc giờ chạy.
        draft.ReceivedAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        var loaded = await stock.GetAsync(depot.OwnerId, depot.Id, draft.Id);
        await stock.UpdateDraftAsync(depot.OwnerId, depot.Id, draft.Id, new()
        {
            ExpectedRevision = loaded.Revision,
            Reference = loaded.Reference,
            PurchaseCost = loaded.PurchaseCost,
            CostsConfirmed = true,
            Lines = [new() { Kind = "MATERIAL", MaterialType = "PET", Name = "Nhựa PET", Unit = "kg", Quantity = 5m, ReferencePrice = 10000m, DirectCost = 0 }],
            Expenses = [],
        });
        var posted = await stock.ReviewAsync(depot.OwnerId, depot.Id, draft.Id, "POSTED");
        Assert.Equal("POSTED", posted.Status);
        Assert.Equal(5m, Assert.Single(posted.Lines).Quantity);

        // 5. Tổng khối lượng ghi nhận vào kho chỉ tính đúng 5 kg từ phiếu đã duyệt (không cộng lặp đơn gốc).
        var postedKg = (await db.DepotStockLines.AsNoTracking()
            .Where(x => x.Receipt.DepotId == depot.Id && x.Receipt.Status == "POSTED" && x.Kind == "MATERIAL")
            .Select(x => x.Quantity).ToListAsync()).Sum();
        var pickupAutoKg = (await db.PickupRequestItems.AsNoTracking()
            .Where(i => i.PickupRequest.TargetDepotId == depot.Id && i.PickupRequest.Status == "DONE"
                && (i.PickupRequest.DispatchReviewReason == null || !i.PickupRequest.DispatchReviewReason.StartsWith("SHIFT_INTAKE_")))
            .Select(i => i.WeightKg).ToListAsync()).Sum();
        Assert.Equal(5m, postedKg + pickupAutoKg);
    }

    [Fact]
    public async Task PaymentIsBlockedUntilGoodsReturnToDepotAndOwnerPostsVerifiedReceipt()
    {
        var pickup = new PickupRequest
        {
            SellerId = seller.Id,
            TargetDepotId = depot.Id,
            AcceptedCollectorId = first.Id,
            Latitude = 16.05m,
            Longitude = 108.22m,
            Address = "Điểm thu gom kiểm soát thanh toán",
            Status = "AWAITING_PAYMENT",
            DispatchReviewReason = "SHIFT_INTAKE_PENDING",
            GrossAmount = 100000m,
            NetAmount = 100000m,
            StockReceivedAt = TestNow,
            Items = [new PickupRequestItem { MaterialType = "PET", WeightKg = 10m, PricePerKg = 10000m, SubTotal = 100000m }],
        };
        db.PickupRequests.Add(pickup);
        await db.SaveChangesAsync();

        var ownerRepo = new Retrack.API.Repositories.DepotOwnerRepository(db);
        var payRead = new Retrack.API.Repositories.DepotPaymentReadRepository(db);
        var scope = new DepotService(ownerRepo, payRead);
        var uow = new Retrack.API.Repositories.DepotUnitOfWork(db);
        var stock = new DepotStockService(new Retrack.API.Repositories.DepotStockRepository(db), new Retrack.API.Repositories.DepotBatchRepository(db), uow, scope);
        var payments = new DepotPaymentService(ownerRepo, new Retrack.API.Repositories.DepotPaymentRepository(db), uow);

        // 1. Hàng đang trên xe nhân viên (SHIFT_INTAKE_PENDING) -> CẤM thanh toán.
        var detailPending = await payRead.FindAsync(depot.Id, pickup.Id);
        Assert.Equal("PENDING", detailPending!.ShiftIntakeStatus);
        await Assert.ThrowsAsync<DepotConflictException>(() =>
            payments.MarkSentAsync(pickup.Id, depot.OwnerId, "https://proof.test/1.jpg", "BANK_TRANSFER", null));

        // 2. Nhân viên bấm FULL mang hàng về kho -> tạo phiếu nháp (DRAFTED), VẪN CẤM thanh toán trước khi kiểm đếm.
        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("FULL", "Chở hàng về kho kiểm đếm thực tế"), default);
        var draft = Assert.Single(await db.DepotStockReceipts.Include(r => r.Lines).Where(r => r.DepotId == depot.Id).ToListAsync());
        var detailDrafted = await payRead.FindAsync(depot.Id, pickup.Id);
        Assert.Equal("DRAFTED", detailDrafted!.ShiftIntakeStatus);
        Assert.Equal(draft.Id, detailDrafted.ShiftIntakeReceiptId);
        await Assert.ThrowsAsync<DepotConflictException>(() =>
            payments.MarkSentAsync(pickup.Id, depot.OwnerId, "https://proof.test/1.jpg", "BANK_TRANSFER", null));

        // 3. Chủ kho cân lại thực tế còn 5 kg và ghi sổ nhập kho (POSTED) -> mở khóa thanh toán (VERIFIED).
        draft.ReceivedAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        var loaded = await stock.GetAsync(depot.OwnerId, depot.Id, draft.Id);
        await stock.UpdateDraftAsync(depot.OwnerId, depot.Id, draft.Id, new()
        {
            ExpectedRevision = loaded.Revision,
            Reference = loaded.Reference,
            PurchaseCost = loaded.PurchaseCost,
            CostsConfirmed = true,
            Lines = [new() { Kind = "MATERIAL", MaterialType = "PET", Name = "Nhựa PET", Unit = "kg", Quantity = 5m, ReferencePrice = 10000m, DirectCost = 0 }],
            Expenses = [],
        });
        await stock.ReviewAsync(depot.OwnerId, depot.Id, draft.Id, "POSTED");

        var detailVerified = await payRead.FindAsync(depot.Id, pickup.Id);
        Assert.Equal("VERIFIED", detailVerified!.ShiftIntakeStatus);
        Assert.Equal($"SHIFT_INTAKE_VERIFIED:{draft.Id:N}", (await Read(pickup.Id)).DispatchReviewReason);

        // 4. Sau khi đã kiểm đếm nhập kho -> thanh toán cho Seller đúng số tiền đã thỏa thuận (100.000 đ) thành công.
        var sent = await payments.MarkSentAsync(pickup.Id, depot.OwnerId, "https://proof.test/1.jpg", "BANK_TRANSFER", null);
        Assert.Equal("PAYMENT_SENT", sent.Status);
        var tx = Assert.Single(await db.PlatformTransactions.ToListAsync());
        Assert.Equal(100000m, tx.TransactionAmount);
        Assert.Equal(0m, tx.FeeAmount);
    }

    [Fact]
    public async Task RejectedShiftHandoverReceiptKeepsPaymentBlocked()
    {
        var pickup = new PickupRequest
        {
            SellerId = seller.Id,
            TargetDepotId = depot.Id,
            AcceptedCollectorId = first.Id,
            Latitude = 16.05m,
            Longitude = 108.22m,
            Address = "Điểm thu gom bị từ chối phiếu",
            Status = "AWAITING_PAYMENT",
            DispatchReviewReason = "SHIFT_INTAKE_PENDING",
            GrossAmount = 50000m,
            NetAmount = 50000m,
            StockReceivedAt = TestNow,
            Items = [new PickupRequestItem { MaterialType = "IRON", WeightKg = 5m, PricePerKg = 10000m, SubTotal = 50000m }],
        };
        db.PickupRequests.Add(pickup);
        await db.SaveChangesAsync();

        var ownerRepo = new Retrack.API.Repositories.DepotOwnerRepository(db);
        var payRead = new Retrack.API.Repositories.DepotPaymentReadRepository(db);
        var scope = new DepotService(ownerRepo, payRead);
        var uow = new Retrack.API.Repositories.DepotUnitOfWork(db);
        var stock = new DepotStockService(new Retrack.API.Repositories.DepotStockRepository(db), new Retrack.API.Repositories.DepotBatchRepository(db), uow, scope);
        var payments = new DepotPaymentService(ownerRepo, new Retrack.API.Repositories.DepotPaymentRepository(db), uow);

        await Service.ChangeAvailabilityAsync(first.Id, a.Id, new("FULL", "Chở hàng về kho kiểm đếm"), default);
        var draft = Assert.Single(await db.DepotStockReceipts.Where(r => r.DepotId == depot.Id).ToListAsync());
        await stock.ReviewAsync(depot.OwnerId, depot.Id, draft.Id, "REJECTED", "Thiếu hàng nghiêm trọng, cần làm việc lại với nhân viên");

        var detailRejected = await payRead.FindAsync(depot.Id, pickup.Id);
        Assert.Equal("REJECTED", detailRejected!.ShiftIntakeStatus);
        await Assert.ThrowsAsync<DepotConflictException>(() =>
            payments.MarkSentAsync(pickup.Id, depot.OwnerId, "https://proof.test/2.jpg", "BANK_TRANSFER", null));
    }

}
