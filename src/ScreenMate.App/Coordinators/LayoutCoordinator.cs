using ScreenMate.App.Hosting;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Takeover;
using ScreenMate.Plugins;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 副屏布局编辑的接线层（2026-12-04 从组合根抽出来）。
///
/// <para>三件事：页面回传（保存 / 取消 / 重置 / 编辑偏好）→ 落设置 + 重写 layout.json；
/// 进出编辑模式（要挂起光标裁剪）；把编辑状态推给页面与托盘。</para>
///
/// <para><b>为什么单独一类</b>：布局这块一头连着数据桥回调，一头连着控制器与页面事件，
/// 以前这些方法散在组合根各处（<c>SaveLayoutFromBridge</c> / <c>LayoutEditModePayload</c> /
/// <c>LogLayoutStateAsync</c> …），改布局功能要在 1800 行里来回跳。</para>
/// </summary>
public sealed class LayoutCoordinator
{
    private readonly SettingsMutator _settings;
    private readonly Func<TakeoverController?> _controller;
    private readonly Func<DashboardHost?> _dashboard;
    private readonly Action<string, object> _sendEvent;
    private readonly Action<bool> _setTrayEditState;
    private readonly Action<string> _notify;
    private readonly IAppLog _log;
    private readonly bool _diagnostics;
    private readonly Func<PluginService?>? _pluginService;
    private readonly Action<string, bool>? _syncSettingsWindow;
    private readonly Action? _kickTokenTray;

    public LayoutCoordinator(
        SettingsMutator settings,
        Func<TakeoverController?> controller,
        Func<DashboardHost?> dashboard,
        Action<string, object> sendEvent,
        Action<bool> setTrayEditState,
        Action<string> notify,
        IAppLog log,
        bool diagnostics,
        Func<PluginService?>? pluginService = null,
        Action<string, bool>? syncSettingsWindow = null,
        Action? kickTokenTray = null)
    {
        _settings = settings;
        _controller = controller;
        _dashboard = dashboard;
        _sendEvent = sendEvent;
        _setTrayEditState = setTrayEditState;
        _notify = notify;
        _log = log;
        _diagnostics = diagnostics;
        _pluginService = pluginService;
        _syncSettingsWindow = syncSettingsWindow;
        _kickTokenTray = kickTokenTray;
    }

    // ---- 页面回传 → 宿主落盘 -----------------------------------------------------

    /// <summary>页面保存布局：写成自由布局 → 落盘 → 重写 layout.json → 退出编辑模式。</summary>
    public void SaveFromBridge(IReadOnlyList<LayoutItem> items)
    {
        // 页面只能报「现在渲染出来的卡片」→ 直接整份覆盖会弄丢这次没渲染出来的插件的位置
        // （加载失败 / 刷新竞态）。合并规则见 Core/Settings/LayoutItemMerge：
        // 用户明确禁用的 → 位置清掉；只是这次没渲染出来的 → 保留原位。
        var merged = MergeWithExisting(items);
        _settings.Mutate(s =>
        {
            s.LayoutMode = LayoutModes.Free;
            s.Layout = merged;
        });
        WriteLayoutFile();
        SetEditMode(false);
    }

    /// <summary>把页面回传的布局与已保存的布局合并（保留未渲染出来但仍启用的插件的位置）。</summary>
    private List<LayoutItem> MergeWithExisting(IReadOnlyList<LayoutItem> items)
    {
        var service = _pluginService?.Invoke();
        if (service is null)
        {
            return items.ToList();
        }

        var installed = service.ListAll().Select(p => p.Id).ToList();
        var disabled = _settings.Live.DisabledPlugins.ToList();
        return LayoutItemMerge.Merge(items, _settings.Live.Layout, installed, disabled);
    }

    /// <summary>页面保存编辑辅助偏好（网格显隐/吸附/密度）：只落设置，不影响布局数据。</summary>
    public void SaveEditorPrefsFromBridge(LayoutEditorPrefs prefs)
        => _settings.Mutate(s => s.LayoutEditor = prefs);

    /// <summary>页面取消编辑：退出编辑模式（布局保持原样）。</summary>
    public void CancelFromBridge() => SetEditMode(false);

    /// <summary>页面重置布局：回到固定网格。</summary>
    public void ResetFromBridge()
    {
        _settings.Mutate(s =>
        {
            s.LayoutMode = LayoutModes.Grid;
            s.Layout = new List<LayoutItem>();
        });
        WriteLayoutFile();
        SetEditMode(false);
    }

