using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>显示：副屏上显示什么 —— 网格列数、自由布局、各卡片位置与内容预设。</summary>
public partial class DisplayPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;

    /// <summary>待保存的布局（先存在页面里，点「保存」才写回设置；取消则丢弃）。</summary>
    private string _pendingMode = LayoutModes.Grid;

    private List<LayoutItem> _pendingLayout = new();

    public DisplayPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        // 内容预设（场景）：控件要 SettingsContext，只能代码里构造（XAML 里的控件没有无参构造）。
        ScenesHost.Content = new SceneSection(context);

        ColumnsBox.Items.Add(2);
        ColumnsBox.Items.Add(3);
        ColumnsBox.Items.Add(4);
    }

    public string Title => "显示";

    /// <inheritdoc />
    public string? Description => "副屏上显示什么：卡片怎么排（固定网格 / 自由布局），以及一组内容预设（场景）。";

    public void Load(AppSettings settings)
    {
        _pendingMode = string.IsNullOrWhiteSpace(settings.LayoutMode) ? LayoutModes.Grid : settings.LayoutMode;
        _pendingLayout = settings.Layout.ToList();
        ColumnsBox.SelectedItem = settings.DashboardColumns;
        RefreshLayoutSummary();
    }

    public void Capture(AppSettings settings)
    {
        settings.DashboardColumns = ColumnsBox.SelectedItem is int columns ? columns : 4;
        settings.LayoutMode = _pendingMode;
        settings.Layout = _pendingLayout.ToList();
    }

    public void OnShown()
    {
        RefreshLayoutSummary();
        (ScenesHost.Content as SceneSection)?.Refresh();
    }

    private void RefreshLayoutSummary()
    {
        var free = string.Equals(_pendingMode, LayoutModes.Free, StringComparison.OrdinalIgnoreCase);

        LayoutModeText.Text = free
            ? $"当前是自由布局（{_pendingLayout.Count} 张卡片自定义了位置）。"
            : "当前是固定网格布局（按上面的列数排布）。";

        var rows = new List<LayoutRow>();
        var wallpaperItem = _pendingLayout.FirstOrDefault(l =>
            string.Equals(l.PluginId, "wallpaper", StringComparison.OrdinalIgnoreCase));
        rows.Add(new LayoutRow
        {
            Name = "壁纸",
            Detail = wallpaperItem is null
                ? "（铺满副屏）"
                : $"左 {wallpaperItem.X:P0} · 上 {wallpaperItem.Y:P0} · 宽 {wallpaperItem.W:P0} · 高 {wallpaperItem.H:P0}",
        });

        foreach (var plugin in _context.PluginService.ListAll())
        {
            var item = _pendingLayout.FirstOrDefault(l => string.Equals(l.PluginId, plugin.Id, StringComparison.OrdinalIgnoreCase));
            rows.Add(new LayoutRow
            {
                Name = plugin.HasGlyph ? plugin.Name : $"{plugin.Badge}  {plugin.Name}",
                Detail = item is null
                    ? "（网格默认位置）"
                    : $"左 {item.X:P0} · 上 {item.Y:P0} · 宽 {item.W:P0} · 高 {item.H:P0}",
            });
        }

        LayoutItems.ItemsSource = rows;
    }

    private void OnEditLayout(object sender, RoutedEventArgs e)
    {
        _context.EditLayout?.Invoke();
    }

    private void OnResetLayout(object sender, RoutedEventArgs e)
    {
        var answer = Dialogs.Confirm(this, "重置为网格布局？自定义的卡片位置会被清空（点「保存」后生效）。", "重置布局");

        if (!answer)
        {
            return;
        }

        _pendingMode = LayoutModes.Grid;
        _pendingLayout = new List<LayoutItem>();
        RefreshLayoutSummary();
    }

    /// <summary>位置摘要的一行。</summary>
    private sealed class LayoutRow
    {
        public string Name { get; init; } = string.Empty;

        public string Detail { get; init; } = string.Empty;
    }
}
