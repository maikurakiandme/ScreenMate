using System.IO.Compression;
using System.Text.Json;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>
/// 插件管理服务的整条链路：导入 → 顺序写回 → 清单刷新 → 卸载清理。
/// </summary>
public class PluginServiceTests
{
    private const string DemoManifest = """
    { "id": "demo", "name": "示例插件", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
    """;

    private sealed class Harness : IDisposable
    {
        public Harness()
        {
            Root = Path.Combine(Path.GetTempPath(), $"screenmate-service-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            UserPluginsRoot = Path.Combine(Root, "user-plugins");
            TempRoot = Path.Combine(Root, "tmp");
            SettingsFile = Path.Combine(Root, "settings.json");
            PluginSettingsRoot = Path.Combine(Root, "plugin-settings");
            BuiltInRoot = Path.Combine(Root, "built-in-plugins");
            Directory.CreateDirectory(UserPluginsRoot);
            Directory.CreateDirectory(TempRoot);
            Directory.CreateDirectory(BuiltInRoot);

            WriteBuiltin("clock", """{ "id": "clock", "name": "时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""");

            var store = new SettingsStore(SettingsFile);
            Settings = store.Load();
            var pluginStore = new PluginSettingsStore(PluginSettingsRoot);
            RefreshCount = 0;

            Service = new PluginService(
                UserPluginsRoot,
                TempRoot,
                store,
                Settings,
                pluginStore,
                Sources,
                _ => { },
                () => RefreshCount++);
        }

        public string Root { get; }

        public string UserPluginsRoot { get; }

        public string TempRoot { get; }

        public string SettingsFile { get; }

        public string PluginSettingsRoot { get; }

        public string BuiltInRoot { get; }

        public AppSettings Settings { get; }

        public PluginService Service { get; }

        public int RefreshCount { get; private set; }

        public IEnumerable<PluginSource> Sources()
        {
            yield return new PluginSource("https://screenmate.local/plugins", BuiltInRoot, IsBuiltIn: true);
            yield return new PluginSource("https://screenmate.user.local", UserPluginsRoot);
        }

        public void WriteBuiltin(string id, string manifest)
        {
            var dir = Path.Combine(BuiltInRoot, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest);
            File.WriteAllText(Path.Combine(dir, "index.js"), "// builtin");
        }

        public string CreateDemoZip()
        {
            var zip = Path.Combine(Root, "demo.zip");
            using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            foreach (var (name, content) in new[]
            {
                ("manifest.json", DemoManifest),
                ("index.js", "// demo"),
            })
            {
                var entry = archive.CreateEntry(name);
                using var stream = entry.Open();
                using var writer = new StreamWriter(stream);
                writer.Write(content);
            }

            return zip;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // 清理失败不影响测试结论。
            }
        }
    }

    [Fact]
    public void ImportZip_InstallsPluginAndRefreshesManifest()
    {
        using var harness = new Harness();
        var before = harness.RefreshCount;

        var result = harness.Service.ImportZip(harness.CreateDemoZip());

        Assert.True(result.Success, result.Message);
        Assert.True(Directory.Exists(Path.Combine(harness.UserPluginsRoot, "demo")));
        Assert.Contains(harness.Service.ListAll(), p => p.Id == "demo");
        Assert.True(harness.RefreshCount > before);

        // 顺序写回：新插件进入顺序表，且在已有插件之后。
        Assert.Contains("demo", harness.Settings.PluginOrder);
        Assert.True(harness.Settings.PluginOrder.IndexOf("demo") > harness.Settings.PluginOrder.IndexOf("clock"));

        // 设置已落盘（重启后仍在）。
        var reloaded = new SettingsStore(harness.SettingsFile).Load();
        Assert.Contains("demo", reloaded.PluginOrder);
    }

    [Fact]
    public void ImportZip_Failed_DoesNotTouchState()
    {
        using var harness = new Harness();
        var before = harness.RefreshCount;

        var result = harness.Service.ImportZip(Path.Combine(harness.Root, "missing.zip"));

        Assert.False(result.Success);
        Assert.Equal(before, harness.RefreshCount);
        Assert.Empty(harness.Settings.PluginOrder);
    }

