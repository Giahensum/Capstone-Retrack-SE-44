using Retrack.API.Services.Liquidation;
using Xunit;
namespace Retrack.Tests;

public sealed class LiquidationScheduleRuleTests
{
    private static readonly DateTime End = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    private static void Check(TimeSpan buffer) =>
        LiquidationRules.CheckSchedule(End.AddDays(-3), End.AddDays(-2), End.AddDays(-1), End, End + buffer);

    [Theory]
    [InlineData(360)]   // 6 phút
    [InlineData(599)]   // 9 phút 59 giây
    public void Collection_buffer_below_ten_minutes_is_rejected(int seconds)
    {
        var error = Assert.Throws<ArgumentException>(() => Check(TimeSpan.FromSeconds(seconds)));
        Assert.Contains("ít nhất 10 phút", error.Message);
    }

    [Theory]
    [InlineData(600)]   // đúng 10 phút
    [InlineData(601)]   // 10 phút 1 giây
    public void Collection_buffer_of_ten_minutes_or_more_is_accepted(int seconds) => Check(TimeSpan.FromSeconds(seconds));
}
