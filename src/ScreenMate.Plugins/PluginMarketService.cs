namespace ScreenMate.Plugins;

/// <summary>一次市场检查的结果（打开插件页 / 点「检查更新」时产出）。</summary>
/// <param name="Ok">拿到了可用索引（新拉的或缓存都算）。</param>
/// <param name="FromCache">结果来自本地缓存（304 未变 / 断网退回）。</param>
/// <param name="Error">拿索引 / 下架名单时的错误说明（可能同时有可用缓存）。</param>
/// <param name="Options">过滤后的市场列表（已剔除内置 id / 下架 / apiVersion 不符）。</param>
/// <param name="Rejected">被拒收的索引条目说明（日志 / 诊断用）。</param>
/// <param name="FetchedAt">索引的拉取时间。</param>
/// <param name="RevokedPluginIds">本次检查被下架名单禁用的已安装插件 id。</param>
public sealed record MarketCheckResult(
    bool Ok,
    bool FromCache,
    string? Error,
    IReadOnlyList<MarketPluginOption> Options,
    IReadOnlyList<string> Rejected,
    DateTimeOffset? FetchedAt,
    IReadOnlyList<string> RevokedPluginIds);

/// <summary>市场操作（安装 / 更新）的结果。</summary>
public sealed record MarketActionResult(bool Success, string Message, string? PluginId = null);

/// <summary>
/// 插件市场服务：检查（拉索引 + 下架名单 + 过滤 + 禁用命中下架名单的已安装插件）、
/// 安装 / 更新（下载 → sha256 → 升级替换 / 回滚 → 记录来源）。
///
/// <para>纯编排（无 UI 依赖，可单测）；App 层的插件页只负责展示与调用。
/// 更新语义的边界见 docs/research/11-plugin-market.md §五。</para>
/// </summary>
public sealed class PluginMarketService
{
    private readonly PluginMarketClient _client;
    private readonly Func<PluginService?> _pluginService;
    private readonly InstalledPluginStore _store;
    private readonly Func<string?> _hostVersion;
    private readonly Func<IEnumerable<string>> _reservedIds;
    private readonly Action<string> _log;
    private PluginBlocklist _blocklist = PluginBlocklist.Empty;

    public PluginMarketService(
        PluginMarketClient client,
        Func<PluginService?> pluginService,
        InstalledPluginStore store,
        Func<string?> hostVersion,
        Func<IEnumerable<string>>? reservedIds = null,
        Action<string>? log = null)
    {
        _client = client;
        _pluginService = pluginService;
        _store = store;
        _hostVersion = hostVersion;
        _reservedIds = reservedIds ?? (() => Array.Empty<string>());
        _log = log ?? (_ => { });
    }

    /// <summary>上一次检查的结果（页面重建后不用重新拉；null = 还没检查过）。</summary>
    public MarketCheckResult? LastCheck { get; private set; }

    /// <summary>检查更新：拉索引与下架名单、过滤、把命中下架名单的已安装插件禁用。</summary>
    public async Task<MarketCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var indexTask = _client.FetchIndexAsync(cancellationToken);
        var blocklistTask = _client.FetchBlocklistAsync(cancellationToken);
        await Task.WhenAll(indexTask, blocklistTask);

        var index = await indexTask;
        var blocklist = await blocklistTask;

        _blocklist = blocklist.Blocklist;
        var revoked = ApplyBlocklist(_blocklist);

        var options = new List<MarketPluginOption>();
        var rejected = new List<string>();
        if (index.Index is not null)
        {
            rejected.AddRange(index.Index.Rejected);
            options.AddRange(PluginMarketRules.BuildOptions(
                index.Index.Plugins,
                _blocklist,
                _hostVersion(),
                _reservedIds(),
                rejected));
        }

        foreach (var reason in rejected)
        {
            _log($"市场索引条目被忽略：{reason}");
        }

        var result = new MarketCheckResult(
            Ok: index.Index is not null,
            FromCache: index.FromCache,
            Error: index.Error ?? blocklist.Error,
            Options: options,
            Rejected: rejected,
            FetchedAt: index.FetchedAt,
            RevokedPluginIds: revoked);

