using System.Windows;
using System.Windows.Input;
using ScreenMate.App.Themes;
using ScreenMate.Core.Themes;
using ScreenMate.Plugins;
using Window = System.Windows.Window;

namespace ScreenMate.App.Settings;

/// <summary>
/// 「选择插件版本」对话框（P2 历史版本回滚 / 重装入口，docs/research/11 §五）：
/// 列出市场当前版本 + 索引里的历史版本（<see cref="PluginMarketRules.AvailableVersions"/>），
/// 选中后点「安装所选」。非内置插件才有本入口；纯展示逻辑，版本规则在 Plugins 层。
/// </summary>
public partial class PluginVersionPickerWindow : Window
{
    /// <summary>选中的版本号（取消 = null）。</summary>
    public string? SelectedVersion { get; private set; }

    /// <param name="plugin">市场里的插件条目（含 history）。</param>
    /// <param name="installedVersion">当前已安装的版本号（可空）。</param>
    public PluginVersionPickerWindow(MarketPlugin plugin, string? installedVersion)
    {
        InitializeComponent();

        // Win11 材质 + 圆角；不支持的系统自动降级为实心表面（docs/design/38 §七）。
        WindowBackdrop.Apply(this, () => !ThemeSystemProbe.IsSystemLight());

        TitleText.Text = $"「{plugin.Name}」的版本";
        HintText.Text = installedVersion is null
            ? "选一个版本安装。"
            : $"当前已安装 v{installedVersion}；可以装回旧版本，也可以重装当前版本。";

        foreach (var release in PluginMarketRules.AvailableVersions(plugin))
        {
            VersionsList.Items.Add(new VersionRow(release, plugin.Version, installedVersion));
        }

        if (VersionsList.Items.Count > 0)
        {
            VersionsList.SelectedIndex = 0;
        }

        Loaded += (_, _) => Motion.FadeIn(RootGrid, Motion.Dialog);
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => Confirm();

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (VersionsList.SelectedItem is VersionRow)
        {
            Confirm();
        }
    }

    private void Confirm()
    {
        if (VersionsList.SelectedItem is not VersionRow row)
        {
            DialogResult = false;
            return;
        }

        SelectedVersion = row.Version;
        DialogResult = true;
    }

    /// <summary>列表行（版本 + 标记 + 大小 / 发布时间 / 最低应用版本）。</summary>
    private sealed class VersionRow
    {
        public VersionRow(MarketPluginRelease release, string marketVersion, string? installedVersion)
        {
            Version = release.Version;
            Display = $"v{release.Version}";

            var marks = new List<string>();
            if (string.Equals(release.Version, marketVersion, StringComparison.OrdinalIgnoreCase))
            {
                marks.Add("市场最新");
            }

            if (string.Equals(release.Version, installedVersion, StringComparison.OrdinalIgnoreCase))
            {
                marks.Add("已安装");
            }

            Mark = string.Join(" · ", marks);

            var parts = new List<string> { PluginMarketRules.FormatSize(release.SizeBytes) };
            if (DateTimeOffset.TryParse(release.PublishedAt, out var published))
            {
                parts.Add(published.ToLocalTime().ToString("yyyy-MM-dd"));
            }

            if (!string.IsNullOrEmpty(release.MinAppVersion))
            {
                parts.Add($"需要 ScreenMate {release.MinAppVersion}+");
            }

            Detail = string.Join(" · ", parts);
        }

        public string Version { get; }

        public string Display { get; }

        public string Mark { get; }

        public string Detail { get; }
    }
}
