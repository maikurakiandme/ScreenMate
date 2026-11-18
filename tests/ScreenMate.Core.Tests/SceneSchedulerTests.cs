using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tests;

public class SceneSchedulerTests
{
    // 2026-11-18 是周三（DayOfWeek.Wednesday）。
    private static readonly DateTime Wednesday = new(2026, 11, 18, 15, 0, 0);

    private static SceneSchedule Rule(string sceneId, int hour, int minute = 0, bool enabled = true, params DayOfWeek[] days)
        => new()
        {
            SceneId = sceneId,
            Time = new TimeSpan(hour, minute, 0),
            Enabled = enabled,
            Days = days.ToList(),
        };

    [Fact]
    public void LatestElapsed_PicksLatestElapsedRule()
    {
        var rules = new[] { Rule("work", 9), Rule("rest", 18), Rule("focus", 12) };

        var best = SceneScheduler.LatestElapsed(rules, Wednesday);

        Assert.Equal("focus", best!.SceneId); // 15:00 时，9:00 与 12:00 已到点，取最晚的 12:00
    }

    [Fact]
    public void LatestElapsed_IgnoresFutureRules()
    {
        var rules = new[] { Rule("rest", 18) };

        Assert.Null(SceneScheduler.LatestElapsed(rules, Wednesday));
    }

    [Fact]
    public void LatestElapsed_IgnoresDisabledRules()
    {
        var rules = new[] { Rule("work", 9, enabled: false), Rule("focus", 12) };

        var best = SceneScheduler.LatestElapsed(rules, Wednesday);

        Assert.Equal("focus", best!.SceneId);
    }

    [Fact]
    public void LatestElapsed_WeekdayMismatch_IsIgnored()
    {
        // 规则只在周六生效；今天周三。
        var rules = new[] { Rule("weekend", 10, 0, true, DayOfWeek.Saturday) };

        Assert.Null(SceneScheduler.LatestElapsed(rules, Wednesday));
    }

    [Fact]
    public void LatestElapsed_EmptyDays_MeansEveryDay()
    {
        var rules = new[] { Rule("work", 9) };

        var best = SceneScheduler.LatestElapsed(rules, Wednesday);

        Assert.Equal("work", best!.SceneId);
    }

    [Fact]
    public void LatestElapsed_AtExactRuleTime_Triggers()
    {
        var atNine = new DateTime(2026, 11, 18, 9, 0, 0);
        var rules = new[] { Rule("work", 9) };

        var best = SceneScheduler.LatestElapsed(rules, atNine);

        Assert.Equal("work", best!.SceneId);
    }

    [Fact]
    public void KeyOf_IsStableForSameRuleAndDay()
    {
        var rule = Rule("work", 9);
        var morning = new DateTime(2026, 11, 18, 9, 0, 1);
        var evening = new DateTime(2026, 11, 18, 20, 0, 0);
        var nextDay = new DateTime(2026, 11, 19, 9, 0, 1);

        Assert.Equal(SceneScheduler.KeyOf(rule, morning), SceneScheduler.KeyOf(rule, evening));
        Assert.NotEqual(SceneScheduler.KeyOf(rule, morning), SceneScheduler.KeyOf(rule, nextDay));
    }
}
