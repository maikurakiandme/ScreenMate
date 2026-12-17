using System.Text.Json;
using ScreenMate.App.Monitoring;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Net;
using ScreenMate.Core.Secrets;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;
using ScreenMate.Plugins;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 插件数据桥的方法注册（宿主实现插件能调用的全部能力）。
///
/// <para>从组合根里抽出来的原因：<c>App.xaml.cs</c> 会长到几千行，而这部分逻辑
/// 是「可独立读、独立测」的边界代码（docs/design/15 §P2-1）。</para>
///
/// <para>安全边界（宿主强制，插件绕不过去）：
/// - 权限：方法声明了 requiredPermission 时，调用方插件必须在 manifest 里声明该权限；
/// - 网络：走 <see cref="NetProxy"/>（禁内网、手动跟随重定向并逐跳校验）；
/// - 密钥：明文永不进插件，只由宿主注入请求头；请求 URL 受插件自己声明的前缀白名单约束，
///   并且有频率上限（见 <see cref="SecretUsageLimiter"/>）。</para>
/// </summary>
public sealed class PluginBridge
{
    private readonly BridgeDispatcher _dispatcher;
    private readonly PluginCatalog _catalog;
    private readonly PluginSettingsStore _pluginSettings;
    private readonly PluginStorageStore? _storage;
    private readonly SecretStore _secrets;
    private readonly Func<bool> _netProxyEnabled;
    private readonly Action<string, object> _sendEvent;
    private readonly Action<IReadOnlyList<LayoutItem>> _saveLayout;
    private readonly Action _cancelLayout;
    private readonly Action _resetLayout;
    private readonly Action<LayoutEditorPrefs> _saveLayoutPrefs;
    private readonly Func<IReadOnlyList<PluginDescriptor>>? _listDisabledPlugins;
    private readonly Func<string, bool, bool>? _setPluginEnabled;
    private readonly IAppLog _log;
    private readonly Func<string> _primaryScreen;
    private readonly Func<string[]> _secondaryScreens;
    private readonly NetProxy _netProxy;
    private readonly SecretUsageLimiter _secretLimiter;

    /// <summary>系统状态快照（CPU / 内存 / 温度 / 风扇 / GPU），后台采样。</summary>
    private readonly SystemStatsProvider _systemStats;

    /// <summary>托盘信息区（宿主所有；插件通过 tray.publish 往里发布内容）。</summary>
    private readonly TrayInfoService _trayInfo;

    public PluginBridge(
        BridgeDispatcher dispatcher,
        PluginCatalog catalog,
        PluginSettingsStore pluginSettings,
        SecretStore secrets,
        Func<bool> netProxyEnabled,
        Action<string, object> sendEvent,
        Action<IReadOnlyList<LayoutItem>> saveLayout,
        Action cancelLayout,
        Action resetLayout,
        Action<LayoutEditorPrefs> saveLayoutPrefs,
        IAppLog log,
        Func<string> primaryScreen,
        Func<string[]> secondaryScreens,
        SystemStatsProvider systemStats,
        NetProxy? netProxy = null,
        SecretUsageLimiter? secretLimiter = null,
        TrayInfoService? trayInfo = null,
        PluginStorageStore? pluginStorage = null,
        Func<IReadOnlyList<PluginDescriptor>>? listDisabledPlugins = null,
        Func<string, bool, bool>? setPluginEnabled = null)
    {
        _dispatcher = dispatcher;
        _catalog = catalog;
        _pluginSettings = pluginSettings;
        _storage = pluginStorage;
        _secrets = secrets;
        _netProxyEnabled = netProxyEnabled;
        _sendEvent = sendEvent;
        _saveLayout = saveLayout;
        _cancelLayout = cancelLayout;
        _resetLayout = resetLayout;
        _saveLayoutPrefs = saveLayoutPrefs;
        _listDisabledPlugins = listDisabledPlugins;
        _setPluginEnabled = setPluginEnabled;
        _log = log;
        _primaryScreen = primaryScreen;
        _secondaryScreens = secondaryScreens;
        _netProxy = netProxy ?? new NetProxy();
        _secretLimiter = secretLimiter ?? new SecretUsageLimiter();
        _trayInfo = trayInfo ?? new TrayInfoService();
        _systemStats = systemStats;
    }

