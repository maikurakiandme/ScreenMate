using ScreenMate.App.Update;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Plugins;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 插件市场接线层（docs/research/11-plugin-market.md）：把市场源（默认 ScreenMate-Plugins 仓库 /
/// <c>--market-source</c> 本地目录或镜像 URL）与取数实现（https / 本地目录）组装成
/// <see cref="PluginMarketService"/>；同时持有共享的 <see cref="InstalledPluginStore"/>。
///
/// <para>纯逻辑全在 ScreenMate.Plugins，这里只做装配（组合根只多一个字段）。</para>
/// </summary>
public sealed class PluginMarketCoordinator
{
    private readonly PluginMarketService _service;

    /// <param name="paths">应用路径（市场缓存目录 / 已安装记录文件 / 内置插件目录）。</param>
    /// <param name="marketSource">
    /// <c>--market-source</c> 的值：本地目录（假索引 / 镜像）或 http(s) 索引地址；空 = 内置仓库地址。
    /// </param>
    /// <param name="pluginService">插件服务（组合根建好之前为 null，市场操作时再取）。</param>
    /// <param name="log">日志（可空）。</param>
    public PluginMarketCoordinator(
        AppPaths paths,
        string? marketSource,
        Func<PluginService?> pluginService,
        IAppLog? log = null)
    {
        Action<string> sink = message => log?.Info(message);

        var indexUrl = UpdateConfiguration.PluginMarketIndexUrl;
        var blocklistUrl = UpdateConfiguration.PluginMarketBlocklistUrl;
        IMarketFetcher fetcher = new HttpMarketFetcher();

        if (!string.IsNullOrWhiteSpace(marketSource) && !IsHttpUrl(marketSource))
        {
            // 本地目录：index.json 与 blocklist.json 都在目录里，包按文件名同目录取。
            var directory = Path.GetFullPath(marketSource);
            indexUrl = Path.Combine(directory, "index.json");
            blocklistUrl = Path.Combine(directory, "blocklist.json");
            fetcher = new DirectoryMarketFetcher(directory);
        }
        else if (!string.IsNullOrWhiteSpace(marketSource))
        {
            // 自定义 https 索引地址（镜像）：下架名单放同目录的 blocklist.json。
            indexUrl = marketSource;
            blocklistUrl = new Uri(new Uri(marketSource), "blocklist.json").ToString();
        }

        InstalledStore = new InstalledPluginStore(paths.InstalledPluginsFile, sink);
        var client = new PluginMarketClient(indexUrl, blocklistUrl, paths.PluginMarketRoot, fetcher, sink);
        _service = new PluginMarketService(
            client,
            pluginService,
            InstalledStore,
            () => UpdateConfiguration.CurrentVersion,
            () => BuiltInPluginIds(paths),
            sink);
    }

    /// <summary>市场服务（设置 → 插件页用）。</summary>
    public PluginMarketService Service => _service;

    /// <summary>已安装插件来源记录（与 <see cref="PluginService"/> 共享同一个实例）。</summary>
    public InstalledPluginStore InstalledStore { get; }

    private static bool IsHttpUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>内置插件 id（保留 id：市场不展示 / 不更新）。</summary>
    private static IEnumerable<string> BuiltInPluginIds(AppPaths paths)
    {
        if (!Directory.Exists(paths.BuiltInPluginsRoot))
        {
            return Array.Empty<string>();
        }

        return Directory.EnumerateDirectories(paths.BuiltInPluginsRoot)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .ToList();
    }
}
