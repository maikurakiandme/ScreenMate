using System.Text.Json;
using ScreenMate.Core.Net;
using ScreenMate.Core.Secrets;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;
using ScreenMate.Core.Usage;
using ScreenMate.Plugins;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘用量提示的数据泵（宿主侧取数）。
///
/// <para><b>为什么宿主自己取数</b>：正常模式（未接副屏）下 WebView2 仪表盘不运行、token-usage 插件 JS
/// 不执行，托盘提示里的用量只能由宿主拿同一份密钥（宿主代持）去查。副屏仪表盘仍由插件 JS 自己取数渲染，
/// 两处解析是孪生实现（<see cref="TokenUsageParser"/> ↔ plugins/token-usage/index.js）。</para>
///
/// <para>这里只留胶水（读设置 → 带密钥取数 → 调解析 → 推给托盘），可测的解析/排版都在
/// <see cref="TokenUsageParser"/> / <see cref="TrayUsageFormatter"/>（有单测）。
/// 轮询必须用 App.RunInBackground 启动：推托盘文字要回 UI 线程，await 续体也必须留在 UI 线程
/// （这里所有 await 都不能 ConfigureAwait(false)）。</para>
/// </summary>
public sealed class TokenUsageTrayService : IDisposable
{
    /// <summary>token-usage 内置插件的 id（保留 id，见 AGENTS.md）。</summary>
    public const string PluginId = "token-usage";

