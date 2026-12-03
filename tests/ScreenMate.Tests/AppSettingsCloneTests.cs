using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 设置的深拷贝与「写时复制」保存。
///
/// <para>这两条是「设置保存」的地基：草稿与生效值必须<b>不共享引用</b>，
/// 否则「写盘失败 → 生效值不受影响」这条规则当场失效
/// （真机 bug 2026-12-03：换副屏后接管不迁移）。</para>
/// </summary>
public class AppSettingsCloneTests
{
    [Fact]
    public void Clone_标量字段互不影响()
    {
        var source = new AppSettings { DashboardColumns = 4, WallpaperPath = @"C:\a.jpg" };

        var copy = AppSettingsClone.Clone(source);
        copy.DashboardColumns = 8;
        copy.WallpaperPath = @"C:\b.jpg";

        Assert.Equal(4, source.DashboardColumns);
        Assert.Equal(@"C:\a.jpg", source.WallpaperPath);
    }

    [Fact]
    public void Clone_集合不共享引用()
    {
        var source = new AppSettings();
        source.PluginOrder.Add("clock");
        source.DisabledPlugins.Add("todo");

        var copy = AppSettingsClone.Clone(source);
        copy.PluginOrder.Add("weather");
        copy.DisabledPlugins.Clear();

        Assert.Equal(["clock"], source.PluginOrder);
        Assert.Equal(["todo"], source.DisabledPlugins);
    }

    [Fact]
    public void Clone_嵌套对象不共享引用()
    {
        var source = new AppSettings();
        source.Layout.Add(new LayoutItem { PluginId = "clock", X = 0.1, Y = 0.2, W = 0.3, H = 0.4 });
        source.Scenes.Add(new Scene { Id = "s1", Name = "专注" });
        source.HostedApp.ProcessName = "notepad";

        var copy = AppSettingsClone.Clone(source);
        copy.Layout[0].X = 0.9;
        copy.Scenes[0].Name = "改过了";
        copy.HostedApp.ProcessName = "changed";

        Assert.Equal(0.1, source.Layout[0].X, 3);
        Assert.Equal("专注", source.Scenes[0].Name);
        Assert.Equal("notepad", source.HostedApp.ProcessName);
    }

    [Fact]
    public void Clone_枚举保持语义()
    {
        var source = new AppSettings
        {
            WallpaperOrder = WallpaperOrder.Random,
            WallpaperFit = WallpaperFit.Contain,
        };
        source.HostedApp.Placement = HostedAppPlacement.LeftHalf;

        var copy = AppSettingsClone.Clone(source);

        Assert.Equal(WallpaperOrder.Random, copy.WallpaperOrder);
        Assert.Equal(WallpaperFit.Contain, copy.WallpaperFit);
        Assert.Equal(HostedAppPlacement.LeftHalf, copy.HostedApp.Placement);
    }

    [Fact]
    public void CopyInto_保持目标引用且内容更新()
    {
        var live = new AppSettings { DashboardColumns = 4 };
        live.PluginOrder.Add("clock");
        var draft = AppSettingsClone.Clone(live);
        draft.DashboardColumns = 8;
        draft.PluginOrder.Add("weather");

        AppSettingsClone.CopyInto(draft, live);

        // 引用没变（组合根启动时把这份引用交给了 PluginService 等组件）
        Assert.NotSame(draft, live);
        Assert.Equal(8, live.DashboardColumns);
        Assert.Equal(["clock", "weather"], live.PluginOrder);
    }

    [Fact]
    public void CopyInto_与源不共享集合()
    {
        var live = new AppSettings();
        var draft = AppSettingsClone.Clone(live);
        draft.PluginOrder.Add("clock");

        AppSettingsClone.CopyInto(draft, live);
        draft.PluginOrder.Add("weather");

        Assert.Equal(["clock"], live.PluginOrder);
    }

    [Fact]
    public void CopyInto_自己拷自己是无操作()
    {
        var settings = new AppSettings { DashboardColumns = 4 };

        AppSettingsClone.CopyInto(settings, settings);

        Assert.Equal(4, settings.DashboardColumns);
    }
}
