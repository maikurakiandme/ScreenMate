using ScreenMate.Core.Display;

namespace ScreenMate.Core.Tests;

public class SecondaryScreenProviderTests
{
    private static readonly ScreenRect First = new(1920, 0, 2560, 1440);
    private static readonly ScreenRect Second = new(4480, 0, 1920, 1080);

    [Fact]
    public void NoPreferredId_UsesFirstSecondary()
    {
        var provider = new SecondaryScreenProvider(FakeTopology.WithSecondary(First, Second));

        Assert.NotNull(provider.Current);
        Assert.Equal("DISPLAY-1", provider.Current!.Id);
    }

    [Fact]
    public void PreferredId_MatchesSelectedSecondary()
    {
        var provider = new SecondaryScreenProvider(FakeTopology.WithSecondary(First, Second))
        {
            PreferredId = "DISPLAY-2",
        };

        Assert.Equal("DISPLAY-2", provider.Current!.Id);
    }

    [Fact]
    public void PreferredId_Unknown_FallsBackToFirst()
    {
        var provider = new SecondaryScreenProvider(FakeTopology.WithSecondary(First, Second))
        {
            PreferredId = "DISPLAY-9",
        };

        Assert.Equal("DISPLAY-1", provider.Current!.Id);
    }

    [Fact]
    public void Fallback_RaisesEvent_WhenPreferredIdMissing()
    {
        var provider = new SecondaryScreenProvider(FakeTopology.WithSecondary(First, Second))
        {
            PreferredId = "DISPLAY-9",
        };

        DisplayInfo? fallback = null;
        provider.Fallback += (_, screen) => fallback = screen;

        _ = provider.Current;

        Assert.NotNull(fallback);
        Assert.Equal("DISPLAY-1", fallback!.Id);
    }

    [Fact]
    public void NoSecondary_ReturnsNull()
    {
        var provider = new SecondaryScreenProvider(new FakeTopology());

        Assert.Null(provider.Current);
    }

    [Fact]
    public void PreferredId_IsCaseInsensitive()
    {
        var provider = new SecondaryScreenProvider(FakeTopology.WithSecondary(First, Second))
        {
            PreferredId = "display-2",
        };

        Assert.Equal("DISPLAY-2", provider.Current!.Id);
    }
}
