using Retrack.API.Services.Factory;
using Xunit;

namespace Retrack.Tests;

public sealed class QualityGradeRulesTests
{
    [Theory]
    [InlineData(98, 1, "A")]
    [InlineData(95, 2, "A")]
    [InlineData(95, 2.01, "B")]
    [InlineData(94.99, 0, "B")]
    [InlineData(70, 10, "B")]
    [InlineData(69.99, 0, "C")]
    [InlineData(99, 10.01, "C")]
    public void Grade_follows_purity_and_contamination(decimal purity, decimal contamination, string expected) =>
        Assert.Equal(expected, QualityGradeRules.Compute(purity, contamination));
}
