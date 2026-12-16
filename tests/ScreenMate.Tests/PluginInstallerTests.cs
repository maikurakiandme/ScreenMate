using System.IO.Compression;
using System.Text.Json;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

public class PluginInstallerTests
{
    private const string ValidManifest = """
    { "id": "demo", "name": "示例插件", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
    """;

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"screenmate-install-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string CreatePluginDir(string root, string id, string manifest = ValidManifest, bool withEntry = true)
    {
        var dir = Path.Combine(root, id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest);
        if (withEntry)
        {
            File.WriteAllText(Path.Combine(dir, "index.js"), "// demo");
        }

        return dir;
    }

    private static string CreateZip(string path, params (string Name, string Content)[] entries)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream);
            writer.Write(content);
        }

        return path;
    }

    [Fact]
    public void InstallFromZip_CopiesPluginIntoUserPluginsRoot()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var staging = Path.Combine(root, "tmp");
            var zip = CreateZip(
                Path.Combine(root, "demo.zip"),
                ("manifest.json", ValidManifest),
                ("index.js", "// demo"));

            var installer = new PluginInstaller(userRoot, staging);
            var result = installer.InstallFromZip(zip);

            Assert.True(result.Success, result.Message);
            Assert.Equal("demo", result.PluginId);
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "manifest.json")));
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "index.js")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstallFromZip_AcceptsPackageWithExtraFolderLayer()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var zip = CreateZip(
                Path.Combine(root, "demo.zip"),
                ("demo/manifest.json", ValidManifest),
                ("demo/index.js", "// demo"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip);

            Assert.True(result.Success, result.Message);
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "index.js")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstallFromZip_RejectsPathTraversalEntry()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var zip = CreateZip(
                Path.Combine(root, "evil.zip"),
                ("manifest.json", ValidManifest),
                ("index.js", "// demo"),
                ("../escaped.txt", "boom"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip);

            Assert.False(result.Success);
            Assert.False(File.Exists(Path.Combine(root, "escaped.txt")));
            Assert.False(Directory.Exists(Path.Combine(userRoot, "demo")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstallFromZip_RejectsUnsupportedApiVersion()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var zip = CreateZip(
                Path.Combine(root, "old.zip"),
                ("manifest.json", """{ "id": "demo", "name": "x", "version": "1.0.0", "apiVersion": 99, "entry": "index.js" }"""),
                ("index.js", "// demo"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip);

            Assert.False(result.Success);
            Assert.Contains("apiVersion", result.Message);
            Assert.False(Directory.Exists(Path.Combine(userRoot, "demo")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstallFromZip_RejectsMissingEntryFile()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var zip = CreateZip(Path.Combine(root, "demo.zip"), ("manifest.json", ValidManifest));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip);

            Assert.False(result.Success);
            Assert.False(Directory.Exists(Path.Combine(userRoot, "demo")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstallFromZip_RejectsPackageWithMultiplePlugins()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var zip = CreateZip(
                Path.Combine(root, "two.zip"),
                ("a/manifest.json", """{ "id": "a", "name": "a", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }"""),
                ("a/index.js", "// a"),
                ("b/manifest.json", """{ "id": "b", "name": "b", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }"""),
                ("b/index.js", "// b"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip);

            Assert.False(result.Success);
            Assert.False(Directory.Exists(Path.Combine(userRoot, "a")));
            Assert.False(Directory.Exists(Path.Combine(userRoot, "b")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstallFromZip_RejectsDuplicatePluginId()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            CreatePluginDir(userRoot, "demo");

            var zip = CreateZip(
                Path.Combine(root, "demo.zip"),
                ("manifest.json", ValidManifest),
                ("index.js", "// demo"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip);

            Assert.False(result.Success);
            Assert.Contains("已存在", result.Message);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstallFromDirectory_CopiesPluginIntoUserPluginsRoot()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var source = CreatePluginDir(Path.Combine(root, "source"), "demo");

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromDirectory(source);

            Assert.True(result.Success, result.Message);
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "manifest.json")));
            Assert.True(File.Exists(Path.Combine(source, "manifest.json"))); // 原目录保留
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Uninstall_RemovesPluginDirectory()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            CreatePluginDir(userRoot, "demo");

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var ok = installer.Uninstall("demo", out var message);

            Assert.True(ok, message);
            Assert.False(Directory.Exists(Path.Combine(userRoot, "demo")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Uninstall_WithInvalidId_IsRejected()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            Directory.CreateDirectory(userRoot);

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var ok = installer.Uninstall("../outside", out var message);

            Assert.False(ok);
            Assert.Contains("非法", message);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Loader_FollowsConfiguredOrder()
    {
        var root = CreateTempDir();
        try
        {
            foreach (var id in new[] { "alpha", "beta", "gamma" })
            {
                CreatePluginDir(root, id, $$"""{ "id": "{{id}}", "name": "{{id}}", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""");
            }

            var loader = new PluginLoader(
                new PluginSettingsStore(Path.Combine(root, "settings")),
                null,
                null,
                new[] { "gamma", "alpha" });

            var plugins = loader.Load(new[] { new PluginSource("https://screenmate.local/plugins", root) });

            Assert.Equal(new[] { "gamma", "alpha", "beta" }, plugins.Select(p => p.Id));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Loader_MarksBuiltinPlugins()
    {
        var root = CreateTempDir();
        try
        {
            CreatePluginDir(root, "clock", """{ "id": "clock", "name": "时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""");

            var loader = new PluginLoader(new PluginSettingsStore(Path.Combine(root, "settings")));
            var plugins = loader.Load(new[]
            {
                new PluginSource("https://screenmate.local/plugins", root, IsBuiltIn: true),
            });

            Assert.True(Assert.Single(plugins).IsBuiltIn);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Install_WithReservedBuiltInId_IsRejected()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            var staging = Path.Combine(root, "tmp");
            var source = CreatePluginDir(
                root,
                "token-usage",
                """{ "id": "token-usage", "name": "冒充内置", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""");

            var installer = new PluginInstaller(userRoot, staging, reservedIds: new[] { "token-usage" });

            var result = installer.InstallFromDirectory(source);

            Assert.False(result.Success);
            Assert.Contains("保留 id", result.Message);
            Assert.False(Directory.Exists(Path.Combine(userRoot, "token-usage")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void PluginSettingsStore_Delete_RemovesSettingsFile()
    {
        var root = CreateTempDir();
        try
        {
            var store = new PluginSettingsStore(Path.Combine(root, "settings"));
            store.Save("demo", new Dictionary<string, JsonElement>
            {
                ["format24h"] = JsonSerializer.SerializeToElement(true),
            });

            store.Delete("demo");

            Assert.Empty(store.Load("demo"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ---- 市场安装 / 升级（docs/research/11 §四）------------------------------------

    private const string DemoManifestV2 = """
    { "id": "demo", "name": "示例插件", "version": "2.0.0", "apiVersion": 1, "entry": "index.js" }
    """;

    [Fact]
    public void Upgrade_ReplacesExistingPluginAndRemovesOldFiles()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            CreatePluginDir(userRoot, "demo");
            File.WriteAllText(Path.Combine(userRoot, "demo", "old-only.txt"), "old");

            var zip = CreateZip(
                Path.Combine(root, "demo-v2.zip"),
                ("manifest.json", DemoManifestV2),
                ("index.js", "// v2"),
                ("new-only.txt", "new"));
            var sha = PluginPackageHash.ComputeSha256(zip);

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip, new PluginInstallOptions(
                ReplaceExisting: true,
                ExpectedPluginId: "demo",
                ExpectedVersion: "2.0.0",
                ExpectedSha256: sha));

            Assert.True(result.Success, result.Message);
            Assert.Equal("2.0.0", result.Version);
            Assert.Contains("2.0.0", File.ReadAllText(Path.Combine(userRoot, "demo", "manifest.json")));
            Assert.False(File.Exists(Path.Combine(userRoot, "demo", "old-only.txt")));
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "new-only.txt")));
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "index.js")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Upgrade_RejectsSha256MismatchBeforeTouchingExisting()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            CreatePluginDir(userRoot, "demo");
            var zip = CreateZip(
                Path.Combine(root, "demo-v2.zip"),
                ("manifest.json", DemoManifestV2),
                ("index.js", "// v2"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip, new PluginInstallOptions(
                ReplaceExisting: true,
                ExpectedPluginId: "demo",
                ExpectedSha256: new string('0', 64)));

            Assert.False(result.Success);
            Assert.Contains("sha256", result.Message);
            Assert.Contains("1.0.0", File.ReadAllText(Path.Combine(userRoot, "demo", "manifest.json")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("other", "2.0.0")]
    [InlineData("demo", "9.9.9")]
    public void Upgrade_RejectsExpectedIdOrVersionMismatch(string expectedId, string expectedVersion)
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            CreatePluginDir(userRoot, "demo");
            var zip = CreateZip(
                Path.Combine(root, "demo-v2.zip"),
                ("manifest.json", DemoManifestV2),
                ("index.js", "// v2"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip, new PluginInstallOptions(
                ReplaceExisting: true,
                ExpectedPluginId: expectedId,
                ExpectedVersion: expectedVersion));

            Assert.False(result.Success);
            Assert.Contains("1.0.0", File.ReadAllText(Path.Combine(userRoot, "demo", "manifest.json")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Upgrade_FailureAfterSwap_RollsBackToOldVersion()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            CreatePluginDir(userRoot, "demo");
            File.WriteAllText(Path.Combine(userRoot, "demo", "old-only.txt"), "old");
            var zip = CreateZip(
                Path.Combine(root, "demo-v2.zip"),
                ("manifest.json", DemoManifestV2),
                ("index.js", "// v2"),
                ("new-only.txt", "new"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"))
            {
                AfterSwapForTest = _ => throw new IOException("模拟换新后的 IO 失败"),
            };
            var result = installer.InstallFromZip(zip, new PluginInstallOptions(
                ReplaceExisting: true,
                ExpectedPluginId: "demo",
                ExpectedVersion: "2.0.0"));

            Assert.False(result.Success);
            Assert.Contains("回滚", result.Message);
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "manifest.json")));
            Assert.Contains("1.0.0", File.ReadAllText(Path.Combine(userRoot, "demo", "manifest.json")));
            Assert.True(File.Exists(Path.Combine(userRoot, "demo", "old-only.txt")));
            Assert.False(File.Exists(Path.Combine(userRoot, "demo", "new-only.txt")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void WithoutReplaceExisting_StillRejectsDuplicateInstall()
    {
        var root = CreateTempDir();
        try
        {
            var userRoot = Path.Combine(root, "user-plugins");
            CreatePluginDir(userRoot, "demo");
            var zip = CreateZip(
                Path.Combine(root, "demo-v2.zip"),
                ("manifest.json", DemoManifestV2),
                ("index.js", "// v2"));

            var installer = new PluginInstaller(userRoot, Path.Combine(root, "tmp"));
            var result = installer.InstallFromZip(zip);

            Assert.False(result.Success);
            Assert.Contains("已存在", result.Message);
            Assert.Contains("1.0.0", File.ReadAllText(Path.Combine(userRoot, "demo", "manifest.json")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
