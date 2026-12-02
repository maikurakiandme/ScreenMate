using System.Drawing;
using System.Windows.Forms;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;
using ScreenMate.Core.Usage;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘图标：左键切换接管/正常，右键菜单（接管、重新加载、导入插件、设置、场景、退出）。
/// 「场景」子菜单在每次打开菜单时重建，永远反映最新场景列表。
///
/// <para><b>托盘信息区</b>（docs/design/25）：悬停托盘图标 → 弹出宿主的信息区窗口，
/// 内容由插件/宿主往 <see cref="TrayInfoService"/> 里发布；本类只管
/// <b>什么时候弹、弹在哪、什么时候收</b>。</para>
///
/// <para>三条硬规矩（都是踩过的坑）：
/// <list type="bullet">
/// <item>悬停 <b>500ms</b> 才弹（跟系统气泡一个节奏，鼠标扫过不弹）；</item>
/// <item><b>右键菜单打开期间不弹</b>（v1.7.1 的浮窗会盖住菜单，菜单点不动）；</item>
/// <item>浮窗底边贴在<b>容器顶边 - 4 DIP</b>（容器 = 任务栏 / 溢出浮层面板），与系统气泡对齐。</item>
/// </list></para>
/// </summary>
public sealed class TrayIconController : IDisposable
{
    /// <summary>悬停多久才弹信息区（与系统气泡节奏一致）。</summary>
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(500);

    private readonly NotifyIcon _notifyIcon;
    private readonly Icon? _idleIcon;
    private readonly Icon? _activeIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _takeoverItem;
    private readonly ToolStripMenuItem _reloadItem;
    private readonly ToolStripMenuItem _layoutEditItem;
    private readonly ToolStripMenuItem _importItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _simulationItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly Func<Task> _onToggle;
    private readonly Action _onReload;
    private readonly Action _onSettings;
    private readonly Action _onExit;
    private readonly Action<bool>? _onSimulationChanged;
    private readonly Action? _onImportPlugin;
    private readonly Func<IReadOnlyList<Scene>>? _sceneProvider;
    private readonly Func<string>? _activeSceneId;
    private readonly Action<string>? _onSceneSelected;
    private readonly Action? _onOpenLogDirectory;
    private readonly ToolStripMenuItem _logItem;
    private readonly Func<IReadOnlyList<DisplayInfo>>? _displayProvider;
    private readonly Func<string>? _selectedDisplayId;
    private readonly Action<string>? _onDisplaySelected;
    private readonly Action? _onLayoutEdit;

    /// <summary>托盘信息区（宿主所有；插件往这里发布内容）。</summary>
    private readonly TrayInfoService _trayInfo;

    /// <summary>UI 线程调度器（发布方可能在后台线程 → 要切回来）。</summary>
    private readonly System.Windows.Threading.Dispatcher _dispatcher;

    /// <summary>托盘提示的第一行（模式行）。</summary>
    private string _tooltipMode = "ScreenMate";

    /// <summary>自绘的信息区窗口（第一次需要时才创建，避免拖慢启动）。</summary>
    private TrayInfoWindow? _infoWindow;

    /// <summary>悬停轮询：托盘图标的悬停事件在溢出区不触发（见 TrayIconLocator），只能轮询光标位置。</summary>
    private readonly System.Windows.Threading.DispatcherTimer _hoverTimer;

    /// <summary>光标开始停在托盘图标上的时刻（用于 500ms 延迟）。</summary>
    private DateTimeOffset? _hoverSince;

    /// <summary>缓存的托盘图标矩形（UIA 查一次约 30ms → 缓存 2s）。</summary>
    private NativeMethods.RECT _iconRect;

    private bool _iconRectValid;
    private DateTimeOffset _iconRectAt;

    /// <summary>预览模式（--tray-preview）：信息区摆在屏幕中央、不自动隐藏。</summary>
    private bool _trayPreview;

    /// <summary>上次写进托盘的完整提示文字（没变化就别反复 Shell_NotifyIcon）。</summary>
    private string _lastTooltip = "ScreenMate";

