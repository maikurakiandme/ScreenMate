using System.Text;
using System.Text.Json;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 插件市场探针（诊断工具，<c>--market-probe &lt;目录&gt;</c>；docs/research/11-plugin-market.md §十验收）。
///
/// <para>用本地目录假索引（<c>index.json</c> / <c>blocklist.json</c> / <c>*.ScreenMate</c>）走一遍
/// 客户端真实链路：检查 → 安装（sha256 校验 + 升级替换）→ 记录来源「市场」；
/// 再验证「无索引时降级正常」（指向不存在的目录 → Ok=false + 一行错误，不抛异常）。
/// 完整的「安装 → 更新 → 撤下」另有单测覆盖（PluginMarketTests 的本地假索引链路）。</para>
///
/// <para>在单实例互斥体之前分流（见 <see cref="ProbeDispatcher"/>），不影响正在跑的实例。
/// 输出行前缀 <c>[market-probe]</c>，最后一行是 <c>verdict PASS|FAIL</c>（退出码 1 = FAIL）。</para>
/// </summary>
internal static class MarketProbe
{
    private const string BuiltInManifest =
        """{ "id": "clock", "name": "内置时钟", "version": "1.0.0", "apiVersion": 1, "entry": "index.js" }""";

    public static void Run(string[] args, Action<string>? log = null)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var write = log ?? Console.WriteLine;
        var failed = false;

        void Report(string line)
        {
            write($"[market-probe] {line}");
            Console.Out.Flush();
        }

        var source = ParseValue(args, "--market-probe");
        if (string.IsNullOrWhiteSpace(source) || !Directory.Exists(source))
        {
            write($"[market-probe] 用法：--market-probe <本地假索引目录>（找不到目录：{source}）");
            write($"[market-probe] verdict FAIL");
            Environment.ExitCode = 1;
            return;
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "screenmate-market-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(tempRoot);

            // 假内置插件写在探针自己的临时目录里，**不许碰随包的 web\plugins**
            // （内置插件目录是真实运行时文件：曾把假 clock 写进去覆盖真插件，2026-12-16）。
            var builtInRoot = Path.Combine(tempRoot, "builtin-plugins");
            WriteBuiltIn(builtInRoot);

            PluginService? pluginService = null;
            var coordinator = new Coordinators.PluginMarketCoordinator(
                paths,
                Path.GetFullPath(source),
                () => pluginService);

            var settingsStore = new SettingsStore(paths.SettingsFile);
            var settings = settingsStore.Load();
            pluginService = new PluginService(
                paths.UserPluginsRoot,
                paths.TempRoot,
                settingsStore,
                settings,
                new PluginSettingsStore(paths.PluginSettingsRoot),
                () => Sources(paths, builtInRoot),
                message => Report(message),
                () => { },
                reservedPluginIds: new[] { "clock" },
                installedStore: coordinator.InstalledStore);

            var market = coordinator.Service;

            // 1) 检查：拉本地假索引。
            var check = market.CheckAsync().GetAwaiter().GetResult();
            Report($"检查：ok={check.Ok} fromCache={check.FromCache} options={check.Options.Count} rejected={check.Rejected.Count} error={check.Error ?? "无"}");
            foreach (var option in check.Options)
            {
                Report($"  - {option.Plugin.Id} v{option.Plugin.Version} [{option.Availability}] {option.Note ?? string.Empty}");
            }

            if (!check.Ok)
            {
                failed = true;
                Report("FAIL 假索引检查失败");
            }

            // 2) 安装第一个可用插件。
            var installable = check.Options.FirstOrDefault(o => o.Availability == MarketAvailability.Available);
            if (installable is null)
            {
                Report("没有可安装的插件（跳过安装段）");
            }
            else
            {
                var plugin = installable.Plugin;
                var install = market.InstallOrUpdateAsync(plugin).GetAwaiter().GetResult();
                Report($"安装 {plugin.Id} v{plugin.Version}：success={install.Success} {install.Message}");

                var manifestPath = Path.Combine(paths.UserPluginsRoot, plugin.Id, "manifest.json");
                if (!install.Success || !File.Exists(manifestPath))
                {
                    failed = true;
                    Report($"FAIL 安装后找不到 {manifestPath}");
                }
                else
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                    var installedVersion = doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
                    var installedId = doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
                    var record = pluginService.InstalledRecord(plugin.Id);

                    if (installedId != plugin.Id || installedVersion != plugin.Version)
                    {
                        failed = true;
                        Report($"FAIL 安装后的 manifest 不符（id={installedId} version={installedVersion}）");
                    }
                    else if (record is null || record.Source != InstalledPluginSources.Market || record.Version != plugin.Version)
                    {
                        failed = true;
                        Report($"FAIL 已安装记录不对（source={record?.Source} version={record?.Version}）");
                    }
                    else if (pluginService.ListAll().All(p => !string.Equals(p.Id, plugin.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        failed = true;
                        Report("FAIL 插件加载器没扫到刚装的插件");
                    }
                    else
                    {
                        Report($"PASS 安装链路（清单 id/version、来源=市场、加载器可见）");
                    }
                }
            }

            // 3) 无索引降级：指向不存在的目录 → 应该报错但不抛异常。
            var missing = Path.Combine(tempRoot, "no-such-market");
            var offlineCoordinator = new Coordinators.PluginMarketCoordinator(
                new AppPaths(Path.Combine(tempRoot, "offline")),
                missing,
                () => pluginService);
            var offline = offlineCoordinator.Service.CheckAsync().GetAwaiter().GetResult();
            if (offline.Ok || string.IsNullOrEmpty(offline.Error))
            {
                failed = true;
                Report($"FAIL 无索引时没有降级（ok={offline.Ok} error={offline.Error ?? "无"}）");
            }
            else
            {
                Report($"PASS 无索引降级：ok={offline.Ok} error={offline.Error}");
            }

            write($"[market-probe] verdict {(failed ? "FAIL" : "PASS")}");
            if (failed)
            {
                Environment.ExitCode = 1;
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch (Exception)
            {
                // 临时目录清理失败不影响探针结果。
            }
        }
    }

    private static void WriteBuiltIn(string builtInRoot)
    {
        var dir = Path.Combine(builtInRoot, "clock");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), BuiltInManifest);
        File.WriteAllText(Path.Combine(dir, "index.js"), "// builtin");
    }

    private static IEnumerable<PluginSource> Sources(AppPaths paths, string builtInRoot)
    {
        yield return new PluginSource("https://screenmate.local/plugins", builtInRoot, IsBuiltIn: true);
        yield return new PluginSource("https://screenmate.user.local", paths.UserPluginsRoot);
    }

    private static string? ParseValue(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