    /// <summary>把全部桥方法注册到分发器。</summary>
    public void Register()
    {
        _dispatcher.Register("time.now", _ => DateTimeOffset.UtcNow.ToString("O"), "time");

        _dispatcher.Register("system.info", _ => new
        {
            hostName = Environment.MachineName,
            os = Environment.OSVersion.VersionString,
            dotnet = Environment.Version.ToString(),
            app = "ScreenMate",
            primary = PrimaryScreen(),
            secondary = SecondaryScreens(),
        }, "system-stats");

        // 系统状态快照：后台线程采样，这里返回上一轮的结果（不卡 UI 线程）。
        // 结构见 ScreenMate.Core/Monitoring/SystemSnapshot.cs。
        _dispatcher.Register("system.stats", _ => _systemStats.GetSnapshot(), "system-stats");

        _dispatcher.Register("settings.get", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            return pluginId is null
                ? new Dictionary<string, object?>()
                : _pluginSettings.Load(pluginId).ToDictionary(p => p.Key, p => (object?)p.Value);
        });

        _dispatcher.Register("settings.set", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (pluginId is null)
            {
                throw new InvalidOperationException("settings.set 缺少 pluginId。");
            }

            var current = _pluginSettings.Load(pluginId).ToDictionary(p => p.Key, p => p.Value);
            if (parameters.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in values.EnumerateObject())
                {
                    current[prop.Name] = prop.Value.Clone();
                }
            }

