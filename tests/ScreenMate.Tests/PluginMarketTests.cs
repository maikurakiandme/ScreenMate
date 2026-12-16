using System.IO.Compression;
using System.Text.Json;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>
/// 插件市场：索引解析 / 下架名单 / 过滤与版本规则 / 取数缓存与校验 / 安装→更新→撤下整条链路
/// （docs/research/11-plugin-market.md §三 / §四 / §五）。
/// </summary>
public class PluginMarketTests
{
    private const string ShaA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ShaB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string ShaC = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

    // ---- 索引解析 ---------------------------------------------------------------

    private static string EntryJson(
        string id = "demo",
        string version = "1.2.0",
        string url = "https://github.com/example/ScreenMate-Plugins/releases/download/plugins-latest/demo_plugin-1.2.0.ScreenMate",
        string sha = ShaA,
        int apiVersion = 1,
        string? minAppVersion = null,
        string[]? permissions = null,
        string? category = "time")
    {
        var obj = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["name"] = "示例",
            ["version"] = version,
            ["apiVersion"] = apiVersion,
            ["description"] = "一句话说明",
            ["author"] = "someone",
            ["license"] = "MIT",
            ["category"] = category,
            ["tags"] = new[] { "clock" },
            ["iconGlyph"] = "E121",
            ["permissions"] = permissions ?? new[] { "time" },
            ["size"] = new { w = 1, h = 1 },
            ["url"] = url,
            ["sha256"] = sha,
            ["sizeBytes"] = 1234,
            ["publishedAt"] = "2026-12-16T10:00:00Z",
        };
        if (minAppVersion is not null)
        {
            obj["minAppVersion"] = minAppVersion;
        }

