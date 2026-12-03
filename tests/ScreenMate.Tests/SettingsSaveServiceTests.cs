using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 「写时复制」保存服务。
///
/// <para>要锁住两条规则：</para>
/// <list type="number">
/// <item>采集界面改动<b>不污染</b>生效中的设置（改动只落在草稿上）；</item>
/// <item>写盘失败时生效中的设置<b>保持原样</b>（用户看到的还是保存前的值）。</item>
/// </list>
/// </summary>
public class SettingsSaveServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        $"screenmate-save-{Guid.NewGuid():N}");

    public SettingsSaveServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论
        }
    }

    [Fact]
    public void 保存成功_改动只落在草稿上()
    {
        var path = Path.Combine(_root, "settings.json");
        var store = new SettingsStore(path);
        var service = new SettingsSaveService(store);
        var current = new AppSettings { DashboardColumns = 4 };

        var draft = service.Save(current, d => d.DashboardColumns = 8);

        // 生效值没被改（提交发生在组合根那一步）
        Assert.Equal(4, current.DashboardColumns);
        // 草稿带新值
        Assert.Equal(8, draft.DashboardColumns);
        // 盘上是新值
        Assert.Equal(8, store.Load().DashboardColumns);
    }

    [Fact]
    public void 保存成功_集合不与生效值共享引用()
    {
        var store = new SettingsStore(Path.Combine(_root, "settings.json"));
        var service = new SettingsSaveService(store);
        var current = new AppSettings();
        current.PluginOrder.Add("clock");

        var draft = service.Save(current, d => d.PluginOrder.Add("weather"));

        Assert.Equal(["clock"], current.PluginOrder);
        Assert.Equal(["clock", "weather"], draft.PluginOrder);
    }

    [Fact]
    public void 写盘失败_生效值保持原样()
    {
        // 把 settings.json 的路径指向一个**目录**：写临时文件成功，替换那一步失败。
        var target = Path.Combine(_root, "settings.json");
        Directory.CreateDirectory(target);
        var store = new SettingsStore(target);
        var service = new SettingsSaveService(store);
        var current = new AppSettings { DashboardColumns = 4 };

        // 写盘失败的具体异常类型跟平台有关（Windows 上是 UnauthorizedAccessException，
        // 其它平台可能是 IOException）→ 只锁「写盘类失败」这个语义。
        var ex = Assert.ThrowsAny<Exception>(() => service.Save(current, d => d.DashboardColumns = 8));
        Assert.True(
            ex is IOException or UnauthorizedAccessException,
            $"意外的异常类型：{ex.GetType().Name}");

        // 关键断言：写盘失败后，生效中的设置没被改动
        Assert.Equal(4, current.DashboardColumns);
    }

    [Fact]
    public void 采集过程抛异常_生效值保持原样且不写盘()
    {
        var path = Path.Combine(_root, "settings.json");
        var store = new SettingsStore(path);
        var service = new SettingsSaveService(store);
        var current = new AppSettings { DashboardColumns = 4 };

        Assert.Throws<InvalidOperationException>(() =>
            service.Save(current, _ => throw new InvalidOperationException("界面取值失败")));

        Assert.Equal(4, current.DashboardColumns);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void SaveAndCommit_成功后生效值更新且引用不变()
    {
        var store = new SettingsStore(Path.Combine(_root, "settings.json"));
        var service = new SettingsSaveService(store);
        var current = new AppSettings { DashboardColumns = 4 };
        var liveRef = current;

        service.SaveAndCommit(current, s =>
        {
            s.DashboardColumns = 8;
            s.Scenes.Add(new Scene { Id = "s1", Name = "专注" });
        });

        // 引用不变（组合根把这份引用交给了 PluginService 等组件）
        Assert.Same(liveRef, current);
        Assert.Equal(8, current.DashboardColumns);
        Assert.Single(current.Scenes);
        Assert.Equal("专注", current.Scenes[0].Name);
    }

    [Fact]
    public void SaveAndCommit_写盘失败_生效值保持原样()
    {
        var target = Path.Combine(_root, "settings.json");
        Directory.CreateDirectory(target);
        var service = new SettingsSaveService(new SettingsStore(target));
        var current = new AppSettings { DashboardColumns = 4 };

        Assert.ThrowsAny<Exception>(() =>
            service.SaveAndCommit(current, s => s.DashboardColumns = 8));

        Assert.Equal(4, current.DashboardColumns);
    }
}
