using ScreenMate.Plugins;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 插件目录缓存（docs/design/15 §P1-1）：
/// 缓存必须命中，且在插件变化 / 设置变化后能失效。
/// </summary>
public class PluginCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"screenmate-catalog-{Guid.NewGuid():N}");

    public PluginCatalogTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 清理失败不影响测试结论。
        }
    }

    private static void WritePlugin(string root, string id)
    {
        var dir = Path.Combine(root, id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, "manifest.json"),
            $$"""
            { "id": "{{id}}", "name": "{{id}}", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
            """);
    }

    private PluginCatalog CreateCatalog(string pluginsRoot, PluginSettingsStore settingsStore)
    {
        var source = new PluginSource("https://screenmate.local/plugins", pluginsRoot, IsBuiltIn: true);
        return new PluginCatalog(
            () => new[] { source },
            () => new PluginLoader(settingsStore));
    }

    [Fact]
    public void Find_ReturnsDescriptor()
    {
        var pluginsRoot = Path.Combine(_root, "plugins");
        WritePlugin(pluginsRoot, "clock");

        var catalog = CreateCatalog(pluginsRoot, new PluginSettingsStore(Path.Combine(_root, "settings")));

        var descriptor = catalog.Find("clock");

        Assert.NotNull(descriptor);
        Assert.Equal("clock", descriptor!.Id);
        Assert.True(descriptor.IsBuiltIn);
    }

    [Fact]
    public void Find_UnknownOrNull_ReturnsNull()
    {
        var pluginsRoot = Path.Combine(_root, "plugins");
        WritePlugin(pluginsRoot, "clock");

        var catalog = CreateCatalog(pluginsRoot, new PluginSettingsStore(Path.Combine(_root, "settings")));

        Assert.Null(catalog.Find("nope"));
        Assert.Null(catalog.Find(null));
        Assert.Null(catalog.Find("  "));
    }

    [Fact]
    public void Catalog_CachesUntilInvalidated()
    {
        var pluginsRoot = Path.Combine(_root, "plugins");
        WritePlugin(pluginsRoot, "clock");

        var catalog = CreateCatalog(pluginsRoot, new PluginSettingsStore(Path.Combine(_root, "settings")));
        Assert.Single(catalog.All());

        // 新增插件后，缓存仍然返回旧结果（避免每次桥调用都扫盘）。
        WritePlugin(pluginsRoot, "todo");
        Assert.Single(catalog.All());

        // 失效后重新扫盘 → 能看到新插件。
        catalog.Invalidate();
        Assert.Equal(2, catalog.All().Count);
    }

    [Fact]
    public void All_IncludesDisabledPlugins_EnabledDoesNot()
    {
        var pluginsRoot = Path.Combine(_root, "plugins");
        WritePlugin(pluginsRoot, "clock");
        WritePlugin(pluginsRoot, "todo");

        var source = new PluginSource("https://screenmate.local/plugins", pluginsRoot, IsBuiltIn: true);
        var catalog = new PluginCatalog(
            () => new[] { source },
            () => new PluginLoader(new PluginSettingsStore(Path.Combine(_root, "settings")), disabledIds: new[] { "todo" }));

        Assert.Single(catalog.Enabled());
        Assert.Equal(2, catalog.All().Count);
    }
}
