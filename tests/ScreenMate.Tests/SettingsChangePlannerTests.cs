using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 设置变更判定（纯逻辑）。
///
/// <para>回归的是真机 bug：换副屏后<b>接管不迁移</b>。
/// 根因不是判定写错了，而是调用方传进去的 before / after <b>是同一个对象</b>，
/// 比较恒为 false → 判定静默失效。现在规则独立成纯逻辑并有单测，
/// 且调用方必须给出两份不同的对象（写时复制草稿）。</para>
/// </summary>
public class SettingsChangePlannerTests
{
    [Fact]
    public void 换了副屏_需要重启接管()
    {
        var before = new AppSettings { SecondaryScreenId = @"\\.\DISPLAY2" };
        var after = AppSettingsClone.Clone(before);
        after.SecondaryScreenId = @"\\.\DISPLAY3";

        var plan = SettingsChangePlanner.Compare(before, after);

        Assert.True(plan.RequiresTakeoverRestart);
    }

    [Fact]
    public void 副屏id大小写不同_算没换()
    {
        // Windows 设备名不区分大小写。
        var before = new AppSettings { SecondaryScreenId = @"\\.\DISPLAY2" };
        var after = AppSettingsClone.Clone(before);
        after.SecondaryScreenId = @"\\.\display2";

        var plan = SettingsChangePlanner.Compare(before, after);

        Assert.False(plan.RequiresTakeoverRestart);
    }

    [Theory]
    [InlineData(4, 8)]
    [InlineData(0, 1)]
    public void 其它设置变了_不需要重启接管(int beforeColumns, int afterColumns)
    {
        var before = new AppSettings { DashboardColumns = beforeColumns };
        var after = AppSettingsClone.Clone(before);
        after.DashboardColumns = afterColumns;

        var plan = SettingsChangePlanner.Compare(before, after);

        Assert.False(plan.RequiresTakeoverRestart);
    }

    [Fact]
    public void 前后是同一个对象_判定不成立()
    {
        // 这正是旧 bug 的形态：同一个引用 → 判定恒 false → 换副屏不重启接管。
        // 这条断言把这个坑显式钉住：调用方必须用「写时复制」给出两份不同的对象。
        var settings = new AppSettings { SecondaryScreenId = @"\\.\DISPLAY2" };

        var plan = SettingsChangePlanner.Compare(settings, settings);

        Assert.False(plan.RequiresTakeoverRestart);
    }

    [Fact]
    public void 写时复制保存_前后是两份不同的对象()
    {
        // 与上面那条对照：只要按草稿机制保存，判定就能成立。
        var live = new AppSettings { SecondaryScreenId = @"\\.\DISPLAY2" };
        var draft = AppSettingsClone.Clone(live);
        draft.SecondaryScreenId = @"\\.\DISPLAY3";

        var plan = SettingsChangePlanner.Compare(live, draft);

        Assert.True(plan.RequiresTakeoverRestart);
    }
}
