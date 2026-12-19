using System.Text.Json;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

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
    public void Manifest_ParsesSettingDescriptionAndOptionLabels()
    {
        const string json = """
        {
          "id": "weather",
          "name": "天气",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "settings": [
            {
              "key": "unit",
              "type": "select",
              "label": "温度单位",
              "description": "卡片里温度的显示单位。",
              "default": "C",
              "options": ["C", "F"],
              "optionLabels": { "C": "摄氏度（°C）", "F": "华氏度（°F）" }
            }
          ]
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        var setting = Assert.Single(manifest.Settings);
        Assert.Equal("卡片里温度的显示单位。", setting.Description);
        Assert.Equal("摄氏度（°C）", setting.OptionLabel("C"));
        Assert.Equal("华氏度（°F）", setting.OptionLabel("F"));
        Assert.Equal("C", setting.Default.GetString());
    }

    [Fact]
    public void Manifest_OptionLabelFallsBackToValueWhenMissing()
    {
        const string json = """
        {
          "id": "weather",
          "name": "天气",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "settings": [
            { "key": "unit", "type": "select", "label": "温度单位", "default": "C", "options": ["C", "F"], "optionLabels": { "F": "华氏度" } }
          ]
        }
        """;

        var setting = Assert.Single(PluginManifestParser.Parse(json).Settings);

        Assert.Equal("C", setting.OptionLabel("C"));
        Assert.Equal("华氏度", setting.OptionLabel("F"));
    }

    [Fact]
    public void Manifest_OptionLabelsWithUnknownOption_IsRejected()
    {
        const string json = """
        {
          "id": "weather",
          "name": "天气",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "settings": [
            { "key": "unit", "type": "select", "label": "温度单位", "default": "C", "options": ["C", "F"], "optionLabels": { "K": "开尔文" } }
          ]
        }
        """;

        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
        Assert.Contains("optionLabels", ex.Message);
    }

    [Fact]
    public void Manifest_OptionLabelsOnNonSelect_IsRejected()
    {
        const string json = """
        {
          "id": "weather",
          "name": "天气",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "settings": [
            { "key": "animate", "type": "boolean", "label": "动画", "default": true, "optionLabels": { "true": "开" } }
          ]
        }
        """;

        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
        Assert.Contains("optionLabels", ex.Message);
    }

    [Fact]
    public void Manifest_SettingDescriptionTooLong_IsRejected()
    {
        var description = new string('长', PluginStandard.MaxSettingDescriptionLength + 1);
        var json = $$"""
        {
          "id": "weather",
          "name": "天气",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "settings": [
            { "key": "note", "type": "string", "label": "备注", "description": "{{description}}", "default": "" }
          ]
        }
        """;

        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
        Assert.Contains("description", ex.Message);
    }

    [Fact]
    public void Manifest_ParsesOptionalMinSize()
    {
        const string json = """
        {
          "id": "weather",
          "name": "天气",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "minSize": { "w": 160, "h": 96 }
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        Assert.Equal(160, manifest.MinWidth);
        Assert.Equal(96, manifest.MinHeight);
    }

    [Fact]
    public void Manifest_MinSizeDefaultsToZeroWhenAbsent()
    {
        const string json = """{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""";

        var manifest = PluginManifestParser.Parse(json);

        Assert.Equal(0, manifest.MinWidth);
        Assert.Equal(0, manifest.MinHeight);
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
    public void Manifest_ParsesDeclaredSecrets()
    {
        const string json = """
        {
          "id": "token-usage",
          "name": "Token 用量",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "permissions": ["net"],
          "secrets": [
            {
              "key": "minimaxKey",
              "label": "MiniMax 订阅 Key",
              "description": "M Plan 套餐详情页里的订阅 Key。",
              "consoleUrl": "https://platform.minimax.cn/console/plan",
              "probeUrl": "https://www.minimax.cn/v1/token_plan/remains",
              "hosts": ["www.minimax.cn", "api.minimax.cn"]
            },
            {
              "key": "mimoKey",
              "label": "MiMo Key",
              "consoleUrls": [
                { "label": "控制台", "url": "https://platform.xiaomimimo.com/#/console/plan-manage" }
              ],
              "hosts": ["token-plan-cn.xiaomimimo.com"]
            }
          ]
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        Assert.Equal(2, manifest.Secrets.Count);

        var minimax = manifest.Secrets[0];
        Assert.Equal("minimaxKey", minimax.Key);
        Assert.Equal("MiniMax 订阅 Key", minimax.Label);
        Assert.Equal("M Plan 套餐详情页里的订阅 Key。", minimax.Description);
        Assert.Equal("https://www.minimax.cn/v1/token_plan/remains", minimax.ProbeUrl);
        Assert.Equal(new[] { "www.minimax.cn", "api.minimax.cn" }, minimax.Hosts);
        Assert.Equal("https://platform.minimax.cn/console/plan", Assert.Single(minimax.ConsoleLinks).Url);

        var mimo = manifest.Secrets[1];
        Assert.Equal("控制台", Assert.Single(mimo.ConsoleLinks).Label);
        Assert.Null(mimo.ProbeUrl);
        Assert.Null(mimo.Description);
    }

    [Fact]
    public void Manifest_SecretDescriptionTooLong_Throws()
    {
        var description = new string('说', PluginStandard.MaxSecretDescriptionLength + 1);
        var json = $$"""
        {
          "id": "token-usage",
          "name": "Token 用量",
          "version": "1.0.0",
          "apiVersion": 1,
          "entry": "index.js",
          "secrets": [
            {
              "key": "minimaxKey",
              "label": "MiniMax 订阅 Key",
              "description": "{{description}}",
              "hosts": ["www.minimax.cn"]
            }
          ]
        }
        """;

        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
        Assert.Contains("description", ex.Message);
    }

    [Fact]
    public void Manifest_WithoutSecrets_ParsesEmptyList()
    {
        const string json = """
        { "id": "clock", "name": "时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
        """;

        var manifest = PluginManifestParser.Parse(json);

        Assert.Empty(manifest.Secrets);
    }

    [Fact]
    public void Loader_ExposesDeclaredSecrets()
    {
        var root = CreateTempDir();
        try
        {
            WritePlugin(root, "token-usage", """
            {
              "id": "token-usage", "name": "Token 用量", "version": "1.0.0", "apiVersion": 1, "entry": "index.js",
              "permissions": ["net"],
              "secrets": [{ "key": "minimaxKey", "label": "MiniMax 订阅 Key", "hosts": ["www.minimax.cn"] }]
            }
            """);

            var loader = new PluginLoader(new PluginSettingsStore(Path.Combine(root, "settings")));

            var plugins = loader.Load(new[] { new PluginSource("https://screenmate.local/plugins", root) });

            var plugin = Assert.Single(plugins);
            var secret = Assert.Single(plugin.Secrets);
            Assert.Equal("minimaxKey", secret.Key);
            Assert.Equal(new[] { "www.minimax.cn" }, secret.Hosts);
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
