using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Retrack.API.Data;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories;
using Retrack.API.Services.Depot;
using Retrack.API.Services.ESign;
using Retrack.API.Services.Factory;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>
/// Ký DocuSign hợp đồng hợp tác Nhà máy – Vựa trên PostgreSQL thật (schema tạm trong Retrack_TV2_test, tự xóa sau test), DocuSign giả lập.
/// Cùng bộ tình huống với hợp đồng thanh lý V2: chưa cấu hình thì luồng cũ không đổi; đã cấu hình thì chặn "Ký chấp thuận" tới khi COMPLETED;
/// quyền theo user + kho; ký lặp; từ chối/hủy; race tạo envelope; đổi nội dung thì phát hành lại; webhook; hợp đồng cũ (legacy).
/// </summary>
public sealed class PartnershipEsignPostgresTests : IAsyncLifetime
{
    private readonly string schema = "fac_esign_" + Guid.NewGuid().ToString("N");
    private NpgsqlConnection admin = null!;
    private string connection = null!;
    private readonly Guid factoryOwner = Guid.NewGuid(), otherFactoryOwner = Guid.NewGuid(), ownerA = Guid.NewGuid(), ownerB = Guid.NewGuid();
    private readonly Guid factoryId = Guid.NewGuid(), depotA = Guid.NewGuid(), depotB = Guid.NewGuid(), partnerId = Guid.NewGuid();
    private readonly FakeDocuSign client = new();
    private const string Terms = "Vựa cung cấp phế liệu nhựa PET, HDPE đã phân loại, đạt chuẩn chất lượng của nhà máy.\n\nNhà máy nghiệm thu theo kết quả cân và KCS; thanh toán bằng chuyển khoản trong vòng 7 ngày.";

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
            new User { Id = factoryOwner, Role = "FACTORY", Email = Guid.NewGuid() + "@test.invalid", FullName = "Trần Quốc Đạt", Phone = "0900000010" },
            new User { Id = otherFactoryOwner, Role = "FACTORY", Email = Guid.NewGuid() + "@test.invalid", FullName = "Nhà máy khác", Phone = "0900000011" },
            new User { Id = ownerA, Role = "DEPOT_OWNER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Chủ kho A", Phone = "0900000002" },
            new User { Id = ownerB, Role = "DEPOT_OWNER", Email = Guid.NewGuid() + "@test.invalid", FullName = "Ngô Sỹ Giá", Phone = "0900000003" });
        db.Factories.AddRange(
            new Factory { Id = factoryId, OwnerId = factoryOwner, Name = "Nhà máy Tái chế Hòa Khánh", Address = "Lô 5, KCN Hòa Khánh, Liên Chiểu, Đà Nẵng", TaxCode = "0400111222", VerificationStatus = "APPROVED" },
            new Factory { OwnerId = otherFactoryOwner, Name = "Nhà máy khác", Address = "Huế" });
        db.Depots.AddRange(new Depot { Id = depotA, OwnerId = ownerA, Name = "Kho A", Address = "1 Đường A", VerificationStatus = "APPROVED" },
            new Depot { Id = depotB, OwnerId = ownerB, Name = "Kho Phế Liệu Ngô Sỹ Giá", Address = "45 Trần Cao Vân, Thanh Khê, Đà Nẵng", VerificationStatus = "APPROVED" });
        db.FactoryDepotPartnerships.Add(new FactoryDepotPartnership { Id = partnerId, FactoryId = factoryId, DepotId = depotB, Status = "PENDING" });
        var batch = new InventoryBatch { DepotId = depotB, TargetFactoryId = factoryId, MaterialType = "PET", DeclaredWeightKg = 10, Status = "VERIFIED" };
        batch.QualityCheck = new() { Batch = batch, FactoryId = factoryId, ActualWeightKg = 10, IsAccepted = true, Grade = "A" };
        db.InventoryBatches.Add(batch);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (admin == null) return;
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin); await drop.ExecuteNonQueryAsync(); await admin.DisposeAsync();
    }

    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
    private static DepotService Scope(AppDbContext db) => new(new DepotOwnerRepository(db), new DepotPaymentReadRepository(db));
    private ContractEsignService Esign(AppDbContext db) => new(db, client, Scope(db), new ConfigurationBuilder().Build(), NullLogger<ContractEsignService>.Instance);
    private async Task<T> Sign<T>(Func<ContractEsignService, Task<T>> action) { await using var db = Open(); return await action(Esign(db)); }
    private ContractEsignActor FactoryActor => new(factoryOwner, true);
    private ContractEsignActor DepotActor => new(ownerB, false, depotB);
    private static EnvelopeState State(string status, bool factoryDone, bool depotDone) => new(status, status == "completed" ? DateTime.UtcNow : null,
        [new("1", factoryDone ? "completed" : "sent", factoryDone ? DateTime.UtcNow : null, null), new("2", depotDone ? "completed" : "sent", depotDone ? DateTime.UtcNow : null, null)]);

    private async Task<string> ProposeAsync(string terms = Terms, bool confirmed = true)
    {
        await using var db = Open();
        var result = await new FactoryPartnerService(db, docusign: client).ProposeContractAsync(factoryOwner, depotB,
            new() { Terms = terms, ValidMonths = 12, ConfirmElectronicSignature = confirmed }, default);
        return result.Outcome.ToString();
    }

    private async Task<DepotPartnershipStatusDto> Decide(string decision)
    {
        await using var db = Open();
        var service = new DepotPartnershipService(Scope(db), new DepotPartnershipRepository(db), new DepotUnitOfWork(db), client);
        return await service.DecideContractAsync(ownerB, depotB, factoryId, new(decision, decision == "ACCEPT"), default);
    }

    private async Task<FactoryDepotPartnership> Saved() { await using var db = Open(); return await db.FactoryDepotPartnerships.AsNoTracking().SingleAsync(x => x.Id == partnerId); }

    [PostgresEsignFact]
    public async Task Without_docusign_configured_the_flow_is_unchanged_and_signing_is_not_offered()
    {
        client.Configured = false;
        Assert.Equal("Invalid", await ProposeAsync(confirmed: false));
        Assert.Equal("Success", await ProposeAsync());
        Assert.NotNull((await Saved()).FactorySignedAt); // xác nhận bằng ô đánh dấu như trước
        var status = await Sign(s => s.GetStatusAsync(DepotActor, partnerId, default));
        Assert.False(status.Configured); Assert.True(status.LegacyAllowed); Assert.False(status.Required); Assert.False(status.CanSign);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default)));
        Assert.Equal("ACTIVE", (await Decide("ACCEPT")).ContractStatus);
        Assert.Equal(0, client.Created);
    }

    [PostgresEsignFact]
    public async Task Accept_is_blocked_on_the_server_until_both_sides_signed_then_signatures_are_recorded_once()
    {
        Assert.Equal("Success", await ProposeAsync(confirmed: false));
        var proposed = await Saved();
        Assert.Null(proposed.FactorySignedAt); Assert.Equal("PENDING_DEPOT", proposed.ContractStatus);
        var before = await Sign(s => s.GetStatusAsync(DepotActor, partnerId, default));
        Assert.True(before.Required); Assert.True(before.CanSign); Assert.False(before.LegacyAllowed); Assert.Equal("NOT_STARTED", before.State);
        await Assert.ThrowsAsync<DepotConflictException>(() => Decide("ACCEPT"));

        var url = await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        Assert.StartsWith("https://example.invalid/sign/", url.Url);
        Assert.Equal(1, client.Created);
        var text = PdfText.Extract(client.LastPdf);
        foreach (var expected in new[] { "HỢP ĐỒNG HỢP TÁC THU MUA NGUYÊN LIỆU TÁI CHẾ", "Nhà máy Tái chế Hòa Khánh", "Trần Quốc Đạt", "Kho Phế Liệu Ngô Sỹ Giá",
                     "Ngô Sỹ Giá", "Điều 1", "Điều 2", "Điều 3. Hiệu lực và hình thức hợp đồng", "thanh toán bằng chuyển khoản trong vòng 7 ngày", "0400111222" })
            Assert.Contains(expected, text);
        Assert.DoesNotContain('?', text);
        Assert.Equal(1, Regex.Matches(text, "/ksf/").Count); Assert.Equal(1, Regex.Matches(text, "/ksd/").Count);

        client.Reply = State("sent", true, false);
        var half = await Sign(s => s.RefreshAsync(FactoryActor, partnerId, default));
        Assert.Equal("FACTORY_SIGNED", half.State); Assert.True(half.FactorySigned); Assert.False(half.DepotSigned); Assert.True(half.Required);
        Assert.Equal("PENDING_DEPOT", half.ContractStatus);
        await Assert.ThrowsAsync<DepotConflictException>(() => Decide("ACCEPT")); // một bên ký chưa đủ
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default))); // đã ký rồi

        client.Reply = State("completed", true, true);
        var done = await Sign(s => s.RefreshAsync(DepotActor, partnerId, default));
        Assert.Equal("COMPLETED", done.State); Assert.True(done.MySideSigned); Assert.False(done.Required); Assert.Equal("ACTIVE", done.ContractStatus);
        var active = await Saved();
        Assert.Equal("APPROVED", active.Status); Assert.NotNull(active.FactorySignedAt); Assert.NotNull(active.DepotSignedAt);
        Assert.Equal(active.EsignCompletedAt, active.ContractEffectiveAt);
        int notices;
        await using (var check = Open()) notices = await check.Notifications.CountAsync();
        // Đọc lại lần nữa không ghi đè mốc ký và không tạo thêm thông báo.
        await Sign(s => s.RefreshAsync(FactoryActor, partnerId, default));
        Assert.Equal(active.FactorySignedAt, (await Saved()).FactorySignedAt);
        await using (var check = Open()) Assert.Equal(notices, await check.Notifications.CountAsync());
        var pdf = await Sign(s => s.DownloadAsync(DepotActor, partnerId, default));
        Assert.StartsWith(active.ContractCode!, pdf.FileName); Assert.True(pdf.Content.Length > 0);
        Assert.Equal(1, client.Created);
    }

    [PostgresEsignFact]
    public async Task Only_the_factory_owner_and_the_depot_owner_with_an_active_account_can_read_or_sign()
    {
        await ProposeAsync();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.GetStatusAsync(new(otherFactoryOwner, true), partnerId, default)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.CreateSigningUrlAsync(new(otherFactoryOwner, true), partnerId, default)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.GetStatusAsync(new(ownerA, false), partnerId, default))); // kho khác
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.GetStatusAsync(new(ownerA, false, depotB), partnerId, default))); // kho không thuộc mình
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.GetStatusAsync(new(ownerB, false, Guid.Empty), Guid.NewGuid(), default)));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.GetStatusAsync(new(ownerB, false, depotA), partnerId, default)));
        // Chủ kho không giả làm nhà máy bằng cờ: vẫn phải là tài khoản FACTORY hoạt động; nhà máy không giả làm chủ kho được.
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.GetStatusAsync(new(ownerB, true), partnerId, default)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sign(s => s.GetStatusAsync(new(factoryOwner, false), partnerId, default)));

        await using (var edit = Open()) { (await edit.Users.SingleAsync(x => x.Id == ownerB)).IsActive = false; await edit.SaveChangesAsync(); }
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.GetStatusAsync(DepotActor, partnerId, default)));
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.CreateSigningUrlAsync(new(ownerB, false), partnerId, default)));
        // Bên còn lại cũng không phát hành được hợp đồng khi người ký kia đã bị khóa.
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default)));
        await using (var edit = Open()) { (await edit.Users.SingleAsync(x => x.Id == factoryOwner)).IsActive = false; await edit.SaveChangesAsync(); }
        await Assert.ThrowsAsync<DepotForbiddenException>(() => Sign(s => s.DownloadAsync(FactoryActor, partnerId, default)));
        Assert.Equal(0, client.Created);
    }

    [PostgresEsignFact]
    public async Task Repeated_sign_requests_reuse_one_envelope_and_a_signed_side_cannot_sign_again()
    {
        await ProposeAsync();
        var first = await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        var second = await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        var depot = await Sign(s => s.CreateSigningUrlAsync(DepotActor, partnerId, default));
        Assert.Equal(first.Url, second.Url); Assert.Equal(first.Url, depot.Url);
        Assert.Equal(1, client.Created); Assert.Empty(client.Voided);
        client.Reply = State("sent", false, true);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(DepotActor, partnerId, default)));
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        Assert.Equal(1, client.Created);
        Assert.NotNull((await Saved()).DepotSignedAt);
    }

    [PostgresEsignFact]
    public async Task Decline_clears_signatures_keeps_the_proposal_pending_and_the_next_attempt_uses_a_new_envelope()
    {
        await ProposeAsync();
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        client.Reply = State("sent", true, false);
        await Sign(s => s.RefreshAsync(FactoryActor, partnerId, default));
        client.Reply = State("declined", true, false);
        var status = await Sign(s => s.RefreshAsync(DepotActor, partnerId, default));
        Assert.Equal("DECLINED", status.State); Assert.False(status.FactorySigned); Assert.True(status.Required); Assert.True(status.CanSign);
        var saved = await Saved();
        Assert.Null(saved.FactorySignedAt); Assert.Equal("PENDING_DEPOT", saved.ContractStatus); Assert.Equal("PENDING", saved.Status);
        int notices;
        await using (var check = Open()) notices = await check.Notifications.CountAsync(n => n.Title == "Hợp đồng hợp tác bị từ chối ký");
        Assert.Equal(2, notices);
        await Sign(s => s.RefreshAsync(DepotActor, partnerId, default)); // đọc lại không báo lần nữa
        await using (var check = Open()) Assert.Equal(2, await check.Notifications.CountAsync(n => n.Title == "Hợp đồng hợp tác bị từ chối ký"));
        await Assert.ThrowsAsync<DepotConflictException>(() => Decide("ACCEPT"));
        client.Reply = State("sent", false, false);
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        Assert.Equal(2, client.Created);
        Assert.Empty(client.Voided); // envelope đã bị từ chối không cần hủy thêm
    }

    [PostgresEsignFact]
    public async Task Voided_envelope_is_replaced_and_both_sides_sign_again()
    {
        await ProposeAsync();
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        client.Reply = State("sent", true, false);
        await Sign(s => s.RefreshAsync(FactoryActor, partnerId, default));
        client.Reply = State("voided", true, false);
        Assert.Equal("VOIDED", (await Sign(s => s.RefreshAsync(FactoryActor, partnerId, default))).State);
        await Assert.ThrowsAsync<DepotConflictException>(() => Decide("ACCEPT"));
        client.Reply = State("sent", false, false);
        await Sign(s => s.CreateSigningUrlAsync(DepotActor, partnerId, default));
        Assert.Equal(2, client.Created);
        var p = await Saved();
        Assert.Null(p.FactorySignedAt); Assert.Null(p.DepotSignedAt); Assert.Equal("SENT", p.EsignStatus); Assert.Equal(client.LastEnvelope, p.EsignEnvelopeId);
    }

    [PostgresEsignFact]
    public async Task Concurrent_first_sign_requests_store_exactly_one_envelope_and_void_the_duplicate()
    {
        await ProposeAsync();
        client.Barrier = 2; // hai lượt cùng gọi DocuSign trước khi lượt nào kịp lưu
        var results = await Task.WhenAll(
            Task.Run(() => Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default))),
            Task.Run(() => Sign(s => s.CreateSigningUrlAsync(DepotActor, partnerId, default))));
        Assert.Equal(2, client.Created);
        var duplicate = Assert.Single(client.Voided);
        var stored = (await Saved()).EsignEnvelopeId;
        Assert.NotNull(stored); Assert.NotEqual(duplicate, stored);
        Assert.All(results, r => Assert.EndsWith(stored!, r.Url)); // cả hai bên ký trên cùng một envelope
    }

    [PostgresEsignFact]
    public async Task Changed_contract_content_reissues_an_unsigned_envelope_and_old_results_are_rejected_but_a_completed_one_is_never_touched()
    {
        await ProposeAsync();
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        var old = client.LastEnvelope;
        // Nội dung đổi ngoài luồng (ví dụ dữ liệu sửa tay): kết quả ký của bản cũ bị từ chối, không ghi chữ ký.
        await using (var edit = Open()) { var p = await edit.FactoryDepotPartnerships.SingleAsync(x => x.Id == partnerId); p.ContractExpiresAt = p.ContractExpiresAt!.Value.AddDays(1); await edit.SaveChangesAsync(); }
        client.Reply = State("sent", true, false);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.RefreshAsync(FactoryActor, partnerId, default)));
        Assert.Null((await Saved()).FactorySignedAt);
        client.Reply = State("sent", false, false);
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        Assert.Equal(2, client.Created); Assert.Equal([old], client.Voided);

        // Nhà máy sửa điều khoản và gửi lại: envelope đang mở bị hủy, lần ký sau dùng envelope mới với nội dung mới.
        var second = client.LastEnvelope;
        Assert.Equal("Success", await ProposeAsync(Terms + "\n\nBổ sung: vựa giao hàng tại cổng nhà máy trong giờ hành chính."));
        Assert.Equal([old, second], client.Voided);
        var renewed = await Saved();
        Assert.Null(renewed.EsignEnvelopeId); Assert.Equal(2, renewed.ContractVersion);
        await Sign(s => s.CreateSigningUrlAsync(DepotActor, partnerId, default));
        Assert.Equal(3, client.Created);
        Assert.Contains("giao hàng tại cổng nhà máy", PdfText.Extract(client.LastPdf));

        client.Reply = State("completed", true, true);
        await Sign(s => s.RefreshAsync(DepotActor, partnerId, default));
        var done = client.LastEnvelope;
        Assert.NotEqual("Success", await ProposeAsync(Terms + "\n\nĐổi lần nữa sau khi đã ký xong.")); // hợp đồng đang hiệu lực không bị ghi đè
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default)));
        Assert.Equal("COMPLETED", (await Sign(s => s.RefreshAsync(FactoryActor, partnerId, default))).State);
        Assert.Equal(3, client.Created); Assert.Equal(2, client.Voided.Count);
        var kept = await Saved();
        Assert.Equal(done, kept.EsignEnvelopeId); Assert.Equal("COMPLETED", kept.EsignStatus); Assert.Equal("ACTIVE", kept.ContractStatus);
    }

    [PostgresEsignFact]
    public async Task Webhook_with_a_known_envelope_activates_the_contract_and_unknown_ids_are_ignored()
    {
        await ProposeAsync();
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        client.Reply = State("completed", true, true);
        await Sign(async s => { await s.HandleWebhookAsync("{\"envelopeId\":\"" + Guid.NewGuid() + "\"}", default); return 0; });
        Assert.Equal("PENDING_DEPOT", (await Saved()).ContractStatus);
        await Sign(async s => { await s.HandleWebhookAsync("{\"envelopeId\":\"" + client.LastEnvelope + "\"}", default); return 0; });
        var p = await Saved();
        Assert.NotNull(p.FactorySignedAt); Assert.NotNull(p.DepotSignedAt); Assert.Equal("COMPLETED", p.EsignStatus); Assert.Equal("ACTIVE", p.ContractStatus);
    }

    [PostgresEsignFact]
    public async Task Contracts_accepted_before_docusign_was_enabled_are_not_pulled_back_but_pending_ones_must_be_signed()
    {
        client.Configured = false;
        await ProposeAsync();
        Assert.NotNull((await Saved()).FactorySignedAt);
        // Đề nghị gửi trước khi bật DocuSign rồi mới bật: phải ký trên DocuSign, xác nhận bằng ô đánh dấu cũ bị xóa khi phát hành envelope.
        client.Configured = true;
        var pending = await Sign(s => s.GetStatusAsync(DepotActor, partnerId, default));
        Assert.False(pending.LegacyAllowed); Assert.True(pending.Required); Assert.True(pending.CanSign); Assert.False(pending.FactorySigned);
        await Assert.ThrowsAsync<DepotConflictException>(() => Decide("ACCEPT"));
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        Assert.Null((await Saved()).FactorySignedAt);

        // Hợp đồng đã chấp thuận trước khi bật DocuSign: giữ nguyên hiệu lực, không bắt ký lại.
        await using (var edit = Open())
        {
            var p = await edit.FactoryDepotPartnerships.SingleAsync(x => x.Id == partnerId);
            p.EsignEnvelopeId = null; p.EsignStatus = null; p.EsignTermsHash = null; p.ContractStatus = "ACTIVE"; p.Status = "APPROVED";
            await edit.SaveChangesAsync();
        }
        var status = await Sign(s => s.GetStatusAsync(FactoryActor, partnerId, default));
        Assert.True(status.LegacyAllowed); Assert.False(status.Required); Assert.False(status.CanSign);
        await Assert.ThrowsAsync<DepotConflictException>(() => Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default)));
        Assert.Equal(1, client.Created);
    }

    [PostgresEsignFact]
    public async Task Rejecting_the_proposal_voids_the_open_envelope()
    {
        await ProposeAsync();
        await Sign(s => s.CreateSigningUrlAsync(FactoryActor, partnerId, default));
        var envelope = client.LastEnvelope;
        Assert.Equal("REJECTED", (await Decide("REJECT")).ContractStatus);
        Assert.Equal([envelope], client.Voided);
        var p = await Saved();
        Assert.Equal("VOIDED", p.EsignStatus); Assert.Equal("DECLINED", p.Status);
        var status = await Sign(s => s.GetStatusAsync(FactoryActor, partnerId, default));
        Assert.False(status.CanSign); Assert.Contains("từ chối", status.BlockedReason);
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