    public TrayIconController(
        string iconPath,
        TrayInfoService trayInfo,
        Func<Task> onToggle,
        Action onReload,
        Action onSettings,
        Action onExit,
        Action<bool>? onSimulationChanged = null,
        Action? onImportPlugin = null,
        Func<IReadOnlyList<Scene>>? sceneProvider = null,
        Func<string>? activeSceneId = null,
        Action<string>? onSceneSelected = null,
        Action? onOpenLogDirectory = null,
        Func<IReadOnlyList<DisplayInfo>>? displayProvider = null,
        Func<string>? selectedDisplayId = null,
        Action<string>? onDisplaySelected = null,
        string? activeIconPath = null,
        Action? onLayoutEdit = null)
    {
        _trayInfo = trayInfo;
        _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _onToggle = onToggle;
        _onReload = onReload;
        _onSettings = onSettings;
        _onExit = onExit;
        _onSimulationChanged = onSimulationChanged;
        _onImportPlugin = onImportPlugin;
        _sceneProvider = sceneProvider;
        _activeSceneId = activeSceneId;
        _onSceneSelected = onSceneSelected;
        _onOpenLogDirectory = onOpenLogDirectory;
        _displayProvider = displayProvider;
        _selectedDisplayId = selectedDisplayId;
        _onDisplaySelected = onDisplaySelected;
        _onLayoutEdit = onLayoutEdit;

        _takeoverItem = new ToolStripMenuItem("接管模式（副屏专用）")
        {
            CheckOnClick = false,
        };
        _takeoverItem.Click += (_, _) => _ = SafeToggleAsync();

        _reloadItem = new ToolStripMenuItem("重新加载副屏内容");
        _reloadItem.Click += (_, _) => _onReload();

        _layoutEditItem = new ToolStripMenuItem("编辑副屏布局…")
        {
            CheckOnClick = false,
        };
        _layoutEditItem.Click += (_, _) => _onLayoutEdit?.Invoke();

        _importItem = new ToolStripMenuItem("导入插件…");
        _importItem.Click += (_, _) => _onImportPlugin?.Invoke();

        _settingsItem = new ToolStripMenuItem("设置…");
        _settingsItem.Click += (_, _) => _onSettings();

        _logItem = new ToolStripMenuItem("打开日志目录");
        _logItem.Click += (_, _) => _onOpenLogDirectory?.Invoke();

        _simulationItem = new ToolStripMenuItem("开发：模拟副屏（无外接屏调试）")
        {
            CheckOnClick = true,
        };
        _simulationItem.Click += (_, _) => _onSimulationChanged?.Invoke(_simulationItem.Checked);

        _exitItem = new ToolStripMenuItem("退出 ScreenMate");
        _exitItem.Click += (_, _) => _onExit();

        _menu = new ContextMenuStrip();
        _menu.Opening += (_, _) => RebuildMenu();
        RebuildMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadIcon(iconPath),
            Text = "ScreenMate",
            Visible = true,
            ContextMenuStrip = _menu,
        };