    /// <summary>编辑模式「添加插件」：列出当前已安装但未启用的插件（按显示顺序）。</summary>
    public IReadOnlyList<PluginDescriptor> ListDisabledPlugins()
        => _pluginService?.Invoke()?.ListDisabled() ?? Array.Empty<PluginDescriptor>();

    /// <summary>编辑模式卡片叉号 / 添加插件：启用或禁用插件，并同步设置窗口与托盘。</summary>
    public bool SetPluginEnabledFromBridge(string pluginId, bool enabled)
    {
        var service = _pluginService?.Invoke();
        if (service is null)
        {
            return false;
        }

        var changed = service.SetEnabled(pluginId, enabled);
        if (!changed)
        {
            return false;
        }

        _syncSettingsWindow?.Invoke(pluginId, enabled);
        _kickTokenTray?.Invoke();
        _log.Info($"布局编辑：插件 {pluginId} 已{(enabled ? "启用" : "禁用")}。");
        return true;
    }

    // ---- 编辑模式 ---------------------------------------------------------------

    /// <summary>托盘：进入 / 退出「编辑副屏布局」模式。</summary>
    public void ToggleEditMode() => SetEditMode(!(_controller()?.LayoutEditMode ?? false));

    /// <summary>
    /// 进入 / 退出布局编辑模式。
    /// 编辑副屏布局必须能操作副屏，而接管模式下光标被裁在主屏 → 编辑期间挂起裁剪
    /// （见 docs/design/13-cursor-boundary-and-layout.md）。
    /// </summary>
    public void SetEditMode(bool enabled)
    {
        var controller = _controller();
        if (controller is null)
        {
            return;
        }

        if (enabled && !controller.IsActive)
        {
            _notify("先开启接管模式，再编辑布局。");
            return;
        }

        controller.SetLayoutEditMode(enabled);
    }

    /// <summary>启动后直接进入布局编辑模式（先接管，再解锁光标）。</summary>
    public async Task EnterEditModeAsync()
    {
        var controller = _controller();
        if (controller is null)
        {
            return;
        }

        if (!controller.IsActive)
        {
            await controller.EnterAsync();
        }

        SetEditMode(true);
    }

    /// <summary>控制器的编辑模式变化 → 推页面 + 托盘 + （诊断模式）自检。</summary>
    public void OnEditModeChanged(bool enabled)
    {
        _sendEvent("layoutEditMode", EditModePayload(enabled));
        _setTrayEditState(enabled);
        _ = LogStateAsync(enabled);
    }

    /// <summary>页面刚就绪时补发一次编辑状态（页面可能错过了早先的事件）。</summary>
    public void ResendStateIfActive()
    {
        if (_controller()?.LayoutEditMode == true)
        {
            _sendEvent("layoutEditMode", EditModePayload(true));
        }
    }

    /// <summary>布局编辑模式事件载荷：附带编辑辅助偏好（页面工具条的初始状态）。</summary>
    public object EditModePayload(bool enabled)
    {
        var prefs = _settings.Live.LayoutEditor ??= new LayoutEditorPrefs();
        return new
        {
            enabled,
            prefs = new
            {
                gridVisible = prefs.GridVisible,
                snapEnabled = prefs.SnapEnabled,
                density = LayoutEditorPrefs.NormalizeDensity(prefs.Density),
            },
        };
    }

    /// <summary>重写布局文件（页面下次加载 / 退出编辑模式时读取）。</summary>
    public void WriteLayoutFile()
        => _dashboard()?.WriteLayout(_settings.Live.LayoutMode, _settings.Live.Layout);

    /// <summary>布局编辑模式变化后跑一次页面自检（看页面是不是真的进入了编辑态）。</summary>
    private async Task LogStateAsync(bool enabled)
    {
        // 诊断模式才跑自检（否则页面侧没有可观测信息，只能得到「未开启」）。
        if (!_diagnostics)
        {
            return;
        }

        try
        {
            await Task.Delay(2500);

            var dashboard = _dashboard();
            if (dashboard is null)
            {
                return;
            }

            var report = await dashboard.RunSelfCheckAsync();
            _log.Info($"布局编辑模式 {(enabled ? "开启" : "关闭")}，页面状态：{report}");
        }
        catch (Exception ex)
        {
            _log.Warn($"布局状态自检失败：{ex.Message}");
        }
    }
}
