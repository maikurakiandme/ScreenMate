using System.Windows;
using System.Windows.Input;
using ScreenMate.App.Themes;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Settings;

/// <summary>
/// 「选择要托管到副屏的窗口」对话框（模态）。
///
/// <para>替代旧的「捕获当前窗口」：点按钮那一刻前台窗口永远是设置窗自己，捕获永远抓不到别的应用
/// （2026-12-12 用户实测指出）。这里把「当前打开的窗口」列出来让用户挑。</para>
///
/// <para>候选来自 <c>SettingsContext.ListHostedWindows</c>（宿主的窗口枚举）；
/// 过滤规则（可见 / 有标题 / 不是自己）在 <c>HostedAppManager.PickableWindows</c>（有单测）。</para>
/// </summary>
public partial class HostedWindowPickerWindow : Window
{
    /// <summary>选中的窗口（取消 = null）。</summary>
    public (string ProcessName, string Title)? Selected { get; private set; }

    /// <param name="windows">可选窗口（应用名 + 标题）。</param>
    public HostedWindowPickerWindow(IReadOnlyList<(string ProcessName, string Title)> windows)
    {
        InitializeComponent();

        // Win11 材质 + 圆角；不支持的系统自动降级为实心表面（docs/design/38 §七）。
        WindowBackdrop.Apply(this, () => !ThemeSystemProbe.IsSystemLight());

        foreach (var window in windows)
        {
            WindowsList.Items.Add(new WindowRow(window.Title, window.ProcessName));
        }

        if (WindowsList.Items.Count > 0)
        {
            WindowsList.SelectedIndex = 0;
            PickerHint.Text = $"共 {WindowsList.Items.Count} 个窗口；选好后还能在设置里改「窗口标题包含」。";
        }
        else
        {
            PickerHint.Text = "现在没有别的打开窗口。先打开目标应用，再回来点「选择窗口…」。";
        }

        Loaded += (_, _) => Motion.FadeIn(RootGrid, Motion.Dialog);
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => Confirm();

    private void OnConfirm(object sender, MouseButtonEventArgs e) => Confirm();

    private void Confirm()
    {
        if (WindowsList.SelectedItem is not WindowRow row)
        {
            return;
        }

        Selected = (row.ProcessName, row.Title);
        DialogResult = true;
        Close();
    }

    /// <summary>列表行（显示标题 + 应用名）。</summary>
    private sealed class WindowRow
    {
        public WindowRow(string title, string processName)
        {
            Title = title;
            ProcessName = processName;
        }

        public string Title { get; }

        public string ProcessName { get; }
    }
}
