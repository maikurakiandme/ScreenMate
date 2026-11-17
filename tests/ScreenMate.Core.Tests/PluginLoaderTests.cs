using System.Text.Json;
using ScreenMate.Plugins;

namespace ScreenMate.Core.Tests;

public class PluginLoaderTests
{
    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"screenmate-plugins-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WritePlugin(string root, string id, string manifestJson)
    {
        var dir = Path.Combine(root, id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifestJson);
    }

    [Fact]
    public void Manifest_ParsesDeclaredFields()
    {
        const string json = """
        {
          "id": "clock",
          "name": "时钟",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "style": "style.css",
          "size": { "w": 2, "h": 1 },
          "permissions": ["time"],
          "settings": [{ "key": "format24h", "type": "boolean", "label": "24 小时制", "default": true }]
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        Assert.Equal("clock", manifest.Id);
        Assert.Equal("时钟", manifest.Name);
        Assert.Equal("index.js", manifest.Entry);
        Assert.Equal("style.css", manifest.Style);
        Assert.Equal(2, manifest.Width);
        Assert.Equal(1, manifest.Height);
        Assert.Equal(new[] { "time" }, manifest.Permissions);
        var setting = Assert.Single(manifest.Settings);
        Assert.Equal("format24h", setting.Key);
        Assert.True(setting.Default.GetBoolean());
    }

    [Fact]
    public void Manifest_WithUnsupportedApiVersion_IsRejected()
    {
        const string json = """
        { "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 99, "entry": "index.js" }
        """;

        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
        Assert.Contains("apiVersion", ex.Message);
    }

    [Fact]
    public void Manifest_MissingRequiredField_IsRejected()
    {
        const string json = """{ "id": "x", "name": "x", "apiVersion": 1 }""";

        Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
    }

    [Fact]
    public void Loader_LoadsPluginAndBuildsUrls()
    {
        var root = CreateTempDir();
        try
        {
            WritePlugin(root, "clock", """
            { "id": "clock", "name": "时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "style": "style.css", "size": { "w": 2, "h": 1 } }
            """);

            var loader = new PluginLoader(new PluginSettingsStore(Path.Combine(root, "settings")));

            var plugins = loader.Load(new[] { new PluginSource("https://screenmate.local/plugins", root) });

            var plugin = Assert.Single(plugins);
            Assert.Equal("clock", plugin.Id);
            Assert.Equal("https://screenmate.local/plugins/clock/", plugin.BaseUrl);
            Assert.Equal("https://screenmate.local/plugins/clock/index.js", plugin.EntryUrl);
            Assert.Equal("https://screenmate.local/plugins/clock/style.css", plugin.StyleUrl);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Loader_SkipsPluginWithBrokenManifest()
    {
        var root = CreateTempDir();
        try
        {
            WritePlugin(root, "broken", "{ 这不是合法 JSON ");
            WritePlugin(root, "clock", """
            { "id": "clock", "name": "时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
            """);

            var loader = new PluginLoader(new PluginSettingsStore(Path.Combine(root, "settings")));

            var plugins = loader.Load(new[] { new PluginSource("https://screenmate.local/plugins", root) });

            Assert.Equal("clock", Assert.Single(plugins).Id);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Loader_MergesStoredSettingsOverManifestDefaults()
    {
        var root = CreateTempDir();
        try
        {
            WritePlugin(root, "clock", """
            { "id": "clock", "name": "时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js",
              "settings": [{ "key": "format24h", "type": "boolean", "label": "24 小时制", "default": true }] }
            """);

            var settingsRoot = Path.Combine(root, "settings");
            var store = new PluginSettingsStore(settingsRoot);
            store.Save("clock", new Dictionary<string, JsonElement>
            {
                ["format24h"] = JsonSerializer.SerializeToElement(false),
            });

            var loader = new PluginLoader(store);
            var plugins = loader.Load(new[] { new PluginSource("https://screenmate.local/plugins", root) });

            var plugin = Assert.Single(plugins);
            Assert.False(plugin.Settings["format24h"].GetBoolean());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Loader_UserPluginOverridesBuiltinWithSameId()
    {
        var builtinRoot = CreateTempDir();
        var userRoot = CreateTempDir();
        try
        {
            WritePlugin(builtinRoot, "clock", """
            { "id": "clock", "name": "内置时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
            """);
            WritePlugin(userRoot, "clock", """
            { "id": "clock", "name": "我的时钟", "version": "2.0.0", "apiVersion": 1, "entry": "index.js" }
            """);

            var loader = new PluginLoader(new PluginSettingsStore(Path.Combine(builtinRoot, "settings")));
            var plugins = loader.Load(new[]
            {
                new PluginSource("https://screenmate.local/plugins", builtinRoot),
                new PluginSource("https://screenmate.user.local", userRoot),
            });

            var plugin = Assert.Single(plugins);
            Assert.Equal("我的时钟", plugin.Name);
        }
        finally
        {
            Directory.Delete(builtinRoot, true);
            Directory.Delete(userRoot, true);
        }
    }
}