        return JsonSerializer.Serialize(obj);
    }

    private static string IndexJson(params string[] entriesJson)
        => $$"""{ "schemaVersion": 1, "generatedAt": "2026-12-16T10:00:00Z", "plugins": [ {{string.Join(",", entriesJson)}} ] }""";

    [Fact]
    public void Parse_ValidIndex_ParsesAllFields()
    {
        var result = MarketIndexParser.Parse(IndexJson(EntryJson()));

        var plugin = Assert.Single(result.Plugins);
        Assert.Empty(result.Rejected);
        Assert.Equal("demo", plugin.Id);
        Assert.Equal("1.2.0", plugin.Version);
        Assert.Equal(ShaA, plugin.Sha256);
        Assert.Equal(new[] { "time" }, plugin.Permissions);
        Assert.Equal("time", plugin.Category);
        Assert.Equal("E121", plugin.IconGlyph);
        Assert.Equal(1, plugin.Width);
        Assert.Equal(1, plugin.Height);
        Assert.Equal(1234, plugin.SizeBytes);
    }

    [Fact]
    public void Parse_RejectsBadEntryButKeepsGoodOnes()
    {
        var result = MarketIndexParser.Parse(IndexJson(
            EntryJson(id: "good1"),
            EntryJson(id: "bad-url", url: "http://example.com/x.ScreenMate"),
            EntryJson(id: "bad-sha", sha: "xyz"),
            EntryJson(id: "bad-version", version: "1.2"),
            EntryJson(id: "bad-perm", permissions: new[] { "shell" }),
            EntryJson(id: "bad-category", category: "unknown"),
            "42",
            EntryJson(id: "good2")));

        Assert.Equal(new[] { "good1", "good2" }, result.Plugins.Select(p => p.Id));
        Assert.Equal(6, result.Rejected.Count);
        Assert.Contains(result.Rejected, r => r.Contains("bad-url") && r.Contains("https"));
        Assert.Contains(result.Rejected, r => r.Contains("bad-sha") && r.Contains("sha256"));
        Assert.Contains(result.Rejected, r => r.Contains("bad-version") && r.Contains("版本"));
        Assert.Contains(result.Rejected, r => r.Contains("bad-perm") && r.Contains("permissions"));
    }

    [Fact]
    public void Parse_DuplicateId_KeepsFirst()
    {
        var result = MarketIndexParser.Parse(IndexJson(
            EntryJson(id: "demo", version: "1.0.0"),
            EntryJson(id: "demo", version: "2.0.0")));

        var plugin = Assert.Single(result.Plugins);
        Assert.Equal("1.0.0", plugin.Version);
        Assert.Contains(result.Rejected, r => r.Contains("重复"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "schemaVersion": 2, "plugins": [] }""")]
    [InlineData("""{ "schemaVersion": 1 }""")]
    public void Parse_InvalidDocument_Throws(string json)
    {
        Assert.Throws<MarketIndexException>(() => MarketIndexParser.Parse(json));
    }

    // ---- 下架名单 ---------------------------------------------------------------

    [Fact]
    public void Blocklist_MatchesIdAndExactVersion()
    {
        var blocklist = PluginBlocklist.Parse("""
        {
          "schemaVersion": 1,
          "blocked": [
            { "id": "evil", "reason": "恶意代码" },
            { "id": "demo", "version": "1.1.0", "reason": "有 bug" }
          ]
        }
        """);

        Assert.True(blocklist.IsBlocked("evil", "0.0.1"));
        Assert.True(blocklist.IsIdBlocked("evil"));
        Assert.True(blocklist.IsBlocked("demo", "1.1.0"));
        Assert.False(blocklist.IsBlocked("demo", "1.0.0"));
        Assert.False(blocklist.IsBlocked("demo", null));
        Assert.False(blocklist.IsBlocked("other", "1.0.0"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "schemaVersion": 1 }""")]
    [InlineData("""{ "schemaVersion": 1, "blocked": [ { "version": "1.0.0" } ] }""")]
    public void Blocklist_InvalidDocument_Throws(string json)
    {
        Assert.Throws<MarketIndexException>(() => PluginBlocklist.Parse(json));
    }

    // ---- 版本与过滤规则 -----------------------------------------------------------

    [Theory]
    [InlineData("1.2.0", "1.1.9", true)]
    [InlineData("1.2.0", "1.2.0", false)]
    [InlineData("1.2.0", "1.2.1", false)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("2.0.0-beta.1", "1.9.9", false)]
    [InlineData("1.2.0", "not-a-version", false)]
    [InlineData("not-a-version", "1.0.0", false)]
    public void Rules_IsNewerVersion(string candidate, string installed, bool expected)
    {
        Assert.Equal(expected, PluginMarketRules.IsNewerVersion(candidate, installed));
    }

    [Theory]
    [InlineData("1.19.0", "1.18.0", true)]
    [InlineData("1.19.0", "1.19.0", false)]
    [InlineData("1.19.0", "1.20.0", false)]
    [InlineData(null, "1.20.0", false)]
    [InlineData("1.19.0", null, false)]
    public void Rules_RequiresNewerApp(string? minApp, string? host, bool expected)
    {
        Assert.Equal(expected, PluginMarketRules.RequiresNewerApp(minApp, host));
    }

    [Fact]
    public void Rules_BuildOptions_FiltersReservedBlockedAndWrongApi()
    {
        var index = MarketIndexParser.Parse(IndexJson(
            EntryJson(id: "clock", version: "1.0.0"),
            EntryJson(id: "blocked", version: "1.0.0"),
            EntryJson(id: "old-api", version: "1.0.0", apiVersion: 2),
            EntryJson(id: "newer-app", version: "1.0.0", minAppVersion: "9.9.9"),
            EntryJson(id: "demo", version: "1.0.0")));

        var blocklist = PluginBlocklist.Parse("""{ "blocked": [ { "id": "blocked" } ] }""");
        var rejected = new List<string>();

        var options = PluginMarketRules.BuildOptions(index.Plugins, blocklist, "1.20.0", new[] { "clock" }, rejected);

        Assert.Equal(new[] { "newer-app", "demo" }, options.Select(o => o.Plugin.Id));
        Assert.Equal(MarketAvailability.RequiresNewerApp, options[0].Availability);
        Assert.Equal(MarketAvailability.Available, options[1].Availability);
        Assert.Contains(rejected, r => r.Contains("clock"));
        Assert.Contains(rejected, r => r.Contains("old-api"));
    }

    [Fact]
    public void Rules_LabelsAreHumanReadable()
    {
        Assert.Equal("联网获取数据", PluginMarketRules.PermissionLabel("net"));
        Assert.Equal("读取当前时间；联网获取数据", PluginMarketRules.PermissionSummary(new[] { "time", "net" }));
        Assert.Equal("不需要特殊权限", PluginMarketRules.PermissionSummary(Array.Empty<string>()));
        Assert.Equal("时间", PluginMarketRules.CategoryLabel("time"));
        Assert.Equal("其它", PluginMarketRules.CategoryLabel(null));
        Assert.Equal("1.5 KB", PluginMarketRules.FormatSize(1536));
        Assert.Equal("2 MB", PluginMarketRules.FormatSize(2 * 1024 * 1024));
        Assert.Equal("市场", InstalledPluginSources.Label(InstalledPluginSources.Market));
        Assert.Equal("本地", InstalledPluginSources.Label(null));
    }

    [Fact]
    public void Rules_FilterOptions_MatchesQueryAndCategory()
    {
        var options = new[]
        {
            new MarketPluginOption(new MarketPlugin(
                "clock", "时钟", "1.0.0", 1, null, "简洁时钟", "alice", "MIT", "time", new[] { "clock" }, null,
                Array.Empty<string>(), 1, 1, "https://example.com/a", ShaA, 1, null), MarketAvailability.Available),
            new MarketPluginOption(new MarketPlugin(
                "weather", "天气", "1.2.0", 1, null, "每日天气", "bob", "MIT", "weather", new[] { "forecast" }, null,
                Array.Empty<string>(), 1, 1, "https://example.com/b", ShaA, 1, null), MarketAvailability.Available),
        };

        Assert.Equal(2, PluginMarketRules.FilterOptions(options, string.Empty, string.Empty).Count);
        Assert.Equal("clock", Assert.Single(PluginMarketRules.FilterOptions(options, "时钟", string.Empty)).Plugin.Id);
        Assert.Equal("weather", Assert.Single(PluginMarketRules.FilterOptions(options, "forecast", string.Empty)).Plugin.Id);
        Assert.Equal("weather", Assert.Single(PluginMarketRules.FilterOptions(options, "bob", string.Empty)).Plugin.Id);
        Assert.Equal("weather", Assert.Single(PluginMarketRules.FilterOptions(options, string.Empty, "weather")).Plugin.Id);
        Assert.Empty(PluginMarketRules.FilterOptions(options, "不存在的词", string.Empty));
    }

    // ---- 已安装记录 ---------------------------------------------------------------

    [Fact]
    public void InstalledStore_RecordsUpdatesAndRemoves()
    {
        var root = Path.Combine(Path.GetTempPath(), $"screenmate-installed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "installed-plugins.json");
            var store = new InstalledPluginStore(file);
            Assert.Empty(store.Load());

            store.Record(new InstalledPluginRecord("demo", InstalledPluginSources.Market, "1.0.0", ShaA, DateTimeOffset.UtcNow));
            store.Record(new InstalledPluginRecord("demo", InstalledPluginSources.Market, "1.1.0", ShaB, DateTimeOffset.UtcNow));

            var record = new InstalledPluginStore(file).Find("DEMO");
            Assert.NotNull(record);
            Assert.Equal("1.1.0", record!.Version);
            Assert.Equal(ShaB, record.Sha256);

            Assert.True(store.Remove("demo"));
            Assert.Null(new InstalledPluginStore(file).Find("demo"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstalledStore_CorruptFileIsTreatedAsEmpty()
    {
        var root = Path.Combine(Path.GetTempPath(), $"screenmate-installed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "installed-plugins.json");
            File.WriteAllText(file, "{ not json");
            var store = new InstalledPluginStore(file);
            Assert.Empty(store.Load());

            store.Record(new InstalledPluginRecord("demo", InstalledPluginSources.Local, "1.0.0", null, DateTimeOffset.UtcNow));
            Assert.Equal("demo", Assert.Single(store.Load()).Key);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ---- 取数客户端（假 fetcher，不碰真网）------------------------------------------

    private sealed class FakeFetcher : IMarketFetcher
    {
        public MarketFetchResponse TextResponse { get; set; } = new(false, "{}", null);
        public Exception? TextError { get; set; }
        public byte[]? PackageBytes { get; set; }
        public Exception? PackageError { get; set; }
        public int TextCalls { get; private set; }
        public string? LastEtag { get; private set; }

        public Task<MarketFetchResponse> FetchTextAsync(string url, string? etag, CancellationToken cancellationToken)
        {
            TextCalls++;
            LastEtag = etag;
            if (TextError is not null)
            {
                throw TextError;
            }

            return Task.FromResult(TextResponse);
        }

        public Task DownloadToFileAsync(string url, string destinationPath, long maxBytes, CancellationToken cancellationToken)
        {
            if (PackageError is not null)
            {
                throw PackageError;
            }

            var bytes = PackageBytes ?? Array.Empty<byte>();
            if (bytes.Length > maxBytes)
            {
                throw new MarketFetchException("插件包超过体积上限。");
            }

            File.WriteAllBytes(destinationPath, bytes);
            return Task.CompletedTask;
        }
    }

    private static string TempRoot(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task Client_FetchIndex_UsesCacheAndFallsBackWhenOffline()
    {
        var root = TempRoot("screenmate-market");
        try
        {
            var indexJson = IndexJson(EntryJson());
            var fetcher = new FakeFetcher { TextResponse = new MarketFetchResponse(false, indexJson, "\"etag-1\"") };
            var client = new PluginMarketClient("https://example.com/index.json", "https://example.com/blocklist.json", root, fetcher);
            var ct = CancellationToken.None;

            var first = await client.FetchIndexAsync(ct);
            Assert.NotNull(first.Index);
            Assert.False(first.FromCache);
            Assert.Null(first.Error);
            Assert.Single(first.Index!.Plugins);

            // 第二次：带 ETag 做条件请求，304 → 用缓存。
            fetcher.TextResponse = new MarketFetchResponse(true, null, "\"etag-1\"");
            var second = await client.FetchIndexAsync(ct);
            Assert.Equal("\"etag-1\"", fetcher.LastEtag);
            Assert.True(second.FromCache);
            Assert.Null(second.Error);
            Assert.Single(second.Index!.Plugins);

            // 断网：退回缓存 + 带错误说明。
            fetcher.TextError = new MarketFetchException("网络不可达");
            var third = await client.FetchIndexAsync(ct);
            Assert.NotNull(third.Index);
            Assert.True(third.FromCache);
            Assert.Contains("网络不可达", third.Error);

            // 新索引格式坏了：同样退回旧缓存。
            fetcher.TextError = null;
            fetcher.TextResponse = new MarketFetchResponse(false, "{ broken", null);
            var fourth = await client.FetchIndexAsync(ct);
            Assert.NotNull(fourth.Index);
            Assert.True(fourth.FromCache);
            Assert.NotNull(fourth.Error);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Client_FetchIndex_NoCacheAndOffline_ReportsError()
    {
        var root = TempRoot("screenmate-market");
        try
        {
            var fetcher = new FakeFetcher { TextError = new MarketFetchException("网络不可达") };
            var client = new PluginMarketClient("https://example.com/index.json", "https://example.com/blocklist.json", root, fetcher);

            var result = await client.FetchIndexAsync();

            Assert.Null(result.Index);
            Assert.Contains("网络不可达", result.Error);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Client_FetchIndex_CacheFromOtherSourceIsNotReused()
    {
        var root = TempRoot("screenmate-market");
        try
        {
            var fetcher = new FakeFetcher { TextResponse = new MarketFetchResponse(false, IndexJson(EntryJson()), null) };
            var first = new PluginMarketClient("https://a.example.com/index.json", "https://a.example.com/blocklist.json", root, fetcher);
            Assert.NotNull((await first.FetchIndexAsync()).Index);

            fetcher.TextError = new MarketFetchException("网络不可达");
            var other = new PluginMarketClient("https://b.example.com/index.json", "https://b.example.com/blocklist.json", root, fetcher);
            var result = await other.FetchIndexAsync();

            Assert.Null(result.Index);
            Assert.NotNull(result.Error);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Client_DownloadPackage_VerifiesSha256()
    {
        var root = TempRoot("screenmate-market");
        try
        {
            var fetcher = new FakeFetcher { PackageBytes = new byte[] { 1, 2, 3, 4 } };
            var client = new PluginMarketClient("https://example.com/index.json", "https://example.com/blocklist.json", root, fetcher);
            var realSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3, 4 })).ToLowerInvariant();

            var good = new MarketPlugin(
                "demo", "示例", "1.0.0", 1, null, null, null, null, null, Array.Empty<string>(), null,
                Array.Empty<string>(), 1, 1, "https://example.com/demo.ScreenMate", realSha, 4, null);
            var ok = await client.DownloadPackageAsync(good);
            Assert.NotNull(ok.FilePath);
            Assert.True(File.Exists(ok.FilePath));

            var bad = good with { Sha256 = ShaC };
            var failed = await client.DownloadPackageAsync(bad);
            Assert.Null(failed.FilePath);
            Assert.Contains("sha256", failed.Error);
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "downloads"), "*.part"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task DirectoryFetcher_ReadsIndexAndPackagesFromFolder()
    {
        var root = TempRoot("screenmate-market-dir");
        try
        {
            var packagePath = Path.Combine(root, "demo_plugin-1.2.0.ScreenMate");
            File.WriteAllBytes(packagePath, new byte[] { 9, 8, 7 });
            var hash = PluginPackageHash.ComputeSha256(packagePath);
            var index = IndexJson(EntryJson(
                url: "https://local.invalid/demo_plugin-1.2.0.ScreenMate",
                sha: hash));
            File.WriteAllText(Path.Combine(root, "index.json"), index);

            var fetcher = new DirectoryMarketFetcher(root);
            var client = new PluginMarketClient(
                Path.Combine(root, "index.json"),
                Path.Combine(root, "blocklist.json"),
                Path.Combine(root, "cache"),
                fetcher);

            var result = await client.FetchIndexAsync();
            Assert.NotNull(result.Index);
            var plugin = Assert.Single(result.Index!.Plugins);

            var download = await client.DownloadPackageAsync(plugin);
            Assert.NotNull(download.FilePath);
            Assert.Null(download.Error);
            Assert.Equal(new byte[] { 9, 8, 7 }, File.ReadAllBytes(download.FilePath!));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ---- 整条链路：安装 → 更新 → 撤下 ------------------------------------------------

    private sealed class MarketHarness : IDisposable
    {
        public MarketHarness()
        {
            Root = TempRoot("screenmate-market-e2e");
            MarketDir = Path.Combine(Root, "market");
            UserPluginsRoot = Path.Combine(Root, "user-plugins");
            TempRoot = Path.Combine(Root, "tmp");
            BuiltInRoot = Path.Combine(Root, "built-in");
            Directory.CreateDirectory(MarketDir);
            Directory.CreateDirectory(UserPluginsRoot);
            Directory.CreateDirectory(TempRoot);
            Directory.CreateDirectory(BuiltInRoot);

            WriteBuiltin("clock");
            WriteBlocklist("""{ "schemaVersion": 1, "blocked": [] }""");

            Store = new SettingsStore(Path.Combine(Root, "settings.json"));
            Settings = Store.Load();
            InstalledStore = new InstalledPluginStore(Path.Combine(Root, "installed-plugins.json"));
            RefreshCount = 0;

            Service = new PluginService(
                UserPluginsRoot,
                TempRoot,
                Store,
                Settings,
                new PluginSettingsStore(Path.Combine(Root, "plugin-settings")),
                Sources,
                _ => { },
                () => RefreshCount++,
                reservedPluginIds: new[] { "clock" },
                installedStore: InstalledStore);

            var client = new PluginMarketClient(
                Path.Combine(MarketDir, "index.json"),
                Path.Combine(MarketDir, "blocklist.json"),
                Path.Combine(Root, "market-cache"),
                new DirectoryMarketFetcher(MarketDir));
            Market = new PluginMarketService(client, () => Service, InstalledStore, () => "1.20.0", () => new[] { "clock" });
        }

        public string Root { get; }

        public string MarketDir { get; }

        public string UserPluginsRoot { get; }

        public string TempRoot { get; }

        public string BuiltInRoot { get; }

        public SettingsStore Store { get; }

        public AppSettings Settings { get; }

        public InstalledPluginStore InstalledStore { get; }

        public PluginService Service { get; }

        public PluginMarketService Market { get; }

        public int RefreshCount { get; private set; }

        public IEnumerable<PluginSource> Sources()
        {
            yield return new PluginSource("https://screenmate.local/plugins", BuiltInRoot, IsBuiltIn: true);
            yield return new PluginSource("https://screenmate.user.local", UserPluginsRoot);
        }

        public void WriteBuiltin(string id)
        {
            var dir = Path.Combine(BuiltInRoot, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "manifest.json"),
                $$"""{ "id": "{{id}}", "name": "内置", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""");
            File.WriteAllText(Path.Combine(dir, "index.js"), "// builtin");
        }

        public void WriteBlocklist(string json) => File.WriteAllText(Path.Combine(MarketDir, "blocklist.json"), json);

        /// <summary>造一个插件 zip（v 版本 + 可选额外文件），返回（文件名、sha256、字节数）。</summary>
        public (string FileName, string Sha256, long SizeBytes) PackPlugin(string id, string version, string? extraFile = null)
        {
            var zipDir = Path.Combine(Root, "zips");
            Directory.CreateDirectory(zipDir);
            var fileName = $"{id}_plugin-{version}.ScreenMate";
            var zipPath = Path.Combine(zipDir, fileName);
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                AddEntry(archive, "manifest.json",
                    $$"""{ "id": "{{id}}", "name": "示例", "version": "{{version}}", "apiVersion": 1, "entry": "index.js", "author": "tester", "license": "MIT", "category": "time" }""");
                AddEntry(archive, "index.js", "// " + version);
                if (extraFile is not null)
                {
                    AddEntry(archive, extraFile, "extra");
                }
            }

            File.Copy(zipPath, Path.Combine(MarketDir, fileName), overwrite: true);
            return (fileName, PluginPackageHash.ComputeSha256(zipPath), new FileInfo(zipPath).Length);
        }

        public string WriteIndex(
            string id,
            string version,
            string fileName,
            string sha256,
            long sizeBytes,
            string? minAppVersion = null,
            IReadOnlyList<(string Version, string FileName, string Sha256, long SizeBytes)>? history = null,
            string? screenshotUrl = null)
        {
            var entry = new Dictionary<string, object?>
            {
                ["id"] = id,
                ["name"] = "示例",
                ["version"] = version,
                ["apiVersion"] = 1,
                ["description"] = "示例插件",
                ["author"] = "tester",
                ["license"] = "MIT",
                ["category"] = "time",
                ["permissions"] = new[] { "time" },
                ["size"] = new { w = 1, h = 1 },
                ["url"] = "https://local.invalid/" + fileName,
                ["sha256"] = sha256,
                ["sizeBytes"] = sizeBytes,
            };
            if (minAppVersion is not null)
            {
                entry["minAppVersion"] = minAppVersion;
            }

            if (screenshotUrl is not null)
            {
                entry["screenshotUrl"] = screenshotUrl;
            }

            if (history is not null)
            {
                entry["history"] = history.Select(h => new Dictionary<string, object?>
                {
                    ["version"] = h.Version,
                    ["url"] = "https://local.invalid/" + h.FileName,
                    ["sha256"] = h.Sha256,
                    ["sizeBytes"] = h.SizeBytes,
                    ["publishedAt"] = "2026-12-01T10:00:00Z",
                }).ToList();
            }

            var json = JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                generatedAt = "2026-12-16T10:00:00Z",
                plugins = new[] { entry },
            });
            File.WriteAllText(Path.Combine(MarketDir, "index.json"), json);
            return json;
        }

        private static void AddEntry(ZipArchive archive, string name, string content)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // 清理失败不影响测试结果。
            }
        }
    }

    [Fact]
    public async Task MarketEndToEnd_InstallThenUpdateThenBlocklistRevoke()
    {
        using var harness = new MarketHarness();

        // 1) 首次检查：市场里有 demo v1.0.0。
        var v1 = harness.PackPlugin("demo", "1.0.0");
        harness.WriteIndex("demo", "1.0.0", v1.FileName, v1.Sha256, v1.SizeBytes);

        var check1 = await harness.Market.CheckAsync();
        Assert.True(check1.Ok);
        var option = Assert.Single(check1.Options);
        Assert.Equal("1.0.0", option.Plugin.Version);
        Assert.Equal(MarketAvailability.Available, option.Availability);

        // 2) 安装。
        var install = await harness.Market.InstallOrUpdateAsync(option.Plugin);
        Assert.True(install.Success, install.Message);
        Assert.True(File.Exists(Path.Combine(harness.UserPluginsRoot, "demo", "manifest.json")));
        Assert.Contains("\"1.0.0\"", File.ReadAllText(Path.Combine(harness.UserPluginsRoot, "demo", "manifest.json")));
        Assert.Equal("1.0.0", File.ReadAllText(Path.Combine(harness.UserPluginsRoot, "demo", "index.js")).Replace("// ", string.Empty));

        // 来源记录：市场。
        var record = harness.Service.InstalledRecord("demo");
        Assert.NotNull(record);
        Assert.Equal(InstalledPluginSources.Market, record!.Source);
        Assert.Equal("1.0.0", record.Version);
        Assert.Equal(v1.Sha256, record.Sha256);

        // 3) 更新到 v1.1.0（旧版本独有的文件要被换掉）。
        var v2 = harness.PackPlugin("demo", "1.1.0", extraFile: "only-in-v2.txt");
        harness.WriteIndex("demo", "1.1.0", v2.FileName, v2.Sha256, v2.SizeBytes);

        var check2 = await harness.Market.CheckAsync();
        var option2 = Assert.Single(check2.Options);
        Assert.True(PluginMarketRules.IsNewerVersion(option2.Plugin.Version, record.Version));

        // 旧版本独有的文件（这里先手动塞一个）在升级后应该消失。
        File.WriteAllText(Path.Combine(harness.UserPluginsRoot, "demo", "old-only.txt"), "old");

        var update = await harness.Market.InstallOrUpdateAsync(option2.Plugin);
        Assert.True(update.Success, update.Message);
        Assert.Contains("\"1.1.0\"", File.ReadAllText(Path.Combine(harness.UserPluginsRoot, "demo", "manifest.json")));
        Assert.False(File.Exists(Path.Combine(harness.UserPluginsRoot, "demo", "old-only.txt")));
        Assert.True(File.Exists(Path.Combine(harness.UserPluginsRoot, "demo", "only-in-v2.txt")));
        Assert.Equal("1.1.0", harness.Service.InstalledRecord("demo")!.Version);

        // 4) 同版本再点更新 → 提示已是最新，不重复装。
        var again = await harness.Market.InstallOrUpdateAsync(option2.Plugin);
        Assert.True(again.Success);
        Assert.Contains("已是最新", again.Message);

        // 5) 撤下：下架名单命中已安装的 v1.1.0 → 市场隐藏 + 已安装版本被禁用。
        harness.WriteBlocklist("""
        { "schemaVersion": 1, "blocked": [ { "id": "demo", "version": "1.1.0", "reason": "有问题" } ] }
        """);

        var check3 = await harness.Market.CheckAsync();
        Assert.Empty(check3.Options);
        Assert.Contains("demo", check3.RevokedPluginIds);
        Assert.Contains("demo", harness.Settings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        // 已经禁用后再检查：不重复记撤销。
        var check4 = await harness.Market.CheckAsync();
        Assert.Empty(check4.RevokedPluginIds);

        // 直接装一个被下架的版本 → 拒绝。
        var rejected = await harness.Market.InstallOrUpdateAsync(option2.Plugin);
        Assert.False(rejected.Success);
        Assert.Contains("下架", rejected.Message);
    }

    [Fact]
    public async Task MarketEndToEnd_RequiresNewerAppIsNotInstallable()
    {
        using var harness = new MarketHarness();
        var v1 = harness.PackPlugin("demo", "1.0.0");
        harness.WriteIndex("demo", "1.0.0", v1.FileName, v1.Sha256, v1.SizeBytes, minAppVersion: "9.0.0");

        var check = await harness.Market.CheckAsync();

        var option = Assert.Single(check.Options);
        Assert.Equal(MarketAvailability.RequiresNewerApp, option.Availability);

        var result = await harness.Market.InstallOrUpdateAsync(option.Plugin);
        Assert.False(result.Success);
        Assert.Contains("9.0.0", result.Message);
        Assert.False(Directory.Exists(Path.Combine(harness.UserPluginsRoot, "demo")));
    }

    [Fact]
    public async Task MarketEndToEnd_ReservedBuiltInIdIsNotOffered()
    {
        using var harness = new MarketHarness();
        var v1 = harness.PackPlugin("clock", "2.0.0");
        harness.WriteIndex("clock", "2.0.0", v1.FileName, v1.Sha256, v1.SizeBytes);

        var check = await harness.Market.CheckAsync();

        Assert.Empty(check.Options);
        var result = await harness.Market.InstallOrUpdateAsync(new MarketPlugin(
            "clock", "时钟", "2.0.0", 1, null, null, null, null, null, Array.Empty<string>(), null,
            Array.Empty<string>(), 1, 1, "https://local.invalid/" + v1.FileName, v1.Sha256, v1.SizeBytes, null));
        Assert.False(result.Success);
        Assert.Contains("内置", result.Message);
    }

    [Fact]
    public async Task LocalImportRecordsLocalSourceInInstalledStore()
    {
        using var harness = new MarketHarness();
        var v1 = harness.PackPlugin("localdemo", "0.9.0");
        var zipPath = Path.Combine(harness.Root, "zips", v1.FileName);

        var result = harness.Service.ImportZip(zipPath);

        Assert.True(result.Success, result.Message);
        var record = harness.Service.InstalledRecord("localdemo");
        Assert.NotNull(record);
        Assert.Equal(InstalledPluginSources.Local, record!.Source);
        Assert.Equal("0.9.0", record.Version);

        Assert.True(harness.Service.Uninstall("localdemo", out _));
        Assert.Null(harness.Service.InstalledRecord("localdemo"));
    }

    // ---- P2：索引 history / screenshotUrl 契约 -------------------------------------------------

    private static string EntryWithExtras(string extrasJson)
    {
        var baseEntry = EntryJson().TrimEnd('}');
        return IndexJson(baseEntry + "," + extrasJson.TrimStart('{').TrimStart(','));
    }

    [Fact]
    public void Parse_ScreenshotUrlAndHistory_AreParsed()
    {
        var extras = $$"""
        {
          "screenshotUrl": "https://raw.githubusercontent.com/example/ScreenMate-Plugins/main/plugins/demo/shot.png",
          "history": [
            { "version": "1.1.0", "url": "https://example.com/demo-1.1.0.ScreenMate", "sha256": "{{ShaB}}", "sizeBytes": 100, "publishedAt": "2026-12-01T00:00:00Z" },
            { "version": "1.0.0", "url": "https://example.com/demo-1.0.0.ScreenMate", "sha256": "{{ShaC}}", "sizeBytes": 90, "minAppVersion": "1.20.0" }
          ]
        }
        """;

        var result = MarketIndexParser.Parse(EntryWithExtras(extras));

        var plugin = Assert.Single(result.Plugins);
        Assert.Equal("https://raw.githubusercontent.com/example/ScreenMate-Plugins/main/plugins/demo/shot.png", plugin.ScreenshotUrl);
        Assert.Equal(new[] { "1.1.0", "1.0.0" }, plugin.HistoryOrEmpty.Select(h => h.Version));
        Assert.Equal("1.20.0", plugin.HistoryOrEmpty[1].MinAppVersion);
    }

    [Fact]
    public void Parse_HistoryDropsCurrentVersionAndRejectsInvalidEntries()
    {
        var withCurrentDup = EntryWithExtras($$"""
        { "history": [ { "version": "1.2.0", "url": "https://example.com/x", "sha256": "{{ShaB}}", "sizeBytes": 1 } ] }
        """);
        var plugin = Assert.Single(MarketIndexParser.Parse(withCurrentDup).Plugins);
        Assert.Empty(plugin.HistoryOrEmpty);

        var badScreenshot = EntryWithExtras("""{ "screenshotUrl": "http://example.com/shot.png" }""");
        Assert.Empty(MarketIndexParser.Parse(badScreenshot).Plugins);

        var badHistory = EntryWithExtras($$"""
        { "history": [ { "version": "not-semver", "url": "https://example.com/x", "sha256": "{{ShaB}}", "sizeBytes": 1 } ] }
        """);
        Assert.Empty(MarketIndexParser.Parse(badHistory).Plugins);
    }

    [Fact]
    public void Rules_AvailableVersions_SortedNewestFirstAndDeduped()
    {
        var plugin = new MarketPlugin(
            "demo", "示例", "1.2.0", 1, null, null, null, null, null, Array.Empty<string>(), null,
            Array.Empty<string>(), 1, 1, "https://example.com/current", ShaA, 10, "2026-12-16T00:00:00Z",
            History: new[]
            {
                new MarketPluginRelease("1.0.0", "https://example.com/1.0.0", ShaB, 8, "2026-11-01T00:00:00Z"),
                new MarketPluginRelease("1.1.0", "https://example.com/1.1.0", ShaC, 9, "2026-12-01T00:00:00Z"),
                new MarketPluginRelease("1.2.0", "https://example.com/dup", ShaA, 10, "2026-12-16T00:00:00Z"),
            });

        var versions = PluginMarketRules.AvailableVersions(plugin);

        Assert.Equal(new[] { "1.2.0", "1.1.0", "1.0.0" }, versions.Select(v => v.Version));
        Assert.Equal("https://example.com/current", versions[0].Url);
        Assert.Equal("1.1.0", PluginMarketRules.FindRelease(plugin, "1.1.0")!.Version);
        Assert.Null(PluginMarketRules.FindRelease(plugin, "9.9.9"));
    }

    // ---- P2：历史版本回滚 / 重装 -------------------------------------------------

    [Fact]
    public async Task MarketEndToEnd_RollbackAndReinstallSpecificVersion()
    {
        using var harness = new MarketHarness();

        // 先装 v1.0.0，再升到 v1.1.0，市场索引带 history（v1.0.0）。
        var v1 = harness.PackPlugin("demo", "1.0.0");
        harness.WriteIndex("demo", "1.0.0", v1.FileName, v1.Sha256, v1.SizeBytes);
        var first = await harness.Market.CheckAsync();
        Assert.True((await harness.Market.InstallOrUpdateAsync(first.Options[0].Plugin)).Success);

        var v2 = harness.PackPlugin("demo", "1.1.0");
        harness.WriteIndex(
            "demo",
            "1.1.0",
            v2.FileName,
            v2.Sha256,
            v2.SizeBytes,
            history: new[] { ("1.0.0", v1.FileName, v1.Sha256, v1.SizeBytes) },
            screenshotUrl: "https://local.invalid/shot.png");
        var second = await harness.Market.CheckAsync();
        var option = Assert.Single(second.Options);
        Assert.True((await harness.Market.InstallOrUpdateAsync(option.Plugin)).Success);
        Assert.Contains("\"1.1.0\"", File.ReadAllText(Path.Combine(harness.UserPluginsRoot, "demo", "manifest.json")));

        // 回滚到历史版本 v1.0.0（当前市场版本是 1.1.0，仍然允许装旧的）。
        var rollback = await harness.Market.InstallVersionAsync(option.Plugin, "1.0.0");
        Assert.True(rollback.Success, rollback.Message);
        Assert.Contains("\"1.0.0\"", File.ReadAllText(Path.Combine(harness.UserPluginsRoot, "demo", "manifest.json")));
        Assert.Equal("1.0.0", harness.Service.InstalledRecord("demo")!.Version);

        // 重装当前版本（同版本也允许）。
        var reinstall = await harness.Market.InstallVersionAsync(option.Plugin, "1.1.0");
        Assert.True(reinstall.Success, reinstall.Message);
        Assert.Equal("1.1.0", harness.Service.InstalledRecord("demo")!.Version);

        // 市场里没有的版本 → 拒绝。
        var missing = await harness.Market.InstallVersionAsync(option.Plugin, "9.9.9");
        Assert.False(missing.Success);
        Assert.Contains("没有", missing.Message);

        // 下架名为历史版本的条目 → 那个版本不能装。
        harness.WriteBlocklist("""{ "blocked": [ { "id": "demo", "version": "1.0.0" } ] }""");
        var third = await harness.Market.CheckAsync();
        var blocked = await harness.Market.InstallVersionAsync(third.Options[0].Plugin, "1.0.0");
        Assert.False(blocked.Success);
        Assert.Contains("下架", blocked.Message);
    }

    [Fact]
    public void Manifest_Screenshot_IsOptionalAndValidated()
    {
        var valid = PluginManifestParser.Parse("""
        { "id": "demo", "name": "示例", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "screenshot": "shot.png" }
        """);
        Assert.Equal("shot.png", valid.Screenshot);

        var without = PluginManifestParser.Parse("""
        { "id": "demo", "name": "示例", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }
        """);
        Assert.Null(without.Screenshot);

        Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse("""
        { "id": "demo", "name": "示例", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "screenshot": "shot.gif" }
        """));
        Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse("""
        { "id": "demo", "name": "示例", "version": "1.0.0", "apiVersion": 1, "entry": "index.js", "screenshot": "../shot.png" }
        """));
    }
}
