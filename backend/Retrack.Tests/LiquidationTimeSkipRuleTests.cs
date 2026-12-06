using Retrack.API.Services.Liquidation;
using Xunit;
namespace Retrack.Tests;

/// <summary>Luật "bỏ qua thời gian chờ" của phiên thanh lý V2: chọn đúng bước kế tiếp và luôn giữ lịch hợp lệ theo ràng buộc DB.</summary>
public sealed class LiquidationTimeSkipRuleTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    // Khảo sát T0+60'..T0+120', trả giá T0+180'..T0+240'.
    private static readonly DateTime SurveyStart = T0.AddMinutes(60), SurveyEnd = T0.AddMinutes(120), Start = T0.AddMinutes(180), End = T0.AddMinutes(240);

    [Theory]
    [InlineData(0, "START_SURVEY")]      // trước giờ khảo sát
    [InlineData(59, "START_SURVEY")]
    [InlineData(60, "END_SURVEY")]       // đúng giờ khảo sát bắt đầu
    [InlineData(90, "END_SURVEY")]
    [InlineData(120, "START_BIDDING")]   // khảo sát xong, chờ mở trả giá
    [InlineData(150, "START_BIDDING")]
    [InlineData(180, "END_BIDDING")]     // đang trả giá
    [InlineData(239, "END_BIDDING")]
    [InlineData(240, null)]              // đã tới giờ đóng: worker chốt, không còn gì để bỏ qua
    [InlineData(300, null)]
    public void Next_step_follows_the_current_wait(int minutes, string? expected) =>
        Assert.Equal(expected, LiquidationRules.NextSkipStep("PUBLISHED", T0.AddMinutes(minutes), SurveyStart, SurveyEnd, Start, End));

    [Theory]
    [InlineData("CANCELLED")]
    [InlineData("AWARDED")]
    [InlineData("NO_SALE")]
    public void Closed_or_cancelled_lot_has_no_step(string status) =>
        Assert.Null(LiquidationRules.NextSkipStep(status, T0, SurveyStart, SurveyEnd, Start, End));

    [Fact]
    public void Skipping_step_by_step_keeps_a_valid_schedule_and_reaches_closing()
    {
        var (surveyStart, surveyEnd, start, end) = (SurveyStart, SurveyEnd, Start, End);
        var now = T0;
        var expected = new[] { "START_SURVEY", "END_SURVEY", "START_BIDDING", "END_BIDDING" };
        foreach (var want in expected)
        {
            var step = LiquidationRules.NextSkipStep("PUBLISHED", now, surveyStart, surveyEnd, start, end);
            Assert.Equal(want, step);
            var next = LiquidationRules.SkipSchedule(step!, now, surveyStart, surveyEnd, start, end);
            (surveyStart, surveyEnd, start, end) = (next.SurveyStart, next.SurveyEnd, next.BiddingStart, next.Closing);
            // Cùng bộ kiểm tra lịch khi tạo phiên (mô phỏng ck_liquidation_lots_schedule của DB); hạn thu gom giữ nguyên khá xa.
            LiquidationRules.CheckSchedule(surveyStart, surveyEnd, start, end, End.AddDays(1));
            now = now.AddSeconds(2);
        }
        // Sau bước cuối, giờ đóng đã qua: không còn bước nào, worker sẽ chốt phiên.
        Assert.Null(LiquidationRules.NextSkipStep("PUBLISHED", now, surveyStart, surveyEnd, start, end));
        Assert.True(end <= End, "Giờ đóng chỉ được dời sớm hơn, không dời muộn hơn lịch gốc.");
    }

    [Theory]
    [InlineData("START_SURVEY", 0)]
    [InlineData("END_SURVEY", 90)]
    [InlineData("START_BIDDING", 150)]
    [InlineData("END_BIDDING", 200)]
    public void Skip_moves_only_the_next_boundary_to_now(string step, int minutes)
    {
        var now = T0.AddMinutes(minutes);
        var next = LiquidationRules.SkipSchedule(step, now, SurveyStart, SurveyEnd, Start, End);
        Assert.Equal(step == "START_SURVEY" ? now : SurveyStart, next.SurveyStart);
        Assert.Equal(step == "END_SURVEY" ? now : SurveyEnd, next.SurveyEnd);
        Assert.Equal(step == "START_BIDDING" ? now : Start, next.BiddingStart);
        Assert.Equal(step == "END_BIDDING" ? now : End, next.Closing);
    }

    [Fact]
    public void Closing_is_never_before_bidding_start_even_right_after_opening()
    {
        // Vừa mở trả giá xong (start == now) rồi bấm đóng ngay: giờ đóng phải lớn hơn giờ mở (ràng buộc bidding_start < original_end).
        var now = T0.AddMinutes(150);
        var opened = LiquidationRules.SkipSchedule("START_BIDDING", now, SurveyStart, SurveyEnd, Start, End);
        var closed = LiquidationRules.SkipSchedule("END_BIDDING", now, opened.SurveyStart, opened.SurveyEnd, opened.BiddingStart, opened.Closing);
        Assert.True(closed.Closing > closed.BiddingStart);
        LiquidationRules.CheckSchedule(closed.SurveyStart, closed.SurveyEnd, closed.BiddingStart, closed.Closing, End.AddDays(1));
    }

    [Fact]
    public void Unknown_step_is_rejected() =>
        Assert.Throws<ArgumentException>(() => LiquidationRules.SkipSchedule("NOPE", T0, SurveyStart, SurveyEnd, Start, End));
}
