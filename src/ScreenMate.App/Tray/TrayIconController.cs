using System.Drawing;
using System.Windows.Forms;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘图标：左键切换接管/正常，右键菜单（接管、重新加载仪表盘、退出）。
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _takeoverItem;
    private readonly Func<Task> _onToggle;
    private readonly Action _onReload;
    private readonly Action _onSettings;
    private readonly Action _onExit;
    private readonly Action<bool>? _onSimulationChanged;
    private readonly Action? _onImportPlugin;
    private readonly ToolStripMenuItem _simulationItem;

    public TrayIconController(
        string iconPath,
        Func<Task> onToggle,
        Action onReload,
        Action onSettings,
        Action onExit,
        Action<bool>? onSimulationChanged = null,
        Action? onImportPlugin = null)
    {
        _onToggle = onToggle;
        _onReload = onReload;
        _onSettings = onSettings;
        _onExit = onExit;
        _onSimulationChanged = onSimulationChanged;
        _onImportPlugin = onImportPlugin;

        var menu = new ContextMenuStrip();
        _takeoverItem = new ToolStripMenuItem("接管模式（副屏专用）")
        {
            CheckOnClick = false,
        };
        _takeoverItem.Click += (_, _) => _ = SafeToggleAsync();

        var reloadItem = new ToolStripMenuItem("重新加载副屏内容");
        reloadItem.Click += (_, _) => _onReload();

        var settingsItem = new ToolStripMenuItem("设置…");
        settingsItem.Click += (_, _) => _onSettings();

        var importItem = new ToolStripMenuItem("导入插件…");
        importItem.Click += (_, _) => _onImportPlugin?.Invoke();

        var exitItem = new ToolStripMenuItem("退出 ScreenMate");
        exitItem.Click += (_, _) => _onExit();

        _simulationItem = new ToolStripMenuItem("开发：模拟副屏（无外接屏调试）")
        {
            CheckOnClick = true,
        };
        _simulationItem.Click += (_, _) => _onSimulationChanged?.Invoke(_simulationItem.Checked);

        menu.Items.Add(_takeoverItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(reloadItem);
        menu.Items.Add(importItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_simulationItem);
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadIcon(iconPath),
            Text = "ScreenMate",
            Visible = true,
            ContextMenuStrip = menu,
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _ = SafeToggleAsync();
            }
        };
    }

    /// <summary>更新托盘菜单的勾选状态与提示文字。</summary>
    public void SetTakeoverState(bool active, string detail)
    {
        _takeoverItem.Text = active ? "接管模式（已启用）" : "接管模式（副屏专用）";
        _takeoverItem.Checked = active;
        _notifyIcon.Text = detail.Length > 63 ? detail[..63] : detail;
    }

    /// <summary>同步「模拟副屏」勾选状态（供外部切换时回写）。</summary>
    public void SetSimulationState(bool enabled)
    {
        _simulationItem.Checked = enabled;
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
