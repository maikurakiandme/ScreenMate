using ScreenMate.Core.Settings;
using ScreenMate.Plugins;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 示例插件（随包 → 一键安装到用户插件目录）的链路。
/// 方案见 docs/design/16-plugin-supply.md。
/// </summary>
public class PluginExampleTests : IDisposable
{
    private const string ExampleManifest = """
    { "id": "focus-timer", "name": "番茄钟", "icon": "🍅", "description": "专注计时", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
    """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"screenmate-examples-{Guid.NewGuid():N}");
    private readonly string _userPluginsRoot;
    private readonly string _examplesRoot;
    private readonly PluginService _service;
    private readonly AppSettings _settings;
    private int _refreshCount;

    public PluginExampleTests()
    {
        Directory.CreateDirectory(_root);
        _userPluginsRoot = Path.Combine(_root, "user-plugins");
        _examplesRoot = Path.Combine(_root, "examples");
        Directory.CreateDirectory(_userPluginsRoot);
        Directory.CreateDirectory(_examplesRoot);

        var store = new SettingsStore(Path.Combine(_root, "settings.json"));
        _settings = store.Load();

        _service = new PluginService(
            _userPluginsRoot,
            Path.Combine(_root, "tmp"),
            store,
            _settings,
            new PluginSettingsStore(Path.Combine(_root, "plugin-settings")),
            Sources,
            _ => { },
            () => _refreshCount++,
            examplesRoot: _examplesRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    private IEnumerable<PluginSource> Sources()
    {
        yield return new PluginSource("https://screenmate.local/plugins", Path.Combine(_root, "built-in"), IsBuiltIn: true);
        yield return new PluginSource("https://screenmate.user.local", _userPluginsRoot);
    }

    private void WriteExample(string id, string manifest)
    {
        var dir = Path.Combine(_examplesRoot, id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest);
        File.WriteAllText(Path.Combine(dir, "index.js"), "// example");
    }

    [Fact]
    public void ListExamples_没有示例目录_返回空列表()
    {
        var empty = new PluginService(
            _userPluginsRoot,
            Path.Combine(_root, "tmp"),
            new SettingsStore(Path.Combine(_root, "s2.json")),
            _settings,
            new PluginSettingsStore(Path.Combine(_root, "ps2")),
            Sources,
            _ => { },
            () => { },
            examplesRoot: Path.Combine(_root, "不存在的目录"));

        Assert.Empty(empty.ListExamples());
    }

    [Fact]
    public void ListExamples_读出示例的id名称与说明()
    {
        WriteExample("focus-timer", ExampleManifest);

        var examples = _service.ListExamples();

        var example = Assert.Single(examples);
        Assert.Equal("focus-timer", example.Id);
        Assert.Equal("番茄钟", example.Name);
        Assert.Equal("1.0.0", example.Version);
        Assert.Equal("专注计时", example.Description);
        Assert.False(example.Installed);
    }

    [Fact]
    public void ListExamples_manifest坏掉_跳过而不是整体失败()
    {
        WriteExample("focus-timer", ExampleManifest);
        WriteExample("broken", "{ 这不是 JSON");

        var examples = _service.ListExamples();

        Assert.Single(examples);
        Assert.Equal("focus-timer", examples[0].Id);
    }

    [Fact]
    public void InstallExample_装到用户插件目录并出现在插件列表里()
    {
        WriteExample("focus-timer", ExampleManifest);

        var result = _service.InstallExample("focus-timer");

        Assert.True(result.Success, result.Message);
        Assert.True(Directory.Exists(Path.Combine(_userPluginsRoot, "focus-timer")));
        Assert.Contains(_service.ListAll(), p => p.Id == "focus-timer");
        Assert.True(_refreshCount > 0);
    }

    [Fact]
    public void InstallExample_装完标记为已安装()
    {
        WriteExample("focus-timer", ExampleManifest);
        _service.InstallExample("focus-timer");

        var example = Assert.Single(_service.ListExamples());

        Assert.True(example.Installed);
    }

    [Fact]
    public void InstallExample_不存在的示例_失败且不改动插件目录()
    {
        var result = _service.InstallExample("not-here");

        Assert.False(result.Success);
        Assert.Empty(Directory.GetDirectories(_userPluginsRoot));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/b")]
    [InlineData("")]
    public void InstallExample_非法id_拒绝(string exampleId)
    {
        var result = _service.InstallExample(exampleId);

        Assert.False(result.Success);
        Assert.Empty(Directory.GetDirectories(_userPluginsRoot));
    }

    [Fact]
    public void InstallExample_与内置插件同名_被保留id机制拦下()
    {
        // 内置 id 是保留 id：示例不能顶掉内置插件（否则能顶掉它的密钥声明）。
        WriteExample("clock", ExampleManifest.Replace("focus-timer", "clock"));
        var service = new PluginService(
            _userPluginsRoot,
            Path.Combine(_root, "tmp"),
            new SettingsStore(Path.Combine(_root, "s3.json")),
            _settings,
            new PluginSettingsStore(Path.Combine(_root, "ps3")),
            Sources,
            _ => { },
            () => { },
            reservedPluginIds: new[] { "clock" },
            examplesRoot: _examplesRoot);

        var result = service.InstallExample("clock");

        Assert.False(result.Success);
        Assert.Empty(Directory.GetDirectories(_userPluginsRoot));
    }
}
