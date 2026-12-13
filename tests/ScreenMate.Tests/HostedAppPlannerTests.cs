using ScreenMate.Content.Hosting;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="HostedAppPlanner" />（2026-12-12 重做后的托管纯逻辑）：
/// 按应用选窗（含新开窗口的语义）、保持大小挪屏、已在屏判定。
/// </summary>
public class HostedAppPlannerTests
{
    private static HostedWindowCandidate Candidate(
        nint handle,
        string process,
        string title = "窗口",
        ScreenRect? rect = null,
        bool visible = true,
        bool minimized = false)
        => new(handle, process, title, rect ?? new ScreenRect(100, 100, 800, 600), visible, minimized);

    private static readonly ScreenRect Primary = new(0, 0, 1920, 1080);
    private static readonly ScreenRect Secondary = new(1920, 0, 1920, 1080);

    // ---- 选窗（按应用）----

    [Fact]
    public void SelectWindows_MatchesAllWindowsOfHostedApps()
    {
        var windows = new[]
        {
            Candidate(1, "chrome", "标签页 1"),
            Candidate(2, "chrome", "标签页 2"),
            Candidate(3, "Notepad"),
            Candidate(4, "code"),
        };

        var selected = HostedAppPlanner.SelectWindows(windows, new[] { "chrome.exe", "notepad" });

        Assert.Equal(new nint[] { 1, 2, 3 }, selected.Select(c => c.Handle).ToArray());
    }

    [Fact]
    public void SelectWindows_IgnoresHiddenAndMinimized()
    {
        var windows = new[]
        {
            Candidate(1, "chrome", visible: false),
            Candidate(2, "chrome", minimized: true),
            Candidate(3, "chrome"),
        };

        var selected = HostedAppPlanner.SelectWindows(windows, new[] { "chrome" });

        Assert.Single(selected);
        Assert.Equal(3, selected[0].Handle);
    }

    [Fact]
    public void SelectWindows_EmptyProcessListSelectsNothing()
    {
        var windows = new[] { Candidate(1, "chrome") };

        Assert.Empty(HostedAppPlanner.SelectWindows(windows, Array.Empty<string>()));
        Assert.Empty(HostedAppPlanner.SelectWindows(windows, new[] { "  ", ".exe" }));
    }

    // ---- 目标矩形（保持大小挪屏）----

    [Fact]
    public void ComputeTarget_KeepsSizeAndMapsCenterProportionally()
    {
        // 窗口中心在主屏 25% / 50% → 目标中心在副屏 25% / 50%。
        var window = new ScreenRect(100, 240, 800, 600); // 中心 (500, 540) = 主屏 26% / 50%

        var target = HostedAppPlanner.ComputeTarget(window, Primary, Secondary);

        Assert.Equal(800, target.Width);
        Assert.Equal(600, target.Height);
        Assert.InRange(target.X, Secondary.X, Secondary.X + Secondary.Width - target.Width);
        Assert.InRange(target.Y, Secondary.Y, Secondary.Y + Secondary.Height - target.Height);
    }

    [Fact]
    public void ComputeTarget_ClampsFullyOnScreen()
    {
        // 窗口紧贴主屏右下 → 映射后也必须完整落在副屏内。
        var window = new ScreenRect(1800, 1000, 800, 600);

        var target = HostedAppPlanner.ComputeTarget(window, Primary, Secondary);

        Assert.True(target.X >= Secondary.X);
        Assert.True(target.Y >= Secondary.Y);
        Assert.True(target.X + target.Width <= Secondary.X + Secondary.Width);
        Assert.True(target.Y + target.Height <= Secondary.Y + Secondary.Height);
    }

    [Fact]
    public void ComputeTarget_WindowLargerThanScreenAnchorsTopLeft()
    {
        var window = new ScreenRect(0, 0, 3000, 2000);

        var target = HostedAppPlanner.ComputeTarget(window, Primary, Secondary);

        Assert.Equal(Secondary.X, target.X);
        Assert.Equal(Secondary.Y, target.Y);
        Assert.Equal(Secondary.Width, target.Width);
        Assert.Equal(Secondary.Height, target.Height);
    }

    // ---- 已在屏判定 ----

    [Fact]
    public void IsOnScreen_CenterBased()
    {
        Assert.True(HostedAppPlanner.IsOnScreen(new ScreenRect(2000, 100, 800, 600), Secondary));
        Assert.False(HostedAppPlanner.IsOnScreen(new ScreenRect(100, 100, 800, 600), Secondary));
        Assert.False(HostedAppPlanner.IsOnScreen(new ScreenRect(0, 0, 100, 100), default)); // 无副屏
    }

    // ---- 选应用（对话框候选）----

    [Fact]
    public void PickableApps_GroupsByProcess_ExcludesSelf()
    {
        var windows = new[]
        {
            Candidate(1, "chrome", "A"),
            Candidate(2, "chrome", "B"),
            Candidate(3, "ScreenMate", "自己"),
            Candidate(4, "notepad.exe", "便签"),
        };

        var apps = HostedAppPlanner.PickableApps(windows, "ScreenMate", new[] { "notepad" });

        Assert.Equal(2, apps.Count);
        Assert.Equal("chrome", apps[0].ProcessName); // 窗口多的排前面。
        Assert.Equal(2, apps[0].WindowCount);
        Assert.False(apps[0].IsHosted);
        Assert.Equal("notepad", apps[1].ProcessName);
        Assert.True(apps[1].IsHosted); // 已在托管列表。
    }

    [Fact]
    public void PickableApps_HidesUntitledAndMinimized()
    {
        var windows = new[]
        {
            Candidate(1, "chrome", title: ""),
            Candidate(2, "chrome", minimized: true),
        };

        Assert.Empty(HostedAppPlanner.PickableApps(windows, "ScreenMate"));
    }
}

/// <summary><see cref="HostedAppSettings.Normalize" />：旧版单应用字段的迁移（幂等）。</summary>
public class HostedAppSettingsNormalizeTests
{
    [Fact]
    public void Normalize_MigratesLegacyProcessName()
    {
        var settings = new HostedAppSettings { ProcessName = "chrome.exe", Title = "工作" };

        settings.Normalize();

        Assert.Equal(new[] { "chrome" }, settings.ProcessNames);
        Assert.Equal(string.Empty, settings.ProcessName);
        Assert.Equal(string.Empty, settings.Title);
    }

    [Fact]
    public void Normalize_IsIdempotent()
    {
        var settings = new HostedAppSettings { ProcessName = "chrome" };
        settings.Normalize();
        settings.Normalize();

        Assert.Equal(new[] { "chrome" }, settings.ProcessNames);
    }

    [Fact]
    public void Normalize_DoesNotDuplicateExisting()
    {
        var settings = new HostedAppSettings { ProcessName = "Chrome", ProcessNames = new List<string> { "chrome" } };

        settings.Normalize();

        Assert.Equal(new[] { "chrome" }, settings.ProcessNames);
    }
}
