using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Retrack.API.Data;
using Retrack.API.DTOs.Liquidation;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services.Depot;
using Retrack.API.Services.ESign;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Liquidation;
using Xunit;

namespace Retrack.API.Tests;

public sealed class VietnameseNumberTests
{
    [Theory]
    [InlineData(1060000, "Một triệu không trăm sáu mươi nghìn đồng")]
    [InlineData(10600000, "Mười triệu sáu trăm nghìn đồng")]
    [InlineData(9540000, "Chín triệu năm trăm bốn mươi nghìn đồng")]
    [InlineData(1005000000, "Một tỷ không trăm lẻ năm triệu đồng")]
    [InlineData(0, "Không đồng")]
    [InlineData(21500, "Hai mươi mốt nghìn năm trăm đồng")]
    public void Amounts_are_read_like_the_frontend(long amount, string expected) =>
        Assert.Equal(expected, VietnameseNumber.AmountInWords(amount));
}

/// <summary>
/// Ký DocuSign hợp đồng mua bán hạng mục thanh lý V2 trên PostgreSQL thật (schema tạm trong Retrack_TV2_test, tự xóa sau test), DocuSign giả lập.
/// Kiểm tra: chưa cấu hình thì luồng cũ không đổi; đã cấu hình thì chặn báo thanh toán tới khi COMPLETED; quyền theo user + kho; ký lặp; từ chối/hủy;
/// race tạo envelope; mã băm đổi khi nội dung đổi; webhook.
/// </summary>
public sealed class LiquidationEsignPostgresTests : IAsyncLifetime
{
    private readonly string schema = "liq_esign_" + Guid.NewGuid().ToString("N");
    private NpgsqlConnection admin = null!;
    private string connection = null!;
    private readonly Guid seller = Guid.NewGuid(), otherSeller = Guid.NewGuid(), ownerA = Guid.NewGuid(), ownerB = Guid.NewGuid();
    private readonly Guid depotA = Guid.NewGuid(), depotB = Guid.NewGuid();
    private readonly ManualClock clock = new(DateTime.UtcNow);
    private readonly FakeDocuSign client = new();

