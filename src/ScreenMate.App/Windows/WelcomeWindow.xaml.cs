using System.Windows;

namespace ScreenMate.App.Windows;

/// <summary>首次运行引导窗（只在没有 settings.json 时出现一次）。</summary>
public partial class WelcomeWindow : Window
{
    private readonly Action? _openSettings;

    public WelcomeWindow(Action? openSettings)
    {
        InitializeComponent();
        _openSettings = openSettings;
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        _openSettings?.Invoke();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