    /// <summary>轮询粒度：每 30s 醒一次看要不要取数；真正的取数间隔是插件设置里的「刷新间隔」。</summary>
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);

    private const int FetchTimeoutMs = 15000;

    private readonly Func<PluginDescriptor?> _descriptor;
    private readonly Func<AppSettings> _settings;
    private readonly SecretStore _secrets;
    private readonly Action<string> _log;

    /// <summary>托盘信息区（宿主所有；本服务只是往里发布 token-usage 的分区）。</summary>
    private readonly TrayInfoService _trayInfo;

    private readonly NetProxy _net = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();

    /// <summary>每家 provider 最近一次成功的数据（取数失败时回退显示，标记「旧数据」）。</summary>
    private readonly Dictionary<string, (UsageProvider Provider, DateTimeOffset At)> _lastGood =
        new(StringComparer.OrdinalIgnoreCase);

    private DateTimeOffset? _lastAttempt;
    private volatile bool _kick;

    public TokenUsageTrayService(
        Func<PluginDescriptor?> descriptor,
        Func<AppSettings> settings,
        SecretStore secrets,
        Action<string> log,
        TrayInfoService trayInfo)
    {
        _descriptor = descriptor;
        _settings = settings;
        _secrets = secrets;
        _log = log;
        _trayInfo = trayInfo;
    }

    /// <summary>后台轮询入口（用 <c>App.RunInBackground</c> 启动）。跑完即退出，不会自己结束。</summary>
    public async Task RunAsync()
    {
        var token = _cts.Token;
        using var timer = new PeriodicTimer(TickInterval);

        try
        {
            do
            {
                try
                {
                    await TickAsync();
                }
                catch (Exception ex)
                {
                    _log($"[托盘用量] 刷新失败：{ex.Message}");
                }
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException)
        {
            // Dispose 取消：正常收尾。
        }
        catch (ObjectDisposedException)
        {
            // Dispose 竞态：正常收尾。
        }
    }

    /// <summary>设置保存后调用：下一轮立即取数（不用等刷新间隔）。</summary>
    public void Kick() => _kick = true;

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    // ---- 轮询 -----------------------------------------------------------------

    private async Task TickAsync()
    {
        var now = DateTimeOffset.Now;
        var descriptor = _descriptor();
        var settings = _settings();

        // 开关链：插件被禁用 / 网络代理关闭 / 托盘显示开关关掉 → 不显示（清掉旧文案）。
        var enabled = descriptor is not null
            && settings.NetProxyEnabled
            && !settings.DisabledPlugins.Contains(PluginId, StringComparer.OrdinalIgnoreCase)
            && IsShowInTray(descriptor);

        if (!enabled)
        {
            _lastAttempt = null; // 再开启时立即取数，不等间隔。
            Clear();
            return;
        }

        var interval = RefreshInterval(descriptor!);
        if (!_kick && _lastAttempt is { } last && now - last < interval)
        {
            return;
        }

        _kick = false;
        _lastAttempt = now;
        await RefreshAsync(descriptor!, now);
    }

    private async Task RefreshAsync(PluginDescriptor descriptor, DateTimeOffset now)
    {
        var providers = new List<UsageProvider>();
        var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dataTimes = new List<DateTimeOffset>();
        var stale = false;

        if (_secrets.Has(PluginId, "minimaxKey"))
        {
            var region = ReadString(descriptor, "minimaxRegion", "国内");
            var (provider, error) = await LoadAsync(
                descriptor, "minimaxKey", MinimaxEndpoints(region), TokenUsageParser.ParseMinimax, "MiniMax");
            stale |= Collect("minimax", "MiniMax", provider, error, now, providers, errors, dataTimes);
        }

        if (_secrets.Has(PluginId, "mimoKey"))
        {
            var region = ReadString(descriptor, "mimoRegion", "中国");
            var (provider, error) = await LoadAsync(
                descriptor, "mimoKey", new[] { MimoEndpoint(region) }, TokenUsageParser.ParseMimo, "MiMo");
            stale |= Collect("mimo", "MiMo", provider, error, now, providers, errors, dataTimes);
        }

        if (providers.Count == 0 && errors.Count == 0)
        {
            // 两个 Key 都没配：不显示（没用过这个插件的人不该被提示打扰）。
            Clear();
            return;
        }

        // 「旧数据」标记：数据时间取各家最旧的那份（混入旧数据时它就是块里最老的数据年龄）。
        var updatedAt = dataTimes.Count > 0 ? dataTimes.Min() : (DateTimeOffset?)null;
        var staleNote = stale && updatedAt is not null
            ? TrayUsageFormatter.FormatStaleNote(updatedAt.Value)
            : null;

        // 品牌色从插件 manifest 的 theme 取（颜色单一来源，副屏与托盘同源）。
        var sections = UsageSectionMapper.Build(providers, now, descriptor.Theme, errors, staleNote);

        // 取数彻底失败（连旧数据都没有）的 provider → 单独一个分区，只显示错误。
        foreach (var (id, error) in errors)
        {
            if (providers.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var title = descriptor.Theme is not null
                && descriptor.Theme.TryGetValue(id, out var themed)
                    ? themed.Name
                    : id;

            sections = sections
                .Append(new TrayInfoSection(UsageTraySource.Id, id, title, Array.Empty<TrayInfoEntry>(), Error: error))
                .ToList();
        }

        // 记一行结果，方便排查「托盘为什么没显示/显示不对」（用量百分比不是敏感数据）。
        _log($"[托盘用量] {TrayUsageFormatter.FormatSummary(sections)}{(staleNote is null ? string.Empty : " | " + staleNote)}");
        Publish(sections);
    }

    /// <summary>结果归档：成功进缓存；失败回退这家的旧数据并标记过期。</summary>
    private bool Collect(
        string id,
        string name,
        UsageProvider? provider,
        string? error,
        DateTimeOffset now,
        List<UsageProvider> providers,
        Dictionary<string, string> errors,
        List<DateTimeOffset> dataTimes)
    {
        if (provider is not null)
        {
            lock (_gate)
            {
                _lastGood[id] = (provider, now);
            }

            providers.Add(provider);
            dataTimes.Add(now);
            return false;
        }

        var stale = false;
        lock (_gate)
        {
            if (_lastGood.TryGetValue(id, out var cached))
            {
                providers.Add(cached.Provider);
                dataTimes.Add(cached.At);
                stale = true;
            }
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            errors[id] = $"{name}：{error!.Trim()}";
        }

        return stale;
    }

    /// <summary>带密钥查询一家 provider（依次试备选地址），失败返回错误文案。</summary>
    private async Task<(UsageProvider? Provider, string? Error)> LoadAsync(
        PluginDescriptor descriptor,
        string secretKey,
        IReadOnlyList<string> urls,
        Func<string?, TokenUsageParseResult> parse,
        string name)
    {
        var secretDef = descriptor.Secrets.FirstOrDefault(
            s => string.Equals(s.Key, secretKey, StringComparison.OrdinalIgnoreCase));
        if (secretDef is null)
        {
            return (null, $"{name}：manifest 未声明密钥");
        }

        if (!_secrets.TryGet(PluginId, secretKey, out var secret))
        {
            // 这家的 Key 没配：跳过，不算错误。
            return (null, null);
        }

        string? lastError = null;

        foreach (var url in urls)
        {
            // 带密钥的请求必须落在 manifest 的白名单里（与插件桥 net.fetchSecret 同一道防线）。
            if (!PluginSecretPolicy.IsUrlAllowed(secretDef, url, out var policyReason))
            {
                lastError = policyReason;
                continue;
            }

            NetFetchResponse response;
            try
            {
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    // 鉴权头由宿主注入（与 net.fetchSecret 一致）。
                    ["Authorization"] = "Bearer " + secret,
                };

                response = await _net.FetchAsync(new NetFetchRequest(url, "GET", headers, null, FetchTimeoutMs));
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                continue;
            }

            _log($"[托盘用量] GET {url} → {response.Status} {response.Error}");

            if (!response.Ok)
            {
                lastError = HttpError(response);

                // 401/403 是「Key 不对」，换域名也没用（与插件 JS 一致）。
                if (response.Status is 401 or 403)
                {
                    break;
                }

                continue;
            }

            var parsed = parse(response.Body);
            if (parsed.Ok)
            {
                return (parsed.Provider, null);
            }

            lastError = parsed.Error;

            // 鉴权失败换地址也没用（与插件 JS 一致）。
            if (string.Equals(parsed.Error, "Key 无效或与所选区域不匹配", StringComparison.Ordinal))
            {
                break;
            }
        }

        return (null, lastError ?? "查询失败");
    }

    private static string HttpError(NetFetchResponse response)
    {
        if (response.Status is 401 or 403)
        {
            return "Key 无效或与所选区域不匹配";
        }

        if (response.Status == 404)
        {
            return "接口地址不存在（厂商可能改了地址）";
        }

        return string.IsNullOrWhiteSpace(response.Error)
            ? $"请求失败（HTTP {response.Status}）"
            : response.Error!.Trim();
    }

    /// <summary>MiniMax 的查询地址（与插件 JS 的 minimaxEndpoints 同步：首选 + 旧地址备选）。</summary>
    private static IReadOnlyList<string> MinimaxEndpoints(string region) =>
        region == "国际"
            ? new[]
            {
                "https://www.minimax.io/v1/token_plan/remains",
                "https://api.minimax.io/v1/token_plan/remains",
            }
            : new[]
            {
                "https://www.minimax.cn/v1/token_plan/remains",
                "https://api.minimaxi.com/v1/token_plan/remains",
                "https://www.minimaxi.com/v1/api/openplatform/coding_plan/remains",
            };

    /// <summary>MiMo 的查询地址（与插件 JS 的 loadMimo 同步）。</summary>
    private static string MimoEndpoint(string region)
    {
        var host = region == "新加坡" ? "token-plan-sgp.xiaomimimo.com" : "token-plan-cn.xiaomimimo.com";
        return $"https://{host}/v1/platform/token_plan";
    }

    // ---- 插件设置读取 -----------------------------------------------------------

    /// <summary>托盘显示开关（manifest 默认 true；插件设置里关掉就不显示）。</summary>
    private static bool IsShowInTray(PluginDescriptor descriptor) =>
        !descriptor.Settings.TryGetValue("showInTray", out var value) || PluginSettingValue.ToBoolean(value);

    /// <summary>取数间隔（插件设置「刷新间隔（分钟）」，钳到 1..60，默认 5——与插件 JS 同规则）。</summary>
    private static TimeSpan RefreshInterval(PluginDescriptor descriptor)
    {
        var minutes = 5.0;
        if (descriptor.Settings.TryGetValue("refreshMinutes", out var value) && value.ValueKind == JsonValueKind.Number)
        {
            minutes = value.GetDouble();
        }

        if (!double.IsFinite(minutes) || minutes <= 0)
        {
            minutes = 5;
        }

        return TimeSpan.FromMinutes(Math.Min(60, Math.Max(1, minutes)));
    }

    private static string ReadString(PluginDescriptor descriptor, string key, string fallback) =>
        descriptor.Settings.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    /// <summary>把分区发布到托盘信息区（宿主所有；插件只提供内容）。</summary>
    private void Publish(IReadOnlyList<TrayInfoSection> sections) =>
        _trayInfo.Publish(UsageTraySource.Id, sections);

    /// <summary>清掉 token-usage 在信息区里的内容（插件关掉 / 密钥删了）。</summary>
    private void Clear() => _trayInfo.Clear(UsageTraySource.Id);
}