            _pluginSettings.Save(pluginId, current);
            _catalog.Invalidate();
            _sendEvent("settingsChanged", new { pluginId, settings = current });
            _log.Info($"插件 {pluginId} 设置已更新。");
            return true;
        });

        _dispatcher.Register("ui.setSize", _ => true);

        // ---- 插件私有存储（ctx.storage，规范 docs/design/42）-------------------------
        // 按桥调用身份（pluginId）分文件，UTF-8 JSON 值；key 与容量由 PluginStorageStore 强制。
        _dispatcher.Register("storage.get", parameters =>
        {
            var pluginId = RequireStoragePluginId(parameters);
            var key = BridgeParameters.ReadString(parameters, "key");
            var value = Storage().Get(pluginId, key);
            return new { value = value.HasValue ? value.Value.Clone() : (JsonElement?)null };
        });

        _dispatcher.Register("storage.set", parameters =>
        {
            var pluginId = RequireStoragePluginId(parameters);
            var key = BridgeParameters.ReadString(parameters, "key");
            if (!parameters.TryGetProperty("value", out var value))
            {
                throw new InvalidOperationException("storage.set 缺少 value。");
            }

            Storage().Set(pluginId, key, value);
            return true;
        });

        _dispatcher.Register("storage.remove", parameters =>
        {
            var pluginId = RequireStoragePluginId(parameters);
            var key = BridgeParameters.ReadString(parameters, "key");
            return Storage().Remove(pluginId, key);
        });

        // ---- 托盘信息区（docs/archive/25）----------------------------------------
        // 托盘是**宿主的能力**：宿主负责渲染、定位、主题、显隐，插件只提供内容。
        // 插件通过 tray.publish 提交结构化分区；内容校验全在宿主（上限、长度、颜色格式）。

        _dispatcher.Register("tray.publish", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (string.IsNullOrEmpty(pluginId))
            {
                throw new InvalidOperationException("tray.publish 缺少 pluginId。");
            }

            if (!TrayInfoParser.TryParse(parameters, pluginId, out var sections, out var error))
            {
                throw new InvalidOperationException(error);
            }

            if (_trayInfo.Publish(pluginId, sections))
            {
                _log.Info($"[tray.publish] 插件 {pluginId} 发布了 {sections.Count} 个分区。");
            }

            return true;
        }, "tray");

        _dispatcher.Register("tray.clear", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (string.IsNullOrEmpty(pluginId))
            {
                throw new InvalidOperationException("tray.clear 缺少 pluginId。");
            }

            _trayInfo.Clear(pluginId);
            _log.Info($"[tray.clear] 插件 {pluginId} 清空了托盘内容。");
            return true;
        }, "tray");

        // ---- 副屏布局（docs/design/13-cursor-boundary-and-layout.md）----
        // 页面在编辑模式下把卡片的位置尺寸回传（比例 0..1）；宿主落盘并重写 layout.json。

        _dispatcher.Register("layout.save", parameters =>
        {
            var items = BridgeParameters.ParseLayoutItems(parameters);
            _saveLayout(items);
            _log.Info($"副屏布局已保存（{items.Count} 张卡片）。");
            return true;
        });

        _dispatcher.Register("layout.cancel", _ =>
        {
            _log.Info("已取消副屏布局编辑。");
            _cancelLayout();
            return true;
        });

        _dispatcher.Register("layout.reset", _ =>
        {
            _log.Info("副屏布局已重置为网格。");
            _resetLayout();
            return true;
        });

        // 编辑辅助偏好（网格显隐 / 吸附 / 密度）：只落设置，不影响布局数据（docs/design/23）。
        _dispatcher.Register("layout.prefs", parameters =>
        {
            var prefs = BridgeParameters.ParseLayoutEditorPrefs(parameters);
            _saveLayoutPrefs(prefs);
            _log.Info($"布局编辑器偏好已保存：网格 {prefs.GridVisible}，吸附 {prefs.SnapEnabled}，密度 {prefs.Density}。");
            return true;
        });

        // 编辑模式插件开关（仅宿主页面可调，插件 iframe 被 BridgeCaller.HostOnlyMethods 拒绝）：
        // 列出当前已安装但未启用的插件，供「添加插件」面板选择；启用/禁用同步写回设置并刷新仪表盘。
        _dispatcher.Register("plugins.listAvailable", _ =>
        {
            var list = _listDisabledPlugins?.Invoke() ?? Array.Empty<PluginDescriptor>();
            return list.Select(d => new
            {
                id = d.Id,
                name = d.Name,
                description = d.Description ?? string.Empty,
                icon = d.Icon ?? string.Empty,
                iconGlyph = d.IconGlyph ?? string.Empty,
                version = d.Version,
                size = new { w = d.Width, h = d.Height },
                minSize = d.MinWidth > 0 || d.MinHeight > 0 ? new { w = d.MinWidth, h = d.MinHeight } : null,
            }).ToArray();
        });

        _dispatcher.Register("plugins.setEnabled", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (string.IsNullOrWhiteSpace(pluginId) || !PluginStandard.IsValidId(pluginId))
            {
                throw new InvalidOperationException("plugins.setEnabled 缺少合法的 pluginId。");
            }

            if (!parameters.TryGetProperty("enabled", out var enabledEl)
                || enabledEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new InvalidOperationException("plugins.setEnabled 缺少布尔参数 enabled。");
            }

            var enabled = BridgeParameters.ReadBool(parameters, "enabled");
            var changed = _setPluginEnabled?.Invoke(pluginId, enabled) ?? false;
            return new { ok = true, changed };
        });

        _dispatcher.Register("log", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters) ?? "unknown";
            _log.Info($"[plugin:{pluginId}] {BridgeParameters.ReadMessage(parameters)}");
            return true;
        });

        // net.fetch：受控网络代理（协议/内网/超时/体积边界见 docs/design/04-plugin-ecosystem.md）。
        _dispatcher.RegisterAsync("net.fetch", async parameters =>
        {
            if (!_netProxyEnabled())
            {
                throw new InvalidOperationException("网络代理已关闭（可在设置里开启）。");
            }

            var url = BridgeParameters.ReadString(parameters, "url");
            var method = BridgeParameters.ReadString(parameters, "method") is { Length: > 0 } m ? m : "GET";
            var body = parameters.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == JsonValueKind.String
                ? bodyEl.GetString()
                : null;
            var timeout = parameters.TryGetProperty("timeoutMs", out var timeoutEl) && timeoutEl.ValueKind == JsonValueKind.Number
                ? timeoutEl.GetInt32()
                : NetProxy.DefaultTimeoutMs;

            var headers = ReadHeaders(parameters);

            var response = await _netProxy.FetchAsync(new NetFetchRequest(url, method, headers, body, timeout));
            _log.Info($"[net.fetch] {method} {url} → {response.Status} {response.Error}");
            return new
            {
                ok = response.Ok,
                status = response.Status,
                contentType = response.ContentType,
                body = response.Body,
                error = response.Error,
            };
        }, "net");

        // secrets.list：只返回密钥的元信息（有没有配、什么时候配的）——**永不含明文**。
        _dispatcher.Register("secrets.list", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (string.IsNullOrEmpty(pluginId))
            {
                return Array.Empty<object>();
            }

            var descriptor = _catalog.Find(pluginId);
            if (descriptor is null || descriptor.Secrets.Count == 0)
            {
                return Array.Empty<object>();
            }

            var metadata = _secrets.GetMetadata(pluginId, descriptor.Secrets.Select(s => s.Key));
            return metadata
                .Select(m =>
                {
                    var declared = descriptor.Secrets.First(s => string.Equals(s.Key, m.Key, StringComparison.OrdinalIgnoreCase));
                    return new
                    {
                        key = m.Key,
                        label = declared.Label,
                        configured = m.Configured,
                        updatedAt = m.UpdatedAt,
                    };
                })
                .ToArray();
        }, "net");

        // net.fetchSecret：宿主代持密钥发请求——插件拿不到密钥，只能拿到响应体。
        // 约束见 docs/design/12-token-usage-plugin.md 与 docs/design/15 §P0-2：
        // 内置插件限定 + URL 前缀白名单 + 频率上限 + 必须是 https。
        _dispatcher.RegisterAsync("net.fetchSecret", async parameters =>
        {
            if (!_netProxyEnabled())
            {
                throw new InvalidOperationException("网络代理已关闭（可在设置里开启）。");
            }

            var pluginId = BridgeParameters.ReadPluginId(parameters);
            var secretKey = BridgeParameters.ReadString(parameters, "secret");
            var url = BridgeParameters.ReadString(parameters, "url");
            if (string.IsNullOrEmpty(pluginId))
            {
                throw new InvalidOperationException("net.fetchSecret 缺少 pluginId。");
            }

            var descriptor = _catalog.Find(pluginId);
            if (descriptor is null)
            {
                throw new InvalidOperationException($"找不到插件 {pluginId}。");
            }

            if (!descriptor.IsBuiltIn)
            {
                throw new InvalidOperationException("密钥桥只对内置插件开放。");
            }

            var secretDef = descriptor.Secrets
                .FirstOrDefault(s => string.Equals(s.Key, secretKey, StringComparison.OrdinalIgnoreCase));
            if (secretDef is null)
            {
                throw new InvalidOperationException($"插件未声明密钥 {secretKey}。");
            }

            if (!_secrets.TryGet(pluginId, secretDef.Key, out var secretValue))
            {
                throw new InvalidOperationException($"尚未配置密钥「{secretDef.Label}」（到设置 → 插件里填）。");
            }

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException("带密钥的请求必须是 https。");
            }

            // URL 必须落在插件自己声明的白名单里（声明了前缀就按前缀判）。
            if (!PluginSecretPolicy.IsUrlAllowed(secretDef, url, out var policyReason))
            {
                throw new InvalidOperationException(policyReason);
            }

            // 频率上限：防止冒用者拿用户的 Key 无限刷（docs/design/15 §P0-2）。
            if (!_secretLimiter.TryAcquire(pluginId, secretDef.Key, DateTimeOffset.UtcNow))
            {
                _log.Warn($"[net.fetchSecret] {pluginId}/{secretDef.Key} 触发频率上限，已拒绝。");
                throw new InvalidOperationException("带密钥的请求过于频繁，请稍后再试。");
            }

            var method = BridgeParameters.ReadString(parameters, "method") is { Length: > 0 } m2 ? m2 : "GET";
            var body = parameters.TryGetProperty("body", out var bodyEl2) && bodyEl2.ValueKind == JsonValueKind.String
                ? bodyEl2.GetString()
                : null;
            var timeout = parameters.TryGetProperty("timeoutMs", out var timeoutEl2) && timeoutEl2.ValueKind == JsonValueKind.Number
                ? timeoutEl2.GetInt32()
                : NetProxy.DefaultTimeoutMs;

            var secretHeaders = ReadHeaders(parameters);

            // 鉴权头由宿主注入，插件传同名头也会被覆盖。
            var authHeader = BridgeParameters.ReadOptionalString(parameters, "authHeader") ?? "Authorization";
            var authPrefix = BridgeParameters.ReadOptionalString(parameters, "authPrefix") ?? "Bearer ";
            secretHeaders[authHeader] = authPrefix + secretValue;

            var secretResponse = await _netProxy.FetchAsync(new NetFetchRequest(url, method, secretHeaders, body, timeout));
            _log.Info($"[net.fetchSecret] {method} {url} → {secretResponse.Status} {secretResponse.Error}");
            return new
            {
                ok = secretResponse.Ok,
                status = secretResponse.Status,
                contentType = secretResponse.ContentType,
                body = secretResponse.Body,
                error = secretResponse.Error,
            };
        }, "net");
    }

    private PluginStorageStore Storage()
        => _storage ?? throw new InvalidOperationException("插件存储不可用。");

    private static string RequireStoragePluginId(JsonElement parameters)
    {
        var pluginId = BridgeParameters.ReadPluginId(parameters);
        if (pluginId is null || !PluginStandard.IsValidId(pluginId))
        {
            throw new InvalidOperationException("storage 调用缺少合法的 pluginId。");
        }

        return pluginId;
    }

    private static Dictionary<string, string> ReadHeaders(JsonElement parameters)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (parameters.TryGetProperty("headers", out var headersEl) && headersEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in headersEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    headers[prop.Name] = prop.Value.GetString() ?? string.Empty;
                }
            }
        }

        return headers;
    }

    /// <summary>主屏描述（供 system.info 返回）。</summary>
    private string PrimaryScreen() => _primaryScreen();

    /// <summary>副屏列表（供 system.info 返回）。</summary>
    private string[] SecondaryScreens() => _secondaryScreens();
}