    [Fact]
    public void Uninstall_RemovesPluginFilesAndCleansState()
    {
        using var harness = new Harness();
        harness.Service.ImportZip(harness.CreateDemoZip());

        // 给插件写过设置，卸载后应一并清掉。
        var pluginStore = new PluginSettingsStore(harness.PluginSettingsRoot);
        pluginStore.Save("demo", new Dictionary<string, JsonElement>
        {
            ["format24h"] = JsonSerializer.SerializeToElement(true),
        });
        harness.Settings.DisabledPlugins.Add("demo");
        harness.Settings.PluginOrder.Add("demo");

        var ok = harness.Service.Uninstall("demo", out var message);

        Assert.True(ok, message);
        Assert.False(Directory.Exists(Path.Combine(harness.UserPluginsRoot, "demo")));
        Assert.Empty(pluginStore.Load("demo"));
        Assert.DoesNotContain("demo", harness.Settings.DisabledPlugins);
        Assert.DoesNotContain("demo", harness.Settings.PluginOrder);
        Assert.DoesNotContain(harness.Service.ListAll(), p => p.Id == "demo");
    }

    [Fact]
    public void SaveOrder_ChangesManifestOrder()
    {
        using var harness = new Harness();
        harness.Service.ImportZip(harness.CreateDemoZip());

        harness.Service.SaveOrder(new[] { "demo", "clock" });

        Assert.Equal(new[] { "demo", "clock" }, harness.Service.ListAll().Select(p => p.Id));
    }

    [Fact]
    public void SetEnabled_TogglesDisabledStatePersistsAndRefreshes()
    {
        using var harness = new Harness();
        var before = harness.RefreshCount;

        // 禁用：写入 DisabledPlugins、落盘并刷新仪表盘。
        Assert.True(harness.Service.SetEnabled("clock", false));
        Assert.Contains("clock", harness.Settings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        Assert.True(harness.RefreshCount > before);
        Assert.Contains("clock", new SettingsStore(harness.SettingsFile).Load().DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        // 重复禁用：幂等无副作用。
        var afterDisable = harness.RefreshCount;
        Assert.False(harness.Service.SetEnabled("clock", false));
        Assert.Equal(afterDisable, harness.RefreshCount);

        // 启用：从 DisabledPlugins 移除、落盘并刷新。
        Assert.True(harness.Service.SetEnabled("clock", true));
        Assert.DoesNotContain("clock", harness.Settings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        Assert.True(harness.RefreshCount > afterDisable);
        Assert.DoesNotContain("clock", new SettingsStore(harness.SettingsFile).Load().DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        // 重复启用：幂等无副作用。
        var afterEnable = harness.RefreshCount;
        Assert.False(harness.Service.SetEnabled("clock", true));
        Assert.Equal(afterEnable, harness.RefreshCount);
    }

    [Fact]
    public void SetEnabled_UnknownPlugin_ReturnsFalseWithoutMutating()
    {
        using var harness = new Harness();
        var before = harness.RefreshCount;

        Assert.False(harness.Service.SetEnabled("does-not-exist", false));
        Assert.Empty(harness.Settings.DisabledPlugins);
        Assert.Equal(before, harness.RefreshCount);
    }

    [Fact]
    public void ListDisabled_ListsOnlyDisabledPlugins()
    {
        using var harness = new Harness();

        Assert.Empty(harness.Service.ListDisabled());

        harness.Service.SetEnabled("clock", false);

        var disabled = harness.Service.ListDisabled();
        Assert.Contains(disabled, p => p.Id == "clock");
        Assert.DoesNotContain(disabled, p => p.Id == "demo");

        harness.Service.SetEnabled("clock", true);
        Assert.Empty(harness.Service.ListDisabled());
    }

    [Fact]
    public void SetEnabled_WithSettingsMutator_UpdatesLiveSettingsAndDisk()
    {
        using var harness = new Harness();
        var store = new SettingsStore(harness.SettingsFile);
        var live = store.Load();
        var mutator = new SettingsMutator(live, store);
        var service = new PluginService(
            harness.UserPluginsRoot,
            harness.TempRoot,
            store,
            live,
            new PluginSettingsStore(harness.PluginSettingsRoot),
            harness.Sources,
            _ => { },
            () => { },
            settingsMutator: mutator);

        Assert.True(service.SetEnabled("clock", false));
        Assert.Contains("clock", live.DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("clock", store.Load().DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        Assert.True(service.SetEnabled("clock", true));
        Assert.DoesNotContain("clock", live.DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("clock", store.Load().DisabledPlugins, StringComparer.OrdinalIgnoreCase);
    }
}
