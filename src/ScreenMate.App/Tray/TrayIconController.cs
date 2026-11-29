using System.Drawing;
using System.Windows.Forms;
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

    /// <summary>托盘提示里的用量块（多行文字；null = 不显示）。</summary>
    private string? _usageText;

    /// <summary>旧数据标记（取数失败回退旧数据时显示；null = 数据新鲜）。</summary>
    private string? _staleNote;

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

        // 切换托盘图标（接管态一眼可辨）。
        if (_activeIcon is not null)
        {
            _notifyIcon.Icon = active ? _activeIcon : _idleIcon;
        }
    }

    /// <summary>
    /// 设置/清空托盘提示里的用量块（多行文字，排版见 TrayUsageFormatter.FormatBlock）。
    /// 悬停托盘图标时显示在模式行下方；传 null = 不显示用量。
    /// </summary>
    /// <param name="usageText">用量文字块。</param>
    /// <param name="staleNote">旧数据标记（如「旧数据 12:34」），放不下时会自动退化或不加。</param>
    public void SetUsageText(string? usageText, string? staleNote = null)
    {
        _usageText = usageText;
        _staleNote = staleNote;
        UpdateTooltip();
    }

    /// <summary>拼装托盘提示：模式行 + 用量块（多行 \n；127 字符上限由 TrayUsageFormatter 兜底）。</summary>
    private void UpdateTooltip()
    {
        var text = TrayUsageFormatter.Compose(_tooltipMode, _usageText, _staleNote);
        if (string.Equals(text, _lastTooltip, StringComparison.Ordinal))
        {
            return;
        }

        _lastTooltip = text;
        _notifyIcon.Text = text;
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
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
