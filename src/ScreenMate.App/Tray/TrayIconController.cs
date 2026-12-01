using System.Drawing;
using System.Windows.Forms;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Usage;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘图标：左键切换接管/正常，右键菜单（接管、重新加载、导入插件、设置、场景、退出）。
/// 「场景」子菜单在每次打开菜单时重建，永远反映最新场景列表。
/// </summary>
public sealed class TrayIconController : IDisposable
{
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

    /// <summary>托盘提示的第一行（模式行）。</summary>
    private string _tooltipMode = "ScreenMate";

    /// <summary>托盘浮窗里的用量行（结构化；null / 空 = 不显示）。</summary>
    private IReadOnlyList<UsageRow> _usageRows = Array.Empty<UsageRow>();

    /// <summary>托盘浮窗里的错误行（每家一条，取数失败时显示）。</summary>
    private IReadOnlyList<string> _usageErrors = Array.Empty<string>();

    /// <summary>旧数据标记（取数失败回退旧数据时显示；null = 数据新鲜）。</summary>
    private string? _staleNote;

    /// <summary>自绘的用量浮窗（第一次需要时才创建，避免拖慢启动）。</summary>
    private UsagePopupWindow? _usagePopup;

    /// <summary>悬停轮询：托盘图标的悬停事件在溢出区不触发（见 TrayIconLocator），只能轮询光标位置。</summary>
    private readonly System.Windows.Threading.DispatcherTimer _hoverTimer;

    /// <summary>缓存的托盘图标矩形（UIA 查一次约 30ms → 缓存 2s）。</summary>
    private NativeMethods.RECT _iconRect;

    private bool _iconRectValid;
    private DateTimeOffset _iconRectAt;

    /// <summary>预览模式（--usage-preview）：浮窗摆在屏幕中央、不自动隐藏。</summary>
    private bool _usagePreview;

    /// <summary>上次写进托盘的完整提示文字（没变化就别反复 Shell_NotifyIcon）。</summary>
    private string _lastTooltip = "ScreenMate";

    public TrayIconController(
        string iconPath,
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

        // 悬停托盘图标 → 弹出自绘的用量浮窗（系统 tooltip 里不再放用量，两份信息会重叠）。
        _hoverTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _hoverTimer.Tick += OnHoverTick;
        _hoverTimer.Start();

        _menu.Opening += (_, _) => _usagePopup?.HideNow();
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

        // 模式变了 → 浮窗内容（标题行）要跟着变，先收起来避免显示旧模式。
        _usagePopup?.HideNow();

        // 切换托盘图标（接管态一眼可辨）。
        if (_activeIcon is not null)
        {
            _notifyIcon.Icon = active ? _activeIcon : _idleIcon;
        }
    }

    /// <summary>
    /// 设置/清空托盘浮窗里的用量（悬停托盘图标时显示）。
    /// </summary>
    /// <param name="rows">用量行（每个额度窗口一行）。</param>
    /// <param name="errors">错误行（取数失败的提示）。</param>
    /// <param name="staleNote">旧数据标记（如「旧数据 12:34」）；null = 数据新鲜。</param>
    public void SetUsage(
        IReadOnlyList<UsageRow>? rows,
        IReadOnlyList<string>? errors = null,
        string? staleNote = null)
    {
        _usageRows = rows ?? Array.Empty<UsageRow>();
        _usageErrors = errors ?? Array.Empty<string>();
        _staleNote = staleNote;

        UpdateTooltip();

        // 浮窗正开着时数据变了 → 刷新内容（下次悬停也会重新拿）。
        if (_usagePopup is not null)
        {
            _usagePopup.SetContent(_tooltipMode, _usageRows, _usageErrors, _staleNote);
        }

        if (_usagePreview)
        {
            ShowUsagePreview();
        }
    }

