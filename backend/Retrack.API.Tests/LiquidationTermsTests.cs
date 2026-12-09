using Retrack.API.Data;
using Retrack.API.Repositories;
using Retrack.API.Services.Depot;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Liquidation;
using Xunit;

namespace Retrack.API.Tests;

/// <summary>Điều kiện đấu giá hai bên: Seller phải đồng ý khi đăng, email điều kiện gửi sau khi lưu và không làm hỏng thao tác.</summary>
public sealed partial class LiquidationV2PostgresTests
{
    private sealed class CapturedEmail(bool fail = false) : IEmailService
    {
        public readonly TaskCompletionSource<(string To, string Subject)> First = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task SendPasswordResetOtpAsync(string toEmail, string otpCode, string? recipientName = null) => Task.CompletedTask;
        public Task SendAuctionTermsAsync(string toEmail, string? recipientName, string subject, string headline, IReadOnlyList<string> terms)
        {
            First.TrySetResult((toEmail, subject));
            return fail ? throw new InvalidOperationException("SMTP lỗi") : Task.CompletedTask;
        }
    }

    private LiquidationV2Service ServiceWithEmail(AppDbContext db, IEmailService email) => new(new LiquidationV2Repository(db),
        new DepotService(new DepotOwnerRepository(db), new DepotPaymentReadRepository(db),
            new DepotSubscriptionService(new DepotSubscriptionRepository(db), new NoPayOs(), clock)), new DepotUnitOfWork(db), new DepotBatchRepository(db), clock, email: email);

    [PostgresV2Fact]
    public async Task Create_without_accepting_terms_is_rejected_and_nothing_is_saved()
    {
        var dto = Campaign(Guid.NewGuid());
        dto.AcceptedTerms = false;
        await Assert.ThrowsAsync<ArgumentException>(() => Run(s => s.CreateAsync(seller, dto)));
        await using var db = Open();
        Assert.False(db.LiquidationLots.Any(x => x.Id == dto.OperationId));
    }

    [PostgresV2Fact]
    public async Task Create_and_register_send_terms_email_to_the_right_party()
    {
        var mail = new CapturedEmail();
        var dto = Campaign(Guid.NewGuid());
        await using (var db = Open()) await ServiceWithEmail(db, mail).CreateAsync(seller, dto);
        var sent = await mail.First.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await using (var db = Open()) Assert.Equal(db.Users.Single(x => x.Id == seller).Email, sent.To);
        Assert.Contains(dto.Title, sent.Subject);
    }

    [PostgresV2Fact]
    public async Task Email_failure_does_not_fail_the_create()
    {
        var mail = new CapturedEmail(fail: true);
        var dto = Campaign(Guid.NewGuid());
        await using (var db = Open()) await ServiceWithEmail(db, mail).CreateAsync(seller, dto);
        await mail.First.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await using var check = Open();
        Assert.True(check.LiquidationLots.Any(x => x.Id == dto.OperationId));
    }
}