        // 接管态图标（与正常态一眼能分开）：正常 = 空心主屏，接管 = 实心高亮主屏。
        _idleIcon = LoadIcon(iconPath);
        _activeIcon = activeIconPath is null ? null : LoadIcon(activeIconPath);
        if (_activeIcon is not null)
        {
            _notifyIcon.Icon = _idleIcon;
        }

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _ = SafeToggleAsync();
            }
        };

        // 悬停托盘图标 → 弹出信息区（系统提示里不再放内容，两份信息会重叠）。
        _hoverTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _hoverTimer.Tick += OnHoverTick;
        _hoverTimer.Start();

        // 菜单打开时收信息区；菜单可见期间也不再弹（否则浮窗盖住菜单，菜单点不动）。
        _menu.Opening += (_, _) => CloseInfoWindow();

        // 插件/宿主发布了新内容 → 刷新已打开的信息区。
        _trayInfo.Changed += OnTrayInfoChanged;
    }

    /// <summary>重建右键菜单（场景列表可能随时变化，每次打开菜单时拉最新）。</summary>
    private void RebuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add(_takeoverItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_reloadItem);
        _menu.Items.Add(_layoutEditItem);
        _menu.Items.Add(_importItem);
        _menu.Items.Add(_settingsItem);
        _menu.Items.Add(_logItem);

        var scenes = _sceneProvider?.Invoke() ?? Array.Empty<Scene>();
        if (scenes.Count > 0)
        {
            var active = _activeSceneId?.Invoke() ?? string.Empty;
            var sceneMenu = new ToolStripMenuItem("场景");

            foreach (var scene in scenes)
            {
                var id = scene.Id;
                var item = new ToolStripMenuItem(scene.Name)
                {
                    Checked = string.Equals(id, active, StringComparison.OrdinalIgnoreCase),
                };
                item.Click += (_, _) => _onSceneSelected?.Invoke(id);
                sceneMenu.DropDownItems.Add(item);
            }

            _menu.Items.Add(sceneMenu);
        }

        var displays = _displayProvider?.Invoke() ?? Array.Empty<DisplayInfo>();
        if (displays.Count > 1)
        {
            var selected = _selectedDisplayId?.Invoke() ?? string.Empty;
            var displayMenu = new ToolStripMenuItem("接管副屏");

            foreach (var display in displays)
            {
                var id = display.Id;
                var item = new ToolStripMenuItem(display.Label)
                {
                    Checked = string.Equals(id, selected, StringComparison.OrdinalIgnoreCase),
                };
                item.Click += (_, _) => _onDisplaySelected?.Invoke(id);
                displayMenu.DropDownItems.Add(item);
            }

            _menu.Items.Add(displayMenu);
        }

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_simulationItem);
        _menu.Items.Add(_exitItem);
    }

    /// <summary>更新托盘菜单的勾选状态与提示文字。</summary>
    public void SetTakeoverState(bool active, string detail)
    {
        _takeoverItem.Text = active ? "接管模式（已启用）" : "接管模式（副屏专用）";
        _takeoverItem.Checked = active;
        _tooltipMode = detail;
        UpdateTooltip();

        // 模式变了 → 信息区内容（标题行）要跟着变，先收起来避免显示旧模式。
        CloseInfoWindow();

        // 切换托盘图标（接管态一眼可辨）。
        if (_activeIcon is not null)
        {
            _notifyIcon.Icon = active ? _activeIcon : _idleIcon;
        }
    }

    /// <summary>信息区内容变了 → 刷新窗口（开着的时候）与托盘提示。</summary>
    private void OnTrayInfoChanged()
    {
        // 发布方可能是后台取数线程（TokenUsage 的轮询）→ WPF/WinForms 对象只能在 UI 线程碰，
        // 这里必须切回 UI 线程（AGENTS.md：跨线程异常会变成「功能默默不生效」）。
        if (_dispatcher.CheckAccess())
        {
            ApplyTrayInfoChange();
            return;
        }

        _dispatcher.BeginInvoke(new Action(ApplyTrayInfoChange));
    }

    private void ApplyTrayInfoChange()
    {
        UpdateTooltip();

        if (_infoWindow is not null)
        {
            _infoWindow.SetContent(_tooltipMode, _trayInfo.Snapshot());
        }

        if (_trayPreview)
        {
            ShowTrayPreview();
        }
    }

    /// <summary>预览模式：把信息区摆在屏幕中央（--tray-preview），有真实数据用真实的，没数据用样例。</summary>
    public void EnableTrayPreview()
    {
        _trayPreview = true;
        ShowTrayPreview();
    }

    private void ShowTrayPreview()
    {
        try
        {
            _infoWindow ??= new TrayInfoWindow();
            var sections = _trayInfo.Snapshot();
            _infoWindow.SetContent(
                _tooltipMode,
                sections.Count > 0 ? sections : SampleSections());
            _infoWindow.ShowPreview();
        }
        catch (Exception)
        {
            // 预览失败不影响主流程。
        }
    }

    /// <summary>没有真实数据时的样例分区（只给预览用，排版效果与真实数据一致）。</summary>
    private static IReadOnlyList<TrayInfoSection> SampleSections() =>
        new[]
        {
            new TrayInfoSection(
                "token-usage", "minimax", "MiniMax",
                new[]
                {
                    new TrayInfoEntry("5h", 43, "17:14重置"),
                    new TrayInfoEntry("周", 92, "11-30重置", Low: true),
                },
                Accent: "#FF6452",
                AccentTo: "#9A0010"),
            new TrayInfoSection(
                "token-usage", "mimo", "MiMo",
                new[]
                {
                    new TrayInfoEntry("月", 78, "12-18到期"),
                },
                Accent: "#FB8147"),
            new TrayInfoSection(
                "sample", "weather", "天气",
                new[]
                {
                    new TrayInfoEntry("北京", null, "26° 多云"),
                },
                Icon: "🌤"),
        };

    /// <summary>拼装托盘提示文字。</summary>
    private void UpdateTooltip()
    {
        // 有内容 → 系统提示文字只留模式行（空文本 = shell 不弹提示）：
        // 内容改由自绘信息区显示，避免系统提示与浮窗重叠成两份。
        var hasContent = _trayInfo.HasContent;
        var text = hasContent ? string.Empty : _tooltipMode;
        text = TrayUsageFormatter.Truncate(text);

        if (string.Equals(text, _lastTooltip, StringComparison.Ordinal))
        {
            return;
        }

        _lastTooltip = text;
        _notifyIcon.Text = text;
    }

    /// <summary>
    /// 悬停轮询：光标停在托盘图标上 500ms → 显示信息区；离开 → 收起。
    /// （托盘图标的 MouseMove 在溢出区不触发，只能这样轮询。）
    /// </summary>
    private void OnHoverTick(object? sender, EventArgs e)
    {
        // 预览模式：信息区常驻屏幕中央，不受悬停逻辑影响。
        if (_trayPreview)
        {
            return;
        }

        var visible = _infoWindow is { IsVisible: true };

        // 右键菜单打开期间一律不弹信息区（浮窗会盖住菜单 → 菜单点不动）。
        if (_menu.Visible)
        {
            if (visible)
            {
                CloseInfoWindow();
            }

            _hoverSince = null;
            return;
        }

        if (!_trayInfo.HasContent)
        {
            if (visible)
            {
                CloseInfoWindow();
            }

            _hoverSince = null;
            return;
        }

        if (!NativeMethods.GetCursorPos(out var cursor))
        {
            return;
        }

        if (!visible && !TrayIconLocator.IsNearTaskbar(cursor))
        {
            _hoverSince = null;
            return;
        }

        if (!TryGetIconRect(out var iconRect))
        {
            if (visible)
            {
                CloseInfoWindow();
            }

            _hoverSince = null;
            return;
        }

        var overIcon = Contains(iconRect, cursor);

        if (!visible)
        {
            if (!overIcon)
            {
                _hoverSince = null;
                return;
            }

            // 悬停延迟：跟系统气泡一个节奏（鼠标扫过不弹）。
            _hoverSince ??= DateTimeOffset.UtcNow;
            if (DateTimeOffset.UtcNow - _hoverSince.Value < HoverDelay)
            {
                return;
            }

            ShowInfoWindow(iconRect);
            return;
        }

        // 已显示：鼠标离开图标、也不在信息区上 → 收起来。
        if (!overIcon && !_infoWindow!.ContainsPoint(cursor.X, cursor.Y, 24))
        {
            CloseInfoWindow();
        }
    }

    /// <summary>托盘图标矩形（UIA 查一次约 30ms → 缓存 2 秒）。</summary>
    private bool TryGetIconRect(out NativeMethods.RECT rect)
    {
        if (_iconRectValid && DateTimeOffset.UtcNow - _iconRectAt < TimeSpan.FromSeconds(2))
        {
            rect = _iconRect;
            return true;
        }

        if (TrayIconLocator.TryGetIconRect(out rect))
        {
            _iconRect = rect;
            _iconRectValid = true;
            _iconRectAt = DateTimeOffset.UtcNow;
            return true;
        }

        _iconRectValid = false;
        return false;
    }

    private static bool Contains(NativeMethods.RECT rect, NativeMethods.POINT point) =>
        point.X >= rect.Left && point.X <= rect.Right
        && point.Y >= rect.Top && point.Y <= rect.Bottom;

    /// <summary>显示信息区（锚在托盘图标上方，底边对齐系统气泡）。</summary>
    private void ShowInfoWindow(NativeMethods.RECT iconRect)
    {
        try
        {
            _infoWindow ??= new TrayInfoWindow();
            _infoWindow.SetContent(_tooltipMode, _trayInfo.Snapshot());
            var (anchor, anchorTop) = TrayIconLocator.GetAnchor(iconRect);
            _infoWindow.ShowNear(iconRect, anchor, anchorTop);
        }
        catch (Exception)
        {
            // 信息区起不来（例如会话受限）→ 静默降级，不影响托盘其它功能。
            CloseInfoWindow();
        }
    }

    /// <summary>收起信息区（并重置悬停计时）。</summary>
    private void CloseInfoWindow()
    {
        _infoWindow?.HideNow();
        _hoverSince = null;
    }

    /// <summary>
    /// 丢弃信息区窗口（下次悬停自动重建）。
    /// 渲染目标死掉后恢复用（docs/design/26）：旧窗口的每一条窗口消息都会抛异常，
    /// 只能换新窗口（新的 HwndTarget）。
    /// </summary>
    public void DropInfoWindow()
    {
        var window = _infoWindow;
        _infoWindow = null;
        _hoverSince = null;

        if (window is null)
        {
            return;
        }

        try
        {
            window.Close();
        }
        catch (Exception)
        {
            // 旧窗口已经不可救药；重建才是目的。
        }
    }

    /// <summary>同步「模拟副屏」勾选状态（供外部切换时回写）。</summary>
    public void SetSimulationState(bool enabled)
    {
        _simulationItem.Checked = enabled;
    }

    /// <summary>同步「编辑副屏布局」勾选状态（编辑模式开启时打勾）。</summary>
    public void SetLayoutEditModeState(bool enabled)
    {
        _layoutEditItem.Checked = enabled;
        _layoutEditItem.Text = enabled ? "退出布局编辑" : "编辑副屏布局…";
    }

    public void Notify(string title, string message)
    {
        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.ShowBalloonTip(2000);
    }

    private async Task SafeToggleAsync()
    {
        try
        {
            await _onToggle();
        }
        catch (Exception)
        {
            // 托盘回调吞掉异常，避免 unobserved task 打崩进程。
        }
    }

    private static Icon LoadIcon(string path)
    {
        if (File.Exists(path))
        {
            return new Icon(path);
        }

        return SystemIcons.Application;
    }

    public void Dispose()
    {
        _hoverTimer.Stop();
        _trayInfo.Changed -= OnTrayInfoChanged;
        _infoWindow?.HideNow();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