        LastCheck = result;
        return result;
    }

    /// <summary>
    /// 安装或更新一个市场插件：下载（sha256 校验）→ 带 id / 版本校验的升级替换 → 记录来源「市场」。
    /// <para>失败时旧版本原样保留（回滚在安装器里），返回一行状态说明。</para>
    /// </summary>
    public async Task<MarketActionResult> InstallOrUpdateAsync(
        MarketPlugin plugin,
        CancellationToken cancellationToken = default)
    {
        var service = _pluginService();
        if (service is null)
        {
            return new MarketActionResult(false, "插件服务还没准备好，请稍后再试。", plugin.Id);
        }

        if (_blocklist.IsBlocked(plugin.Id, plugin.Version))
        {
            return new MarketActionResult(false, "这个插件已被下架，不能安装。", plugin.Id);
        }

        if (_reservedIds().Contains(plugin.Id, StringComparer.OrdinalIgnoreCase))
        {
            return new MarketActionResult(false, "内置插件随 ScreenMate 发布，不从市场安装。", plugin.Id);
        }

        if (PluginMarketRules.RequiresNewerApp(plugin.MinAppVersion, _hostVersion()))
        {
            return new MarketActionResult(false, $"需要 ScreenMate {plugin.MinAppVersion} 或更高版本。", plugin.Id);
        }

        var installed = service.ListAll()
            .FirstOrDefault(p => string.Equals(p.Id, plugin.Id, StringComparison.OrdinalIgnoreCase));

        if (installed is not null)
        {
            if (installed.IsBuiltIn)
            {
                return new MarketActionResult(false, "内置插件随 ScreenMate 更新，不经市场。", plugin.Id);
            }

            if (!PluginMarketRules.IsNewerVersion(plugin.Version, installed.Version))
            {
                return new MarketActionResult(true, $"「{installed.Name}」已是最新版本（v{installed.Version}）。", plugin.Id);
            }
        }

        var download = await _client.DownloadPackageAsync(plugin, cancellationToken);
        if (download.FilePath is null)
        {
            _log($"市场下载失败（{plugin.Id} v{plugin.Version}）：{download.Error}");
            return new MarketActionResult(false, download.Error ?? "下载失败。", plugin.Id);
        }

        var result = service.ImportMarketPackage(download.FilePath, plugin);
        if (!result.Success)
        {
            _log($"市场安装失败（{plugin.Id} v{plugin.Version}）：{result.Message}");
            return new MarketActionResult(false, result.Message, plugin.Id);
        }

        _log(result.Message);
        return new MarketActionResult(true, result.Message, plugin.Id);
    }

    /// <summary>
    /// 安装指定版本（历史版本回滚 / 重装当前版本；docs/research/11 §五）。
    /// 允许降级与同版本重装（不要求「比已安装新」）；下架版本 / 需要更新应用 / 内置 id 一律拒绝。
    /// </summary>
    public async Task<MarketActionResult> InstallVersionAsync(
        MarketPlugin plugin,
        string version,
        CancellationToken cancellationToken = default)
    {
        var service = _pluginService();
        if (service is null)
        {
            return new MarketActionResult(false, "插件服务还没准备好，请稍后再试。", plugin.Id);
        }

        var release = PluginMarketRules.FindRelease(plugin, version);
        if (release is null)
        {
            return new MarketActionResult(false, $"市场里没有「{plugin.Name}」的 {version} 版本。", plugin.Id);
        }

        if (_blocklist.IsBlocked(plugin.Id, release.Version))
        {
            return new MarketActionResult(false, $"「{plugin.Name}」的 {release.Version} 版本已被下架，不能安装。", plugin.Id);
        }

        if (_reservedIds().Contains(plugin.Id, StringComparer.OrdinalIgnoreCase))
        {
            return new MarketActionResult(false, "内置插件随 ScreenMate 发布，不从市场安装。", plugin.Id);
        }

        var minAppVersion = release.MinAppVersion ?? plugin.MinAppVersion;
        if (PluginMarketRules.RequiresNewerApp(minAppVersion, _hostVersion()))
        {
            return new MarketActionResult(false, $"需要 ScreenMate {minAppVersion} 或更高版本。", plugin.Id);
        }

        var installed = service.ListAll()
            .FirstOrDefault(p => string.Equals(p.Id, plugin.Id, StringComparison.OrdinalIgnoreCase));
        if (installed?.IsBuiltIn == true)
        {
            return new MarketActionResult(false, "内置插件随 ScreenMate 更新，不经市场。", plugin.Id);
        }

        // 选中的版本可能是历史版本：把 url / sha256 / 大小 / minAppVersion 换成该版本的值再下载安装。
        var target = plugin with
        {
            Version = release.Version,
            Url = release.Url,
            Sha256 = release.Sha256,
            SizeBytes = release.SizeBytes,
            MinAppVersion = minAppVersion,
        };

        var download = await _client.DownloadPackageAsync(target, cancellationToken);
        if (download.FilePath is null)
        {
            _log($"市场下载失败（{plugin.Id} v{release.Version}）：{download.Error}");
            return new MarketActionResult(false, download.Error ?? "下载失败。", plugin.Id);
        }

        var result = service.ImportMarketPackage(download.FilePath, target);
        if (!result.Success)
        {
            _log($"市场安装失败（{plugin.Id} v{release.Version}）：{result.Message}");
            return new MarketActionResult(false, result.Message, plugin.Id);
        }

        _log(result.Message);
        return new MarketActionResult(true, result.Message, plugin.Id);
    }

    /// <summary>给某个已安装插件查记录（来源徽标用；内置插件没有记录 → null）。</summary>
    public InstalledPluginRecord? RecordFor(string pluginId)
        => _store.Find(pluginId);

    /// <summary>下架名单命中已安装插件 → 禁用（返回本次被禁用的 id 列表）。</summary>
    private IReadOnlyList<string> ApplyBlocklist(PluginBlocklist blocklist)
    {
        var revoked = new List<string>();
        var service = _pluginService();
        if (service is null)
        {
            return revoked;
        }

        foreach (var plugin in service.ListAll())
        {
            if (plugin.IsBuiltIn || !blocklist.IsBlocked(plugin.Id, plugin.Version))
            {
                continue;
            }

            if (service.Disable(plugin.Id))
            {
                revoked.Add(plugin.Id);
                _log($"插件 {plugin.Id} v{plugin.Version} 命中下架名单，已禁用。");
            }
        }

        return revoked;
    }
}
