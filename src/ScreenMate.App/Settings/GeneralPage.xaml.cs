using System.Windows.Controls;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>常规设置：开机自启、网络代理、过界手势修饰键、紧急恢复热键。</summary>
public partial class GeneralPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;

    public GeneralPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;
        HintText.Text = "过界手势：按住修饰键解锁光标（可在副屏上操作），松开立即裁回主屏。\n"
            + "紧急恢复热键：在任何状态下强制回到正常模式并解除光标裁剪。";
    }

    public string Title => "常规";

    /// <inheritdoc />
    public string? Description => "开机自启、插件联网权限，以及接管模式的两个按键。";

    public void Load(AppSettings settings)
    {
        StartupBox.IsChecked = _context.Startup.IsEnabled();
        NetProxyBox.IsChecked = settings.NetProxyEnabled;
        GestureBox.Text = settings.GestureModifier;
        HotkeyBox.Text = settings.EmergencyHotkey;
    }

    public void Capture(AppSettings settings)
    {
        settings.NetProxyEnabled = NetProxyBox.IsChecked == true;
        settings.GestureModifier = string.IsNullOrWhiteSpace(GestureBox.Text) ? "Alt" : GestureBox.Text.Trim();
        settings.EmergencyHotkey = string.IsNullOrWhiteSpace(HotkeyBox.Text) ? "Ctrl+Alt+M" : HotkeyBox.Text.Trim();

        // 开机自启：直接写注册表（失败只提示，不阻断其它设置保存）。
        try
        {
            var wanted = StartupBox.IsChecked == true;
            if (wanted != _context.Startup.IsEnabled())
            {
                if (wanted)
                {
                    _context.Startup.Enable(_context.ExecutablePath);
                }
                else
                {
                    _context.Startup.Disable();
                }
            }
        }
        catch (Exception ex)
        {
            Dialogs.Warn(this, $"开机自启设置失败：{ex.Message}", "ScreenMate");
        }
    }

    public void OnShown()
    {
        StartupBox.IsChecked = _context.Startup.IsEnabled();
    }
}