    /// <summary>预览模式：把浮窗摆在屏幕中央（--usage-preview），有真实数据用真实的，没数据用样例。</summary>
    public void EnableUsagePreview()
    {
        _usagePreview = true;
        ShowUsagePreview();
    }

    private void ShowUsagePreview()
    {
        try
        {
            _usagePopup ??= new UsagePopupWindow();
            var rows = _usageRows.Count > 0 ? _usageRows : SampleRows();
            _usagePopup.SetContent(_tooltipMode, rows, _usageErrors, _staleNote);
            _usagePopup.ShowPreview();
        }
        catch (Exception)
        {
            // 预览失败不影响主流程。
        }
    }

    /// <summary>没有真实数据时的样例行（只给预览用，列宽/对齐效果与真实数据一致）。</summary>
    private static IReadOnlyList<UsageRow> SampleRows() =>
        new[]
        {
            new UsageRow("minimax", "MiniMax", "#FF6452", "5h", 43, 57, "17:14重置"),
            new UsageRow("minimax", "MiniMax", "#FF6452", "周", 92, 8, "11-30重置"),
            new UsageRow("mimo", "MiMo", "#FB8147", "月", 78, 22, "12-18到期"),
        };

    /// <summary>拼装托盘提示文字。</summary>
    private void UpdateTooltip()
    {
        // 有用量 → 系统提示文字只留模式行（空文本 = shell 不弹提示）：
        // 用量改由自绘浮窗显示，避免系统提示与浮窗重叠成两份。
        var hasUsage = _usageRows.Count > 0 || _usageErrors.Count > 0;
        var text = hasUsage ? string.Empty : _tooltipMode;
        text = TrayUsageFormatter.Truncate(text);

        if (string.Equals(text, _lastTooltip, StringComparison.Ordinal))
        {
            return;
        }

        _lastTooltip = text;
        _notifyIcon.Text = text;
    }

    /// <summary>
    /// 悬停轮询：光标在托盘图标上 → 显示浮窗；离开 → 隐藏。
    /// （托盘图标的 MouseMove 在溢出区不触发，只能这样轮询。）
    /// </summary>
    private void OnHoverTick(object? sender, EventArgs e)
    {
        // 预览模式：浮窗常驻屏幕中央，不受悬停逻辑影响。
        if (_usagePreview)
        {
            return;
        }

        var hasContent = _usageRows.Count > 0 || _usageErrors.Count > 0;
        var visible = _usagePopup is { IsVisible: true };

        if (!hasContent)
        {
            if (visible)
            {
                _usagePopup!.HideNow();
            }

            return;
        }

        if (!NativeMethods.GetCursorPos(out var cursor))
        {
            return;
        }

        if (!visible && !TrayIconLocator.IsNearTaskbar(cursor))
        {
            return;
        }

        if (!TryGetIconRect(out var iconRect))
        {
            if (visible)
            {
                _usagePopup!.HideNow();
            }

            return;
        }

        var overIcon = Contains(iconRect, cursor);
        if (!visible)
        {
            if (overIcon)
            {
                ShowUsagePopup(iconRect);
            }

            return;
        }

        // 已显示：鼠标离开图标、也不在浮窗上 → 收起来。
        if (!overIcon && !_usagePopup!.ContainsPoint(cursor.X, cursor.Y, 24))
        {
            _usagePopup.HideNow();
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

    /// <summary>显示用量浮窗（锚在托盘图标上方）。</summary>
    private void ShowUsagePopup(NativeMethods.RECT iconRect)
    {
        try
        {
            _usagePopup ??= new UsagePopupWindow();
            _usagePopup.SetContent(_tooltipMode, _usageRows, _usageErrors, _staleNote);
            _usagePopup.ShowNear(iconRect.Left, iconRect.Top, iconRect.Right, iconRect.Bottom);
        }
        catch (Exception)
        {
            // 浮窗起不来（例如会话受限）→ 静默降级，不影响托盘其它功能。
            _usagePopup?.HideNow();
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
        _usagePopup?.HideNow();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
