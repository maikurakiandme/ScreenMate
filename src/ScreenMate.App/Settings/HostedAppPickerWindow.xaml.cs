using System.Windows;
using System.Windows.Input;
using ScreenMate.App.Themes;
using ScreenMate.Content.Hosting;
using ScreenMate.Core.Themes;
using Window = System.Windows.Window;

namespace ScreenMate.App.Settings;

/// <summary>
/// 「选择要托管到副屏的应用」对话框（模态，2026-12-12 重做）。
///
/// <para>按<strong>应用</strong>（进程）多选：列表行 = 应用名 + 代表窗口 + 已托管标记；
/// 多选（Ctrl / Shift / 拖选）后「加入托管」。可以反复打开继续加
/// （托盘「托管应用」允许多次点击以选取多个应用，用户要求）。</para>
///
/// <para>候选由 <see cref="HostedAppPlanner.PickableApps" /> 算（纯逻辑，有单测）。</para>
/// </summary>
public partial class HostedAppPickerWindow : Window
{
    /// <summary>选中的应用进程名（取消 = 空列表）。</summary>
    public IReadOnlyList<string> SelectedProcessNames { get; private set; } = Array.Empty<string>();

    /// <param name="apps">可选应用（来自窗口枚举的分组）。</param>
    public HostedAppPickerWindow(IReadOnlyList<HostedAppCandidate> apps)
    {
        InitializeComponent();

        // Win11 材质 + 圆角；不支持的系统自动降级为实心表面（docs/design/38 §七）。
        WindowBackdrop.Apply(this, () => !ThemeSystemProbe.IsSystemLight());

        foreach (var app in apps)
        {
            AppsList.Items.Add(new AppRow(app));
        }

        if (AppsList.Items.Count > 0)
        {
            AppsList.SelectedIndex = 0;
            PickerHint.Text = apps.Any(a => a.IsHosted)
                ? "标「已托管」的不用重复加；还没开「托管模式」的话，选完记得开。"
                : "可以一次选多个（Ctrl / Shift 点选）；还没开「托管模式」的话，选完记得开。";
        }
        else
        {
            PickerHint.Text = "现在没有别的打开应用。先打开目标应用，再回来点「托管应用」。";
        }

        Loaded += (_, _) => Motion.FadeIn(RootGrid, Motion.Dialog);
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => Confirm();

    private void OnConfirm(object sender, MouseButtonEventArgs e) => Confirm();

    private void Confirm()
    {
        var selected = AppsList.SelectedItems
            .OfType<AppRow>()
            .Where(r => !r.IsHosted) // 已托管的不再重复加。
            .Select(r => r.ProcessName)
            .ToList();

        if (selected.Count == 0)
        {
            DialogResult = false;
            Close();
            return;
        }

        SelectedProcessNames = selected;
        DialogResult = true;
        Close();
    }

    /// <summary>列表行（应用名 + 代表窗口 + 已托管标记）。</summary>
    private sealed class AppRow
    {
        public AppRow(HostedAppCandidate app)
        {
            ProcessName = app.ProcessName;
            IsHosted = app.IsHosted;
            DisplayName = app.ProcessName;
            Detail = app.WindowCount > 1
                ? $"{app.SampleTitle}（{app.WindowCount} 个窗口）"
                : app.SampleTitle;
            HostedMark = app.IsHosted ? "已托管" : string.Empty;
        }

        public string ProcessName { get; }

        public bool IsHosted { get; }

        public string DisplayName { get; }

        public string Detail { get; }

        public string HostedMark { get; }
    }
}
