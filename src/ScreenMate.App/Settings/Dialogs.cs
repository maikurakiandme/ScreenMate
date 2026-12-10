using System.Windows;

namespace ScreenMate.App.Settings;

/// <summary>
/// 设置页面各页面共用的弹窗助手。
///
/// <para>现在是主题化对话框（<see cref="ContentDialog"/>，docs/design/39 M6），
/// 以前是 Win32 <see cref="MessageBox"/> —— 形状 / 字体 / 深浅色都不归我们管，
/// 和 Fluent 设置窗口放在一起很跳。</para>
///
/// <para>设置页面是 UserControl（不是 Window），不能直接当 owner，
/// 这里统一用 <see cref="Window.GetWindow(DependencyObject)"/> 找到宿主窗口再弹。</para>
/// </summary>
internal static class Dialogs
{
    public static void Info(DependencyObject owner, string text, string caption = "ScreenMate")
        => ContentDialog.Show(Window.GetWindow(owner), text, caption, ContentDialogKind.Info);

    public static void Warn(DependencyObject owner, string text, string caption = "ScreenMate")
        => ContentDialog.Show(Window.GetWindow(owner), text, caption, ContentDialogKind.Warning);

    public static void Error(DependencyObject owner, string text, string caption = "ScreenMate")
        => ContentDialog.Show(Window.GetWindow(owner), text, caption, ContentDialogKind.Error);

    public static bool Confirm(DependencyObject owner, string text, string caption = "ScreenMate")
        => ContentDialog.Show(
            Window.GetWindow(owner),
            text,
            caption,
            ContentDialogKind.Question,
            ContentDialogButtons.YesNo);
}
