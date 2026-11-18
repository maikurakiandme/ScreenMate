using ScreenMate.Content.Hosting;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tests;

public class HostedAppManagerTests
{
    private sealed class FakeWindowService : IHostedWindowService
    {
        public List<HostedWindowCandidate> Candidates { get; } = new();

        public List<(nint Handle, ScreenRect Target)> Moves { get; } = new();

        public List<nint> Remembered { get; } = new();

        public List<nint> Restored { get; } = new();

        public List<nint> Raised { get; } = new();

        public IReadOnlyList<HostedWindowCandidate> Enumerate() => Candidates;

        public HostedWindowCandidate? GetForeground() => Candidates.FirstOrDefault();

        public void Move(nint handle, ScreenRect target) => Moves.Add((handle, target));

        public void BringToTop(nint handle) => Raised.Add(handle);

        public void RememberPlacement(nint handle) => Remembered.Add(handle);

        public void RestorePlacement(nint handle) => Restored.Add(handle);
    }

    private static HostedWindowCandidate Candidate(
        nint handle,
        string process,
        string title = "窗口",
        ScreenRect? rect = null,
        bool visible = true,
        bool minimized = false)
        => new(handle, process, title, rect ?? new ScreenRect(100, 100, 800, 600), visible, minimized);

    [Fact]
    public void SelectWindow_MatchesProcessName_IgnoringExeSuffixAndCase()
    {
        var windows = new[] { Candidate(1, "Notepad") };

        var match = HostedAppManager.SelectWindow(windows, new HostedAppSettings { ProcessName = "notepad.exe" });

        Assert.NotNull(match);
        Assert.Equal(1, match!.Value.Handle);
    }

    [Fact]
    public void SelectWindow_RequiresTitleMatch_WhenConfigured()
    {
        var windows = new[]
        {
            Candidate(1, "chrome", "个人资料"),
            Candidate(2, "chrome", "工作文档"),
        };

        var match = HostedAppManager.SelectWindow(windows, new HostedAppSettings
        {
            ProcessName = "chrome",
            Title = "工作",
        });

        Assert.NotNull(match);
        Assert.Equal(2, match!.Value.Handle);
    }

    [Fact]
    public void SelectWindow_PicksLargestArea()
    {
        var windows = new[]
        {
            Candidate(1, "app", rect: new ScreenRect(0, 0, 100, 100)),
            Candidate(2, "app", rect: new ScreenRect(0, 0, 800, 600)),
        };

        var match = HostedAppManager.SelectWindow(windows, new HostedAppSettings { ProcessName = "app" });

        Assert.Equal(2, match!.Value.Handle);
    }

    [Fact]
    public void SelectWindow_SkipsInvisibleAndMinimized()
    {
        var windows = new[]
        {
            Candidate(1, "app", visible: false),
            Candidate(2, "app", minimized: true),
        };

        Assert.Null(HostedAppManager.SelectWindow(windows, new HostedAppSettings { ProcessName = "app" }));
    }

    [Fact]
    public void Attach_MovesAndRemembersPlacement()
    {
        var service = new FakeWindowService();
        service.Candidates.Add(Candidate(7, "app"));
        var manager = new HostedAppManager(service);

        var matched = manager.Attach(new HostedAppSettings { Enabled = true, ProcessName = "app" }, new ScreenRect(1920, 0, 2560, 1440));

        Assert.NotNull(matched);
        Assert.True(manager.IsAttached);
        Assert.Contains(7, service.Remembered);
        Assert.Single(service.Moves);
        Assert.Contains(7, service.Raised);
    }

    [Fact]
    public void Attach_Disabled_DoesNothing()
    {
        var service = new FakeWindowService();
        service.Candidates.Add(Candidate(7, "app"));
        var manager = new HostedAppManager(service);

        var matched = manager.Attach(new HostedAppSettings { Enabled = false, ProcessName = "app" }, new ScreenRect(1920, 0, 2560, 1440));

        Assert.Null(matched);
        Assert.False(manager.IsAttached);
        Assert.Empty(service.Moves);
    }

    [Fact]
    public void Detach_RestoresPlacement()
    {
        var service = new FakeWindowService();
        service.Candidates.Add(Candidate(7, "app"));
        var manager = new HostedAppManager(service);

        manager.Attach(new HostedAppSettings { Enabled = true, ProcessName = "app" }, new ScreenRect(1920, 0, 2560, 1440));
        manager.Detach();

        Assert.False(manager.IsAttached);
        Assert.Contains(7, service.Restored);
    }

    [Fact]
    public void IsExempt_OnlyForHostedHandle()
    {
        var service = new FakeWindowService();
        service.Candidates.Add(Candidate(7, "app"));
        var manager = new HostedAppManager(service);

        manager.Attach(new HostedAppSettings { Enabled = true, ProcessName = "app" }, new ScreenRect(1920, 0, 2560, 1440));

        Assert.True(manager.IsExempt(7));
        Assert.False(manager.IsExempt(8));
    }

    [Fact]
    public void Attach_NoMatchingWindow_DetachesPrevious()
    {
        var service = new FakeWindowService();
        service.Candidates.Add(Candidate(7, "app"));
        var manager = new HostedAppManager(service);

        manager.Attach(new HostedAppSettings { Enabled = true, ProcessName = "app" }, new ScreenRect(1920, 0, 2560, 1440));

        service.Candidates.Clear();
        var matched = manager.Attach(new HostedAppSettings { Enabled = true, ProcessName = "other" }, new ScreenRect(1920, 0, 2560, 1440));

        Assert.Null(matched);
        Assert.False(manager.IsAttached);
        Assert.Contains(7, service.Restored);
    }

    [Theory]
    [InlineData(HostedAppPlacement.Full, 1920, 0, 2560, 1440)]
    [InlineData(HostedAppPlacement.LeftHalf, 1920, 0, 1280, 1440)]
    [InlineData(HostedAppPlacement.RightHalf, 3200, 0, 1280, 1440)]
    [InlineData(HostedAppPlacement.TopHalf, 1920, 0, 2560, 720)]
    [InlineData(HostedAppPlacement.BottomHalf, 1920, 720, 2560, 720)]
    public void ComputeTarget_MatchesPlacement(HostedAppPlacement placement, int x, int y, int width, int height)
    {
        var target = HostedAppManager.ComputeTarget(new ScreenRect(1920, 0, 2560, 1440), placement);

        Assert.Equal(new ScreenRect(x, y, width, height), target);
    }
}
