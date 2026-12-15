using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

public class PerformanceTiersTests
{
    [Theory]
    [InlineData("performance", "performance")]
    [InlineData("balanced", "balanced")]
    [InlineData("saver", "saver")]
    [InlineData("SAVER", "saver")]
    public void Normalize_AcceptsKnownTiers(string input, string expected)
    {
        Assert.Equal(expected, PerformanceTiers.Normalize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("turbo")]
    public void Normalize_FallsBackToBalanced(string? input)
    {
        Assert.Equal(PerformanceTiers.Balanced, PerformanceTiers.Normalize(input));
    }
}