    public async Task InitializeAsync()
    {
        var source = Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(source)) return;
        var parsed = new NpgsqlConnectionStringBuilder(source);
        Assert.Equal("Retrack_TV2_test", parsed.Database);
        Assert.Contains(parsed.Host, new[] { "localhost", "127.0.0.1" });
        admin = new(source); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        connection = new NpgsqlConnectionStringBuilder(source) { SearchPath = schema + ",public", Pooling = false }.ConnectionString;
        var sql = await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../db/bootstrap/retrack-system.sql")));
        await using (var setup = new NpgsqlConnection(connection))
        {
            await setup.OpenAsync();
            await using var command = new NpgsqlCommand(sql[..sql.IndexOf("-- RETRACK_SCHEMA_END", StringComparison.Ordinal)] + "\nCOMMIT;", setup) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync();
        }
        await using var db = Open();
        db.Users.AddRange(
            new User { Id = seller, Role = "SELLER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Nguyễn Thị Lan", Phone = "0900000001" },
            new User { Id = otherSeller, Role = "SELLER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Seller khác", Phone = "0900000004" },
            new User { Id = ownerA, Role = "DEPOT_OWNER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Chủ kho A", Phone = "0900000002" },
            new User { Id = ownerB, Role = "DEPOT_OWNER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Ngô Sỹ Giá", Phone = "0900000003" });
        db.Depots.AddRange(new Depot { Id = depotA, OwnerId = ownerA, Name = "Kho A", Address = "1 Đường A", VerificationStatus = "APPROVED" },
            new Depot { Id = depotB, OwnerId = ownerB, Name = "Kho Phế Liệu B", Address = "45 Trần Cao Vân", VerificationStatus = "APPROVED" });
        db.DepotSubscriptions.AddRange(new DepotSubscription { DepotId = depotA, TrialStartedAt = clock.Now, TrialEndsAt = clock.Now.AddDays(14) },
            new DepotSubscription { DepotId = depotB, TrialStartedAt = clock.Now, TrialEndsAt = clock.Now.AddDays(14) });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (admin == null) return;
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin); await drop.ExecuteNonQueryAsync(); await admin.DisposeAsync();
    }

    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
    private static DepotService Scope(AppDbContext db) => new(new DepotOwnerRepository(db), new DepotPaymentReadRepository(db));
    private LiquidationV2Service V2(AppDbContext db) => new(new LiquidationV2Repository(db), Scope(db), new DepotUnitOfWork(db), new DepotBatchRepository(db), clock, client);
    private LiquidationEsignService Esign(AppDbContext db) => new(db, client, Scope(db), new ConfigurationBuilder().Build(), NullLogger<LiquidationEsignService>.Instance);
    private async Task<T> Run<T>(Func<LiquidationV2Service, Task<T>> action) { await using var db = Open(); return await action(V2(db)); }
    private async Task Run(Func<LiquidationV2Service, Task> action) { await using var db = Open(); await action(V2(db)); }
    private async Task<T> Sign<T>(Func<LiquidationEsignService, Task<T>> action) { await using var db = Open(); return await action(Esign(db)); }
    private LiquidationEsignActor SellerActor => new(seller, true, null);
    private LiquidationEsignActor BuyerActor => new(ownerB, false, depotB);
    private static EnvelopeState State(string status, bool sellerDone, bool buyerDone) => new(status, status == "completed" ? DateTime.UtcNow : null,
        [new("1", sellerDone ? "completed" : "sent", sellerDone ? DateTime.UtcNow : null, null), new("2", buyerDone ? "completed" : "sent", buyerDone ? DateTime.UtcNow : null, null)]);

    private CreateLiquidationV2Dto Campaign() => new()
    {
        OperationId = Guid.NewGuid(), Title = "Thanh lý xưởng cơ khí Hòa Khánh", Description = "Thanh lý sắt vụn và tivi cũ tại xưởng.",
        CollectionTerms = "Bên mua tự bốc xếp, thu gom trong giờ hành chính.", PublicArea = "Liên Chiểu, Đà Nẵng",
        Address = "12 Đường Thử, Liên Chiểu", ContactPhone = "0900000001",
        SurveyStart = clock.Now.AddMinutes(1), SurveyEnd = clock.Now.AddMinutes(10), BiddingStart = clock.Now.AddMinutes(10), BiddingEnd = clock.Now.AddMinutes(60),
        CollectionWindowHours = 72, AcceptedTerms = true,
        Items =
        [
            new() { MaterialCode = "IRON", Name = "Sắt vụn", Description = "Sắt lẫn tạp, cần phân loại", Unit = "kg", Quantity = 100, StartingUnitPrice = 3000, BidIncrement = 100 },
            new() { Name = "Tivi CRT cũ", Description = "Tivi CRT 21 inch, không còn chạy", Unit = "cai", Quantity = 2, StartingUnitPrice = 50000, BidIncrement = 5000 },
        ]
    };

    /// <summary>Kho B thắng cả hai hạng mục. <paramref name="measured"/> = phiên chốt cân (mặc định hiện hành); false = phiên cũ tính theo lượng đăng.</summary>
    private async Task<LiquidationV2AgreementDto> AwardAsync(bool measured = true)
    {
        var created = await Run(s => s.CreateAsync(seller, Campaign()));
        if (!measured) { await using var db = Open(); var lot = await db.LiquidationLots.SingleAsync(x => x.Id == created.Campaign.Id); lot.PricingBasis = "POSTED_QUANTITY"; await db.SaveChangesAsync(); }
        var lotId = created.Campaign.Id;
        var iron = created.Items.Single(x => x.Unit == "kg").Id; var tv = created.Items.Single(x => x.Unit == "cai").Id;
        clock.Advance(TimeSpan.FromMinutes(2));
        await Run(s => s.RegisterAsync(ownerB, depotB, lotId, new(true, [iron, tv])));
        await Run(s => s.ConfirmSurveyAsync(ownerB, depotB, lotId, true));
        clock.Advance(TimeSpan.FromMinutes(9));
        await Run(s => s.BidAsync(ownerB, depotB, lotId, iron, new(Guid.NewGuid(), 3200, 0)));
        await Run(s => s.BidAsync(ownerB, depotB, lotId, tv, new(Guid.NewGuid(), 55000, 0)));
        clock.Advance(TimeSpan.FromHours(2));
        await Run(s => s.FinalizeAsync(lotId));
        var detail = await Run(s => s.DetailAsync(ownerB, depotB, lotId));
        return await Run(s => s.AgreementAsync(ownerB, depotB, detail.AgreementId!.Value));
    }

    /// <summary>Thỏa thuận đã chốt cân (Seller xác nhận 95 kg + 2 cái): bước kế tiếp là ký rồi thanh toán.</summary>
    private async Task<Guid> QuantityConfirmedAsync()
    {
        var a = await AwardAsync();
        await Run(s => s.ProposeHandoverAsync(ownerB, depotB, a.Id, new()
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = 0,
            Lines = a.Items.Select(x => new LiquidationHandoverLineInput(x.Id, x.Unit == "kg" ? 95 : 2)).ToList()
        }));
        await Run(s => s.DecideHandoverAsync(seller, a.Id, new(1, true, null)));
        return a.Id;
    }

    private Task<LiquidationV2AgreementDto> ReportPayment(Guid id) => Run(s => s.BuyerActionAsync(ownerB, depotB, id, "REPORT_PAYMENT", "CK Vietcombank 12/11"));

    private sealed class NoticeSink(bool fail = false) : IEmailService
    {
        public readonly System.Collections.Concurrent.ConcurrentBag<(string To, string Subject)> Sent = [];
        public Task SendPasswordResetOtpAsync(string toEmail, string otpCode, string? recipientName = null) => Task.CompletedTask;
        public Task SendAuctionTermsAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> terms) => Task.CompletedTask;
        public Task SendNoticeAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> details)
        {
            Sent.Add((toEmail, subject));
            return fail ? throw new InvalidOperationException("SMTP lỗi") : Task.CompletedTask;
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
    }

    [PostgresEsignFact]
    public async Task Signing_emails_the_other_side_after_each_signature_and_both_sides_when_completed_and_a_mail_failure_never_breaks_signing()
    {
        var id = await QuantityConfirmedAsync();
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        var sink = new NoticeSink(fail: true);
        async Task<LiquidationEsignStatusDto> Refresh(LiquidationEsignActor actor)
        {
            await using var db = Open();
            return await new LiquidationEsignService(db, client, Scope(db), new ConfigurationBuilder().Build(), NullLogger<LiquidationEsignService>.Instance, sink).RefreshAsync(actor, id, default);
        }
        string Email(Guid userId) { using var db = Open(); return db.Users.AsNoTracking().Single(u => u.Id == userId).Email; }

        client.Reply = State("sent", true, false);
        Assert.Equal("SELLER_SIGNED", (await Refresh(SellerActor)).State);
        await WaitForAsync(() => sink.Sent.Count >= 1);
        Assert.Single(sink.Sent);
        Assert.Equal(Email(ownerB), sink.Sent.Single().To); // Seller ký → báo chủ kho

        client.Reply = State("completed", true, true);
        Assert.Equal("COMPLETED", (await Refresh(BuyerActor)).State);
        await WaitForAsync(() => sink.Sent.Count >= 3);
        Assert.Equal(3, sink.Sent.Count); // 1 thư Seller đã ký + 2 thư hoàn tất (người ký cuối không nhận thêm thư "đã ký")
        Assert.Contains(sink.Sent, m => m.To == Email(seller));
        Assert.Contains(sink.Sent, m => m.To == Email(ownerB));

        await Refresh(SellerActor); // đọc lại không gửi thêm thư
        await Task.Delay(300);
        Assert.Equal(3, sink.Sent.Count);
    }

    [PostgresEsignFact]
    public async Task Payment_proof_url_is_stored_and_shown_and_a_non_http_link_is_rejected()
    {
        var id = await QuantityConfirmedAsync();
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        client.Reply = State("completed", true, true);
        await Sign(s => s.RefreshAsync(BuyerActor, id, default));
        await Assert.ThrowsAsync<ArgumentException>(() => Run(s => s.BuyerActionAsync(ownerB, depotB, id, "REPORT_PAYMENT", "CK 1", "javascript:alert(1)")));
        var dto = await Run(s => s.BuyerActionAsync(ownerB, depotB, id, "REPORT_PAYMENT", "CK 1", "https://example.invalid/proof.png"));
        Assert.Equal("https://example.invalid/proof.png", dto.PaymentProofUrl);
        Assert.Equal("https://example.invalid/proof.png", (await Run(s => s.AgreementAsync(ownerB, depotB, id))).PaymentProofUrl);
    }

    [PostgresEsignFact]
    public async Task Without_docusign_configured_the_flow_is_unchanged_and_signing_is_not_offered()
    {
        client.Configured = false;
        var id = await QuantityConfirmedAsync();
        var status = await Sign(s => s.GetStatusAsync(BuyerActor, id, default));
        Assert.False(status.Configured); Assert.True(status.LegacyAllowed); Assert.False(status.Required); Assert.False(status.CanSign);
        var dto = await Run(s => s.AgreementAsync(ownerB, depotB, id));
        Assert.Equal("REPORT_PAYMENT", dto.NextAction); Assert.False(dto.EsignRequired);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default)));
        var paid = await ReportPayment(id);
        Assert.Equal("WAITING_SELLER_CONFIRM", paid.Stage);
        Assert.Equal(0, client.Created);
    }

    [PostgresEsignFact]
    public async Task Report_payment_is_blocked_on_the_server_until_both_sides_signed_then_signatures_are_recorded_once()
    {
        var id = await QuantityConfirmedAsync();
        var dto = await Run(s => s.AgreementAsync(ownerB, depotB, id));
        Assert.True(dto.EsignRequired); Assert.Equal("SIGN_CONTRACT", dto.NextAction);
        await Assert.ThrowsAsync<DepotConflictException>(() => ReportPayment(id));

        var url = await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        Assert.StartsWith("https://example.invalid/sign/", url.Url);
        Assert.Equal(1, client.Created);
        var text = PdfText.Extract(client.LastPdf);
        Assert.Contains("HỢP ĐỒNG MUA BÁN HẠNG MỤC TÀI SẢN THANH LÝ", text);
        Assert.Contains("95 kg", text); Assert.Contains("3.200/kg", text); Assert.Contains("304.000", text); // 95 kg × 3.200 (số cân đã chốt, không phải 100 kg đã đăng)
        Assert.Contains("Tivi CRT cũ", text); Assert.Contains("414.000 đồng", text); Assert.Contains("Bốn trăm mười bốn nghìn đồng", text);
        Assert.Contains("Nguyễn Thị Lan", text); Assert.Contains("Kho Phế Liệu B", text); Assert.Contains("Ngô Sỹ Giá", text);
        Assert.DoesNotContain("tiền đặt cọc", text);

        client.Reply = State("sent", true, false);
        var half = await Sign(s => s.RefreshAsync(SellerActor, id, default));
        Assert.Equal("SELLER_SIGNED", half.State); Assert.True(half.SellerSigned); Assert.False(half.BuyerSigned); Assert.True(half.Required);
        await Assert.ThrowsAsync<DepotConflictException>(() => ReportPayment(id)); // một bên ký chưa đủ
        var buyerView = await Run(s => s.AgreementAsync(ownerB, depotB, id));
        Assert.Equal("SIGN_CONTRACT", buyerView.NextAction); Assert.Equal("SELLER_SIGNED", buyerView.EsignStatus);

        client.Reply = State("completed", true, true);
        var done = await Sign(s => s.RefreshAsync(BuyerActor, id, default));
        Assert.Equal("COMPLETED", done.State); Assert.True(done.MySideSigned); Assert.False(done.Required);
        DateTime? sellerAt;
        int notices;
        await using (var check = Open())
        {
            var a = await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id);
            sellerAt = a.SellerSignedAt; Assert.NotNull(a.BuyerSignedAt); Assert.NotNull(a.EsignCompletedAt);
            notices = await check.Notifications.CountAsync();
        }
        // Đọc lại lần nữa không ghi đè mốc ký và không tạo thêm thông báo.
        await Sign(s => s.RefreshAsync(SellerActor, id, default));
        await using (var check = Open())
        {
            Assert.Equal(sellerAt, (await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id)).SellerSignedAt);
            Assert.Equal(notices, await check.Notifications.CountAsync());
        }
        Assert.Equal("REPORT_PAYMENT", (await Run(s => s.AgreementAsync(ownerB, depotB, id))).NextAction);
        Assert.Equal("WAITING_SELLER_CONFIRM", (await ReportPayment(id)).Stage);
        var pdf = await Sign(s => s.DownloadAsync(BuyerActor, id, default));
        Assert.StartsWith("HDTL-", pdf.FileName); Assert.True(pdf.Content.Length > 0);
        Assert.Equal(1, client.Created);
    }

    [PostgresEsignFact]
    public async Task Contract_is_not_issued_before_the_seller_confirms_weighed_quantities_but_posted_quantity_lots_sign_right_after_award()
    {
        var measured = await AwardAsync();
        var status = await Sign(s => s.GetStatusAsync(SellerActor, measured.Id, default));
        Assert.False(status.CanSign); Assert.Contains("số cân", status.BlockedReason);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(SellerActor, measured.Id, default)));
        Assert.Equal(0, client.Created);

        var posted = await AwardAsync(measured: false);
        Assert.True((await Sign(s => s.GetStatusAsync(BuyerActor, posted.Id, default))).CanSign);
        Assert.Equal("SIGN_CONTRACT", (await Run(s => s.AgreementAsync(ownerB, depotB, posted.Id))).NextAction);
        await Sign(s => s.CreateSigningUrlAsync(BuyerActor, posted.Id, default));
        Assert.Equal(1, client.Created);
        Assert.Contains("100 kg", PdfText.Extract(client.LastPdf)); // phiên cũ ghi lượng đã đăng
    }

    [PostgresEsignFact]
    public async Task Only_the_owning_seller_and_the_winning_depot_owner_with_an_active_account_can_read_or_sign()
    {
        var id = await QuantityConfirmedAsync();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.GetStatusAsync(new(otherSeller, true, null), id, default)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.CreateSigningUrlAsync(new(otherSeller, true, null), id, default)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.GetStatusAsync(new(ownerA, false, depotA), id, default))); // kho thua
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.GetStatusAsync(new(ownerB, false, depotA), id, default))); // kho không thuộc mình
        await Assert.ThrowsAsync<ArgumentException>(() => Sign(s => s.GetStatusAsync(new(ownerB, false, null), id, default)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.GetStatusAsync(SellerActor, Guid.NewGuid(), default)));
        // Chủ kho không giả làm Seller được bằng cờ: vẫn phải là tài khoản Seller hoạt động.
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.GetStatusAsync(new(ownerB, true, null), id, default)));

        await using (var edit = Open()) { (await edit.Users.SingleAsync(x => x.Id == ownerB)).IsActive = false; await edit.SaveChangesAsync(); }
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.GetStatusAsync(BuyerActor, id, default)));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.CreateSigningUrlAsync(BuyerActor, id, default)));
        // Bên còn lại cũng không phát hành được hợp đồng khi người ký kia đã bị khóa.
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default)));
        await using (var edit = Open()) { (await edit.Users.SingleAsync(x => x.Id == seller)).IsActive = false; await edit.SaveChangesAsync(); }
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.DownloadAsync(SellerActor, id, default)));
        Assert.Equal(0, client.Created);
    }

    [PostgresEsignFact]
    public async Task Repeated_sign_requests_reuse_one_envelope_and_a_signed_side_cannot_sign_again()
    {
        var id = await QuantityConfirmedAsync();
        var first = await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        var second = await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        var buyer = await Sign(s => s.CreateSigningUrlAsync(BuyerActor, id, default));
        Assert.Equal(first.Url, second.Url); Assert.Equal(first.Url, buyer.Url);
        Assert.Equal(1, client.Created); Assert.Empty(client.Voided);
        client.Reply = State("sent", true, false);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default)));
        await Sign(s => s.CreateSigningUrlAsync(BuyerActor, id, default));
        Assert.Equal(1, client.Created);
    }

    [PostgresEsignFact]
    public async Task Decline_clears_signatures_keeps_payment_blocked_and_the_next_attempt_uses_a_new_envelope()
    {
        var id = await QuantityConfirmedAsync();
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        client.Reply = State("sent", true, false);
        await Sign(s => s.RefreshAsync(SellerActor, id, default));
        client.Reply = State("declined", true, false);
        var status = await Sign(s => s.RefreshAsync(BuyerActor, id, default));
        Assert.Equal("DECLINED", status.State); Assert.False(status.SellerSigned); Assert.True(status.Required);
        await using (var check = Open()) Assert.Null((await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id)).SellerSignedAt);
        await Assert.ThrowsAsync<DepotConflictException>(() => ReportPayment(id));
        client.Reply = State("sent", false, false);
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        Assert.Equal(2, client.Created);
        Assert.Empty(client.Voided); // envelope đã bị từ chối không cần hủy thêm
    }

    [PostgresEsignFact]
    public async Task Voided_envelope_is_replaced_and_both_sides_sign_again()
    {
        var id = await QuantityConfirmedAsync();
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        client.Reply = State("sent", true, false);
        await Sign(s => s.RefreshAsync(SellerActor, id, default));
        client.Reply = State("voided", true, false);
        Assert.Equal("VOIDED", (await Sign(s => s.RefreshAsync(SellerActor, id, default))).State);
        await Assert.ThrowsAsync<DepotConflictException>(() => ReportPayment(id));
        client.Reply = State("sent", false, false);
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        Assert.Equal(2, client.Created);
        await using var check = Open();
        var a = await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Null(a.SellerSignedAt); Assert.Null(a.BuyerSignedAt); Assert.Equal("SENT", a.EsignStatus); Assert.Equal(client.LastEnvelope, a.EsignEnvelopeId);
    }

    [PostgresEsignFact]
    public async Task Concurrent_first_sign_requests_store_exactly_one_envelope_and_void_the_duplicate()
    {
        var id = await QuantityConfirmedAsync();
        client.Barrier = 2; // hai lượt cùng gọi DocuSign trước khi lượt nào kịp lưu
        var results = await Task.WhenAll(
            Task.Run(() => Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default))),
            Task.Run(() => Sign(s => s.CreateSigningUrlAsync(BuyerActor, id, default))));
        Assert.Equal(2, client.Created);
        var duplicate = Assert.Single(client.Voided);
        await using var check = Open();
        var stored = (await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id)).EsignEnvelopeId;
        Assert.NotNull(stored); Assert.NotEqual(duplicate, stored);
        Assert.All(results, r => Assert.EndsWith(stored!, r.Url)); // cả hai bên ký trên cùng một envelope
    }

    [PostgresEsignFact]
    public async Task Changed_contract_content_reissues_an_unsigned_envelope_and_old_results_are_rejected_but_a_completed_one_is_never_touched()
    {
        var id = await QuantityConfirmedAsync();
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        var old = client.LastEnvelope;
        string oldHash;
        await using (var edit = Open())
        {
            var a = await edit.LiquidationAgreements.Include(x => x.Lot).SingleAsync(x => x.Id == id);
            oldHash = a.EsignTermsHash!;
            a.Lot.CollectionTerms = "Điều kiện thu gom đã đổi sau khi gửi ký."; await edit.SaveChangesAsync();
        }
        client.Reply = State("sent", true, false);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.RefreshAsync(SellerActor, id, default))); // kết quả của bản cũ
        await using (var check = Open()) Assert.Null((await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id)).SellerSignedAt);
        client.Reply = State("sent", false, false); // envelope mới chưa ai ký
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        Assert.Equal(2, client.Created); Assert.Equal([old], client.Voided);
        await using (var check = Open())
        {
            var a = await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id);
            Assert.NotEqual(oldHash, a.EsignTermsHash); Assert.Equal(client.LastEnvelope, a.EsignEnvelopeId); Assert.Null(a.SellerSignedAt);
        }
        Assert.Contains("Điều kiện thu gom đã đổi", PdfText.Extract(client.LastPdf));

        client.Reply = State("completed", true, true);
        await Sign(s => s.RefreshAsync(SellerActor, id, default));
        var done = client.LastEnvelope;
        await using (var edit = Open()) { var a = await edit.LiquidationAgreements.Include(x => x.Lot).SingleAsync(x => x.Id == id); a.Lot.CollectionTerms = "Đổi lần nữa sau khi đã ký xong."; await edit.SaveChangesAsync(); }
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default)));
        Assert.Equal("COMPLETED", (await Sign(s => s.RefreshAsync(BuyerActor, id, default))).State);
        Assert.Equal(2, client.Created); Assert.Single(client.Voided);
        await using var final = Open();
        var kept = await final.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal(done, kept.EsignEnvelopeId); Assert.Equal("COMPLETED", kept.EsignStatus);
    }

    [PostgresEsignFact]
    public async Task Webhook_with_a_known_envelope_syncs_signatures_and_unknown_ids_are_ignored()
    {
        var id = await QuantityConfirmedAsync();
        await Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default));
        client.Reply = State("completed", true, true);
        await Sign(async s => { await s.HandleWebhookAsync("{\"envelopeId\":\"" + Guid.NewGuid() + "\"}", default); return 0; });
        await using (var check = Open()) Assert.Null((await check.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id)).SellerSignedAt);
        await Sign(async s => { await s.HandleWebhookAsync("{\"envelopeId\":\"" + client.LastEnvelope + "\"}", default); return 0; });
        await using var final = Open();
        var a = await final.LiquidationAgreements.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.NotNull(a.SellerSignedAt); Assert.NotNull(a.BuyerSignedAt); Assert.Equal("COMPLETED", a.EsignStatus);
    }

    [PostgresEsignFact]
    public async Task Agreements_already_paid_before_docusign_was_enabled_are_not_pulled_back()
    {
        client.Configured = false;
        var id = await QuantityConfirmedAsync();
        await ReportPayment(id);
        client.Configured = true;
        var status = await Sign(s => s.GetStatusAsync(SellerActor, id, default));
        Assert.True(status.LegacyAllowed); Assert.False(status.Required); Assert.False(status.CanSign);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(SellerActor, id, default)));
        Assert.Equal("WAITING_HANDOVER", (await Run(s => s.SellerActionAsync(seller, id, "CONFIRM_PAYMENT"))).Stage);
        Assert.Equal(0, client.Created);
    }

    private sealed class FakeDocuSign : IDocuSignClient
    {
        private int arrived;
        private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Configured { get; set; } = true;
        public bool IsConfigured => Configured;
        public int Barrier { get; set; }
        public int Created => created;
        private int created;
        public byte[] LastPdf { get; private set; } = [];
        public string LastEnvelope { get; private set; } = "";
        public List<string> Voided { get; } = [];
        public EnvelopeState Reply { get; set; } = new("sent", null, []);
        public async Task<string> CreateEnvelopeFromPdfAsync(string subject, string documentName, byte[] pdf, IReadOnlyList<EnvelopeSigner> signers, CancellationToken ct)
        {
            Interlocked.Increment(ref created);
            var id = Guid.NewGuid().ToString();
            lock (Voided) { LastPdf = pdf; LastEnvelope = id; }
            if (Barrier > 1)
            {
                if (Interlocked.Increment(ref arrived) >= Barrier) gate.TrySetResult();
                await gate.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            }
            return id;
        }
        public Task VoidEnvelopeAsync(string envelopeId, string reason, CancellationToken ct) { lock (Voided) Voided.Add(envelopeId); return Task.CompletedTask; }
        public Task<string> CreateSigningUrlAsync(string envelopeId, EnvelopeSigner signer, string returnUrl, CancellationToken ct) => Task.FromResult("https://example.invalid/sign/" + envelopeId);
        public Task<EnvelopeState> GetEnvelopeAsync(string envelopeId, CancellationToken ct) => Task.FromResult(Reply);
        public Task<byte[]> DownloadCombinedAsync(string envelopeId, CancellationToken ct) => Task.FromResult("%PDF-TEST"u8.ToArray());
    }
}

public sealed class PostgresEsignFactAttribute : FactAttribute
{
    public PostgresEsignFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RETRACK_TEST_POSTGRES")))
            Skip = "Cần PostgreSQL test riêng để kiểm tra ký điện tử hợp đồng thanh lý.";
    }
}
