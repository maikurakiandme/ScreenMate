using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;
using CheckBox = System.Windows.Controls.CheckBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>
/// 插件页（docs/research/11-plugin-market.md §四）：两段 ——
/// 「已安装」（启用 / 排序 / 设置 / 卸载，带来源徽标与「更新」按钮）与
/// 「插件市场」（搜索、分类筛选、安装 / 更新）。
///
/// <para>页面只做展示与调用：过滤 / 版本比较 / 权限文案等纯逻辑全在 ScreenMate.Plugins
/// （<see cref="PluginMarketRules"/> / <see cref="PluginMarketService"/>）。</para>
/// </summary>
public partial class PluginsPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;
    private readonly List<PluginEntryState> _states;
    private readonly Action<string> _navigateToPlugin;
    private readonly Action _reloadStates;
    private readonly PluginMarketService? _market;

    public PluginsPage(
        SettingsContext context,
        List<PluginEntryState> states,
        Action<string> navigateToPlugin,
        Action reloadStates)
    {
        InitializeComponent();
        _context = context;
        _states = states;
        _navigateToPlugin = navigateToPlugin;
        _reloadStates = reloadStates;
        _market = context.Market;

        MarketSection.Visibility = _market is null ? Visibility.Collapsed : Visibility.Visible;
        Rebuild();
    }

    public string Title => "插件";

    /// <inheritdoc />
    public string? Description => "启用、排序与安装插件；也可以从插件市场找新的插件。";

    public void Load(AppSettings settings)
    {
        Rebuild();
    }

    public void Capture(AppSettings settings)
    {
        settings.DisabledPlugins = _states
            .Where(s => !s.Enabled)
            .Select(s => s.Descriptor.Id)
            .ToList();

        settings.PluginOrder = _states.Select(s => s.Descriptor.Id).ToList();
    }

    public void OnShown()
    {
        Rebuild();

        // 打开插件页时静默检查一次（只在这里 / 点「检查更新」时拉，不发后台定时请求）。
        if (_market is not null && !_checking)
        {
            _ = CheckMarketAsync();
        }
    }

    private void Rebuild()
    {
        RebuildInstalledRows();
        RebuildMarket();
    }

    /// <summary>外部（如副屏编辑模式）改了插件启用状态后，刷新已安装列表的开关显示。</summary>
    internal void RefreshInstalledRows() => RebuildInstalledRows();

    // ---- 已安装 ------------------------------------------------------------------

    private void RebuildInstalledRows()
    {
        PluginsPanel.Children.Clear();

        if (_states.Count == 0)
        {
            // 空状态：图标 + 标题 + 说明 + 动作（docs/design/40 §七）。
            var importAction = new Button { Content = "导入插件…" };
            importAction.Click += OnImportPlugin;
            PluginsPanel.Children.Add(EmptyState.Create(
                "\uE71D",
                "还没有插件",
                "插件是跑在副屏上的小卡片（时钟、监控、日历…）。导入一个插件包（.ScreenMate 或 zip），或者去下面的插件市场看看。",
                importAction));
            PluginHint.Text = "点「导入插件…」装一个插件试试。";
        }
        else
        {
            for (var index = 0; index < _states.Count; index++)
            {
                PluginsPanel.Children.Add(BuildRow(_states[index], index));
            }

            PluginHint.Text = "「启用」决定插件是否出现在副屏；点插件名进入它的设置页。";
        }
    }

    /// <summary>一张卡片（容器样式走 token）。</summary>
    /// <param name="child">卡片内容。</param>
    /// <returns>卡片。</returns>
    private static Border NewCard(UIElement child)
    {
        var border = new Border { Style = (Style)Application.Current.FindResource("SettingCardStyle") };
        border.Child = child;
        return border;
    }

    private UIElement BuildRow(PluginEntryState state, int index)
    {
        var plugin = state.Descriptor;

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var enabled = new CheckBox
        {
            Content = "启用",
            IsChecked = state.Enabled,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Style = (Style)FindResource("ToggleSwitchStyle"),
        };
        enabled.Checked += (_, _) => state.Enabled = true;
        enabled.Unchecked += (_, _) => state.Enabled = false;
        actions.Children.Add(enabled);

        var settingsButton = new Button { Content = "设置", Margin = new Thickness(0, 0, 6, 0) };
        settingsButton.Click += (_, _) => _navigateToPlugin(plugin.Id);
        actions.Children.Add(settingsButton);

        // 市场里有更新 → 显示「更新到 vX」按钮（内置插件不从市场更新）。
        var updateOption = plugin.IsBuiltIn ? null : FindMarketOption(plugin.Id);
        if (updateOption is not null
            && updateOption.Availability == MarketAvailability.Available
            && PluginMarketRules.IsNewerVersion(updateOption.Plugin.Version, plugin.Version))
        {
            var target = updateOption.Plugin;
            var updateButton = new Button
            {
                Content = $"更新到 v{target.Version}",
                Margin = new Thickness(0, 0, 6, 0),
            };
            updateButton.Click += async (_, _) => await InstallAsync(target);
            actions.Children.Add(updateButton);
        }

        // 市场认识这个插件 → 提供「版本…」入口（装回旧版本 / 重装当前版本；内置插件不走市场）。
        if (updateOption is not null)
        {
            var marketPlugin = updateOption.Plugin;
            var versionsButton = new Button
            {
                Content = "版本…",
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "装回旧版本或重装当前版本。",
            };
            versionsButton.Click += async (_, _) => await PickAndInstallVersionAsync(marketPlugin, plugin.Version);
            actions.Children.Add(versionsButton);
        }

        var upButton = new Button { Content = "上移", Margin = new Thickness(0, 0, 6, 0) };
        upButton.Click += (_, _) => Move(index, -1);
        actions.Children.Add(upButton);

        var downButton = new Button { Content = "下移", Margin = new Thickness(0, 0, 6, 0) };
        downButton.Click += (_, _) => Move(index, 1);
        actions.Children.Add(downButton);

        var uninstallButton = new Button
        {
            Content = "卸载",
            Style = (Style)FindResource("DangerButtonStyle"),
        };
        uninstallButton.Click += (_, _) => Uninstall(plugin);
        if (plugin.IsBuiltIn)
        {
            uninstallButton.IsEnabled = false;
            uninstallButton.ToolTip = "内置插件随包发布，不能卸载。";
        }
        else
        {
            uninstallButton.ToolTip = "删除插件目录与它的设置。";
        }

        actions.Children.Add(uninstallButton);

        // 来源徽标：内置 / 市场 / 本地（市场装的查已安装记录，其余默认「本地」）。
        var record = plugin.IsBuiltIn ? null : _market?.RecordFor(plugin.Id);
        var sourceLabel = plugin.IsBuiltIn ? "内置" : InstalledPluginSources.Label(record?.Source);

        // 行形态统一走 SettingRow（硬线：页面不许手拼 Grid 排标签）；图标走 PluginBadge。
        var card = NewCard(new SettingRow
        {
            LeadingContent = PluginBadge.Create(plugin, "Space32Value", "IconSizeValue"),
            Header = plugin.Name,
            Meta = $"{plugin.Id} · v{plugin.Version} · {sourceLabel}",
            Description = plugin.Description,
            RowContent = actions,
        });

        // 点条目任意空白处 = 进入该插件的设置页（Windows 11 式下钻导航）。
        // 开关 / 按钮自己处理点击（ButtonBase 会把事件标成已处理），不会冒泡到这里；
        // 「设置」按钮是键盘 / UIA 的显式入口。
        card.Cursor = System.Windows.Input.Cursors.Hand;
        card.MouseLeftButtonUp += (_, _) => _navigateToPlugin(plugin.Id);
        return card;
    }

    /// <summary>上移/下移：交换相邻插件的位置（保留各插件已填好的设置）。</summary>
    private void Move(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= _states.Count)
        {
            return;
        }

        (_states[index], _states[target]) = (_states[target], _states[index]);
        RebuildInstalledRows();
    }

    private void OnOpenTemplateFolder(object sender, RoutedEventArgs e)
    {
        var path = _context.PluginTemplatePath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            Dialogs.Info(this, $"找不到插件模板目录：{path}", "ScreenMate");
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = path,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Dialogs.Warn(this, $"打开模板目录失败：{ex.Message}\n\n路径：{path}", "ScreenMate");
        }
    }

    private void OnImportPlugin(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择插件包",
            Filter = "插件包|*.ScreenMate;*.zip|所有文件|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        var result = _context.PluginService.ImportZip(dialog.FileName);
        if (!result.Success)
        {
            Dialogs.Warn(this, result.Message, "导入插件失败");
            return;
        }

        _reloadStates();
    }

    private void Uninstall(PluginDescriptor plugin)
    {
        if (plugin.IsBuiltIn)
        {
            Dialogs.Info(this, "内置插件随包发布，不能卸载。", "ScreenMate");
            return;
        }

        var answer = Dialogs.Confirm(this, $"确定卸载插件「{plugin.Name}」（{plugin.Id}）？\n\n插件目录与它的设置会被删除，此操作不可撤销。", "卸载插件");

        if (!answer)
        {
            return;
        }

        if (!_context.PluginService.Uninstall(plugin.Id, out var message))
        {
            Dialogs.Warn(this, message, "卸载失败");
            return;
        }

        _reloadStates();
    }
}
