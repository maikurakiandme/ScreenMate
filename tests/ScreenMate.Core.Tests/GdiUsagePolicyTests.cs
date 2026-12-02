using ScreenMate.Core.Diagnostics;

namespace ScreenMate.Core.Tests;

/// <summary>
/// GDI 对象数告警策略的单测（docs/design/28）。
///
/// <para>为什么要有这层纯逻辑：App 层的看门狗只负责「取数 + 提示」，
/// 「多少算高、多久能再报一次」这种判定必须可测 —— 它决定了一次泄漏
/// 会不会被静默忽略（那正是 2026-12-02 事故的教训）。</para>
/// </summary>
public sealed class GdiUsagePolicyTests
{
    [Fact]
    public void 正常范围不告警()
    {
        Assert.Equal(GdiUsageLevel.Normal, GdiUsagePolicy.Classify(0));
        Assert.Equal(GdiUsageLevel.Normal, GdiUsagePolicy.Classify(73));
        Assert.Equal(GdiUsageLevel.Normal, GdiUsagePolicy.Classify(GdiUsagePolicy.WarnThreshold - 1));
    }

    [Fact]
    public void 超过警告阈值升档()
    {
        Assert.Equal(GdiUsageLevel.Warn, GdiUsagePolicy.Classify(GdiUsagePolicy.WarnThreshold));
        Assert.Equal(GdiUsageLevel.Warn, GdiUsagePolicy.Classify(GdiUsagePolicy.CriticalThreshold - 1));
    }

    [Fact]
    public void 接近上限算严重()
    {
        Assert.Equal(GdiUsageLevel.Critical, GdiUsagePolicy.Classify(GdiUsagePolicy.CriticalThreshold));
        Assert.Equal(GdiUsageLevel.Critical, GdiUsagePolicy.Classify(10000));
    }

    [Fact]
    public void 正常档位永远不告警()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.False(GdiUsagePolicy.ShouldAlert(
            GdiUsageLevel.Normal,
            DateTimeOffset.MinValue,
            now,
            GdiUsagePolicy.AlertCooldown));
    }

    [Fact]
    public void 冷却期内不重复告警()
    {
        var now = DateTimeOffset.UtcNow;
        var last = now - TimeSpan.FromMinutes(1);

        Assert.False(GdiUsagePolicy.ShouldAlert(GdiUsageLevel.Warn, last, now, GdiUsagePolicy.AlertCooldown));
        Assert.True(GdiUsagePolicy.ShouldAlert(
            GdiUsageLevel.Warn,
            now - GdiUsagePolicy.AlertCooldown - TimeSpan.FromSeconds(1),
            now,
            GdiUsagePolicy.AlertCooldown));
    }

    [Fact]
    public void 首次告警总是允许()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(GdiUsagePolicy.ShouldAlert(
            GdiUsageLevel.Critical,
            DateTimeOffset.MinValue,
            now,
            GdiUsagePolicy.AlertCooldown));
    }
}
