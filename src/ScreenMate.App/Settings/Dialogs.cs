using System.Windows;

namespace ScreenMate.App.Settings;

/// <summary>
/// 设置窗口各页面共用的弹窗助手。
///
/// 设置页面是 UserControl（不是 Window），不能直接当 MessageBox 的 owner，
/// 这里统一用 <see cref="Window.GetWindow(DependencyObject)" /> 找到宿主窗口再弹。
/// </summary>
internal static class Dialogs
{
    public static void Info(DependencyObject owner, string text, string caption = "ScreenMate")
        => System.Windows.MessageBox.Show(
            Window.GetWindow(owner),
            text,
            caption,
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    public static void Warn(DependencyObject owner, string text, string caption = "ScreenMate")
        => System.Windows.MessageBox.Show(
            Window.GetWindow(owner),
            text,
            caption,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);

    public static void Error(DependencyObject owner, string text, string caption = "ScreenMate")
        => System.Windows.MessageBox.Show(
            Window.GetWindow(owner),
            text,
            caption,
            MessageBoxButton.OK,
            MessageBoxImage.Error);

    public static bool Confirm(DependencyObject owner, string text, string caption = "ScreenMate")
        => System.Windows.MessageBox.Show(
            Window.GetWindow(owner),
            text,
            caption,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;
}
