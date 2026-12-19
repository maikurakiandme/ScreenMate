using System.Text.Json;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>插件规范（docs/design/42）的解析/校验/存储回归网。</summary>
public class PluginStandardTests
{
    private const string MinimalManifest =
        """{ "id": "demo", "name": "示例", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""";

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"screenmate-plugin-std-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Manifest_FullStandardFields_ParseAndNormalize()
    {
        const string json = """
        {
          "id": "clock",
          "name": "时钟",
          "version": "1.2.3",
          "apiVersion": 1,
          "entry": "index.js",
          "style": "style.css",
          "description": "副屏时钟",
          "author": "ScreenMate",
          "homepage": "https://example.com/clock",
          "license": "MIT",
          "category": "time",
          "tags": ["clock", "time"],
          "minAppVersion": "1.10.0",
          "iconGlyph": "E823",
          "size": { "w": 2, "h": 1 },
          "minSize": { "w": 120, "h": 80 },
          "permissions": ["time", "time"],
          "settings": [
            { "key": "format24h", "type": "boolean", "label": "24 小时制", "default": true },
            { "key": "label", "type": "string", "label": "标签" },
            { "key": "interval", "type": "number", "label": "间隔", "default": 5 },
            { "key": "unit", "type": "select", "label": "单位", "options": ["C", "F"] }
          ]
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        Assert.Equal("ScreenMate", manifest.Author);
        Assert.Equal("https://example.com/clock", manifest.Homepage);
        Assert.Equal("MIT", manifest.License);
        Assert.Equal("time", manifest.Category);
        Assert.Equal(new[] { "clock", "time" }, manifest.Tags);
        Assert.Equal("1.10.0", manifest.MinAppVersion);
        Assert.Equal(new[] { "time" }, manifest.Permissions);
        Assert.Equal(4, manifest.Settings.Count);

        // 设置项缺省 default 时按类型归一化（string="" / select=第一个选项）。
        Assert.Equal(string.Empty, manifest.Settings[1].Default.GetString());
        Assert.Equal("C", manifest.Settings[3].Default.GetString());
    }

    [Fact]
    public void Manifest_SecretUrlPrefixes_ReadFromSecretItem_NotRoot()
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
              "label": "MiniMax",
              "hosts": ["www.minimax.cn"],
              "urlPrefixes": ["https://www.minimax.cn/v1/token_plan/"]
            },
            {
              "key": "otherKey",
              "label": "其它",
              "hosts": ["api.example.com"]
            }
          ]
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        Assert.Equal(2, manifest.Secrets.Count);
        Assert.Equal(
            new[] { "https://www.minimax.cn/v1/token_plan/" },
            manifest.Secrets[0].EffectiveUrlPrefixes);
        Assert.Empty(manifest.Secrets[1].EffectiveUrlPrefixes);
    }

    [Theory]
    [InlineData("""{ "id": "Bad_ID", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""", "id")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0", "apiVersion": 1, "entry": "index.js" }""", "version")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "../escape.js" }""", "entry")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "style": "/abs.css" }""", "style")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "permissions": ["root"] }""", "能力")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "size": { "w": 9, "h": 1 } }""", "size.w")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "category": "nope" }""", "category")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "iconGlyph": "XYZ" }""", "iconGlyph")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "homepage": "http://example.com" }""", "homepage")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "minAppVersion": "v1" }""", "minAppVersion")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "settings": [{ "key": "a", "type": "date" }] }""", "类型")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "settings": [{ "key": "a", "type": "select", "options": ["x"], "default": "y" }] }""", "default")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "settings": [{ "key": "a", "type": "boolean" }, { "key": "a", "type": "string" }] }""", "重复")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "secrets": [{ "key": "k" }] }""", "hosts")]
    public void Manifest_InvalidFields_AreRejected(string json, string expectedMessagePart)
    {
        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
        Assert.Contains(expectedMessagePart, ex.Message);
    }

    [Fact]
    public void Manifest_ValidSecretWithoutUrlPrefixes_StillLoads()
    {
        // 兼容旧插件：没声明前缀时回退域名级判定（前缀是收紧项，不是拒载项）。
        const string json = """
        {
          "id": "legacy", "name": "旧插件", "version": "1.0.0", "apiVersion": 1, "entry": "index.js",
          "permissions": ["net"],
          "secrets": [{ "key": "apiKey", "label": "Key", "hosts": ["api.example.com"] }]
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        var secret = Assert.Single(manifest.Secrets);
        Assert.Empty(secret.EffectiveUrlPrefixes);
        Assert.Equal(new[] { "api.example.com" }, secret.Hosts);
    }

    [Fact]
    public void Manifest_SecretAuthDefaultsAndOverrides()
    {
        const string json = """
        {
          "id": "token-usage", "name": "Token 用量", "version": "2.0.0", "apiVersion": 1, "entry": "index.js",
          "permissions": ["net"],
          "secrets": [
            {
              "key": "defaultKey", "label": "默认", "hosts": ["api.example.com"],
              "urlPrefixes": ["https://api.example.com/"]
            },
            {
              "key": "glmKey", "label": "GLM", "hosts": ["open.bigmodel.cn"],
              "authHeader": "Authorization", "authPrefix": ""
            }
          ]
        }
        """;

        var manifest = PluginManifestParser.Parse(json);

        Assert.Equal("Authorization", manifest.Secrets[0].EffectiveAuthHeader);
        Assert.Equal("Bearer ", manifest.Secrets[0].EffectiveAuthPrefix);
        // GLM：用量接口把 Key 直接放在 Authorization 头里，不能带 Bearer 前缀。
        Assert.Equal("Authorization", manifest.Secrets[1].EffectiveAuthHeader);
        Assert.Equal(string.Empty, manifest.Secrets[1].EffectiveAuthPrefix);
    }

    [Theory]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "secrets": [{ "key": "k", "label": "l", "hosts": ["a.example.com"], "authHeader": "Bad Header" }] }""", "authHeader")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "secrets": [{ "key": "k", "label": "l", "hosts": ["a.example.com"], "authPrefix": "Bearer\nX" }] }""", "authPrefix")]
    [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "secrets": [{ "key": "k", "label": "l", "hosts": ["a.example.com"], "authPrefix": "123456789012345678901234567890123" }] }""", "authPrefix")]
    public void Manifest_InvalidSecretAuthFields_AreRejected(string json, string expectedMessagePart)
    {
        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(json));
        Assert.Contains(expectedMessagePart, ex.Message);
    }

    [Fact]
    public void Loader_SkipsPluginWhenHostVersionIsTooOld()
    {
        var root = TempDir();
        try
        {
            WritePlugin(root, "future", """
            { "id": "future", "name": "未来插件", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "minAppVersion": "2.0.0" }
            """);
            WritePlugin(root, "ok", """
            { "id": "ok", "name": "当前可用", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "minAppVersion": "1.18.0" }
            """);

            var logs = new List<string>();
            var loader = new PluginLoader(
                new PluginSettingsStore(Path.Combine(root, "settings")),
                log: logs.Add,
                hostVersion: "1.18.3-dev");

            var plugins = loader.Load(new[] { new PluginSource("https://screenmate.local/plugins", root) });

            Assert.Equal("ok", Assert.Single(plugins).Id);
            Assert.Contains(logs, line => line.Contains("future") && line.Contains("2.0.0"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Loader_ExposesMetadataToDescriptor()
    {
        var root = TempDir();
        try
        {
            WritePlugin(root, "meta", """
            {
              "id": "meta", "name": "元信息", "version": "1.0.0", "apiVersion": 1, "entry": "index.js",
              "author": "yumess", "license": "MIT", "category": "other", "tags": ["demo"],
              "homepage": "https://example.com", "description": "带完整元信息"
            }
            """);

            var loader = new PluginLoader(new PluginSettingsStore(Path.Combine(root, "settings")));
            var plugin = Assert.Single(loader.Load(new[] { new PluginSource("https://screenmate.local/plugins", root) }));

            Assert.Equal("yumess", plugin.Author);
            Assert.Equal("MIT", plugin.License);
            Assert.Equal("other", plugin.Category);
            Assert.Equal(new[] { "demo" }, plugin.Tags);
            Assert.Equal("https://example.com", plugin.Homepage);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Installer_RejectsForbiddenExecutableFile()
    {
        var root = TempDir();
        try
        {
            var source = Path.Combine(root, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "manifest.json"), MinimalManifest);
            File.WriteAllText(Path.Combine(source, "index.js"), "// demo");
            File.WriteAllText(Path.Combine(source, "tool.exe"), "MZ");

            var installer = new PluginInstaller(
                Path.Combine(root, "user-plugins"),
                Path.Combine(root, "tmp"));

            var result = installer.InstallFromDirectory(source);

            Assert.False(result.Success);
            Assert.Contains("不允许的文件类型", result.Message);
            Assert.Contains("tool.exe", result.Message);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Storage_SetGetRemove_PersistsAcrossInstances()
    {
        var root = TempDir();
        try
        {
            var store = new PluginStorageStore(root);
            store.Set("weather", "cache", JsonSerializer.SerializeToElement(new { city = "北京", temp = 21 }));

            var reloaded = new PluginStorageStore(root);
            var value = reloaded.Get("weather", "cache");
            Assert.NotNull(value);
            Assert.Equal("北京", value!.Value.GetProperty("city").GetString());

            // 插件之间互相隔离。
            Assert.Null(reloaded.Get("other", "cache"));

            Assert.True(reloaded.Remove("weather", "cache"));
            Assert.Null(reloaded.Get("weather", "cache"));
            Assert.False(reloaded.Remove("weather", "cache"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("../evil")]
    [InlineData("有中文")]
    [InlineData("a b")]
    public void Storage_InvalidKey_IsRejected(string key)
    {
        var root = TempDir();
        try
        {
            var store = new PluginStorageStore(root);
            Assert.False(PluginStorageStore.IsValidKey(key));
            Assert.Throws<InvalidOperationException>(() =>
                store.Set("demo", key, JsonSerializer.SerializeToElement("x")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Storage_EnforcesValueAndTotalSizeLimits()
    {
        var root = TempDir();
        try
        {
            var store = new PluginStorageStore(root);

            var big = JsonSerializer.SerializeToElement(new string('x', PluginStorageStore.MaxValueBytes));
            var valueEx = Assert.Throws<InvalidOperationException>(() => store.Set("demo", "big", big));
            Assert.Contains("存储值过大", valueEx.Message);

            // 单值合法但累计超上限：写满几个 16KB 值后触发总量上限。
            var chunk = JsonSerializer.SerializeToElement(new string('x', 14 * 1024));
            Assert.Throws<InvalidOperationException>(() =>
            {
                for (var i = 0; i < 20; i++)
                {
                    store.Set("demo", "k" + i, chunk);
                }
            });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Storage_CorruptFile_TreatedAsEmpty_AndDeleteRemovesFile()
    {
        var root = TempDir();
        try
        {
            var store = new PluginStorageStore(root);
            store.Set("demo", "k", JsonSerializer.SerializeToElement(1));
            File.WriteAllText(Path.Combine(root, "demo.json"), "{ not json");

            Assert.Null(store.Get("demo", "k"));

            store.Delete("demo");
            Assert.False(File.Exists(Path.Combine(root, "demo.json")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void WritePlugin(string root, string id, string manifestJson)
    {
        var dir = Path.Combine(root, id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifestJson);
    }
}
