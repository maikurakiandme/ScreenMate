using System.Windows;
using ScreenMate.App.Themes;

namespace ScreenMate.App.Windows;

/// <summary>首次运行引导窗（只在没有 settings.json 时出现一次）。</summary>
public partial class WelcomeWindow : Window
{
    private readonly Action? _openSettings;

    /// <param name="openSettings">点「打开设置」时回调。</param>
    /// <param name="isDark">当前是不是深色主题（标题栏用；docs/design/38）。</param>
    public WelcomeWindow(Action? openSettings, Func<bool>? isDark = null)
    {
        InitializeComponent();
        _openSettings = openSettings;

        // Win11 材质（Mica）+ 圆角；不支持的系统自动降级为实心表面。
        WindowBackdrop.Apply(this, isDark ?? (() => false));
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        _openSettings?.Invoke();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
