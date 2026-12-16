using System.Windows;
using System.Windows.Controls;
using ScreenMate.Plugins;

namespace ScreenMate.App.Settings;

/// <summary>
/// 插件页的「插件市场」区（P2 起含历史版本 / 重装入口；docs/research/11 §四 / §五）：
/// 检查更新、搜索筛选、市场卡片、安装 / 更新 / 版本选择。
/// 页面只做展示与调用，过滤 / 版本比较 / 权限文案等纯逻辑全在 ScreenMate.Plugins。
/// </summary>
public partial class PluginsPage
{
    private bool _checking;
    private bool _installing;
    private bool _buildingMarket;

    // ---- 插件市场 ----------------------------------------------------------------

    private MarketPluginOption? FindMarketOption(string pluginId)
    {
        var last = _market?.LastCheck;
        if (last is null)
        {
            return null;
        }

        return last.Options.FirstOrDefault(o =>
            string.Equals(o.Plugin.Id, pluginId, StringComparison.OrdinalIgnoreCase));
    }

    private void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        if (_market is null)
        {
            return;
        }

        _ = CheckMarketAsync();
    }

    private void OnMarketFilterChanged(object? sender, EventArgs e)
    {
        if (_buildingMarket)
        {
            return;
        }

        RebuildMarketList();
    }

    private async Task CheckMarketAsync()
    {
        if (_market is null || _checking || _installing)
        {
            return;
        }

        _checking = true;
        CheckUpdatesButton.IsEnabled = false;
        MarketStatus.Text = "正在检查更新…";

        try
        {
            var result = await _market.CheckAsync();
            _checking = false;
            CheckUpdatesButton.IsEnabled = true;

            if (result.RevokedPluginIds.Count > 0)
            {
                Dialogs.Warn(
                    this,
                    $"以下插件已被下架并已禁用：{string.Join("、", result.RevokedPluginIds)}。\n\n如果想继续使用，请等作者修正后再装。",
                    "插件市场");
                _reloadStates();
                return;
            }

            RebuildInstalledRows();
            RebuildMarket();
        }
        catch (Exception ex)
        {
            _checking = false;
            CheckUpdatesButton.IsEnabled = true;
            MarketStatus.Text = $"检查更新失败：{ex.Message}";
        }
    }

    private void RebuildMarket()
    {
        if (_market is null)
        {
            return;
        }

        RebuildCategoryOptions();
        RebuildMarketList();
    }

    private void RebuildCategoryOptions()
    {
        _buildingMarket = true;
        try
        {
            var previous = (MarketCategoryBox.SelectedItem as MarketCategoryItem)?.Value ?? string.Empty;
            var categories = new List<MarketCategoryItem> { new(string.Empty, "全部分类") };

            var last = _market?.LastCheck;
            if (last is not null)
            {
                categories.AddRange(last.Options
                    .Select(o => o.Plugin.Category ?? "other")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                    .Select(c => new MarketCategoryItem(c, PluginMarketRules.CategoryLabel(c))));
            }

            MarketCategoryBox.ItemsSource = categories;
            var selected = categories.FirstOrDefault(c => c.Value == previous) ?? categories[0];
            MarketCategoryBox.SelectedItem = selected;
        }
        finally
        {
            _buildingMarket = false;
        }
    }

    private void RebuildMarketList()
    {
        if (_market is null)
        {
            return;
        }

        var last = _market.LastCheck;
        MarketStatus.Text = DescribeMarketStatus(last);
        MarketList.Children.Clear();

        if (last is null)
        {
            return;
        }

        var category = (MarketCategoryBox.SelectedItem as MarketCategoryItem)?.Value ?? string.Empty;
        var filtered = PluginMarketRules.FilterOptions(last.Options, MarketSearchBox.Text, category);

        if (filtered.Count == 0)
        {
            if (!last.Ok)
            {
                var retry = new Button { Content = "检查更新" };
                retry.Click += OnCheckUpdates;
                MarketList.Children.Add(EmptyState.Create(
                    "\uE7BA",
                    "暂时无法连接插件市场",
                    "可以稍后重试，或者手动导入插件包（.ScreenMate）。",
                    retry));
            }
            else
            {
                MarketList.Children.Add(EmptyState.Create(
                    "\uE71D",
                    last.Options.Count == 0 ? "市场里还没有插件" : "没有匹配的插件",
                    last.Options.Count == 0 ? "等作者们提交新插件后再来看看。" : "换个关键词或分类试试。"));
            }

            return;
        }

        foreach (var option in filtered)
        {
            MarketList.Children.Add(BuildMarketRow(option));
        }
    }

    private static string DescribeMarketStatus(MarketCheckResult? last)
    {
        if (last is null)
        {
            return "打开这页时会自动检查更新。";
        }

        if (!last.Ok)
        {
            return $"暂时无法连接插件市场（{last.Error}）。可以稍后点「检查更新」重试，或手动导入插件包。";
        }

        var time = last.FetchedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "上次";
        if (last.FromCache && last.Error is not null)
        {
            return $"暂时无法连接插件市场，显示的是上次的列表（{time}）。";
        }

        return last.FromCache
            ? $"市场列表已是最新（{time}）。"
            : $"已更新市场列表（{time}）。";
    }

    private UIElement BuildMarketRow(MarketPluginOption option)
    {
        var plugin = option.Plugin;
        var installed = _context.PluginService.ListAll()
            .FirstOrDefault(p => string.Equals(p.Id, plugin.Id, StringComparison.OrdinalIgnoreCase));

        var canUpdate = installed is not null && PluginMarketRules.IsNewerVersion(plugin.Version, installed.Version);
        var upToDate = installed is not null && !canUpdate;

        var button = new Button
        {
            Content = installed is null ? "安装" : canUpdate ? "更新" : "已安装",
        };

        if (option.Availability == MarketAvailability.RequiresNewerApp)
        {
            button.IsEnabled = false;
            button.Content = "需要更新 ScreenMate";
            button.ToolTip = option.Note;
        }
        else if (upToDate)
        {
            button.IsEnabled = false;
            button.ToolTip = $"已安装 v{installed!.Version}。";
        }
        else
        {
            button.Click += async (_, _) => await InstallAsync(plugin);
        }

        var description = plugin.Description ?? string.Empty;
        if (option.Availability == MarketAvailability.RequiresNewerApp && option.Note is not null)
        {
            description = $"{description}\n{option.Note}".Trim();
        }

        description = $"{description}\n权限：{PluginMarketRules.PermissionSummary(plugin.Permissions)}".Trim();

        return NewCard(new SettingRow
        {
            Header = $"{plugin.Name}  v{plugin.Version}",
            Meta = $"{plugin.Author ?? "未知作者"} · {PluginMarketRules.CategoryLabel(plugin.Category)} · {PluginMarketRules.FormatSize(plugin.SizeBytes)}",
            Description = description,
            RowContent = button,
        });
    }

    private async Task InstallAsync(MarketPlugin plugin)
    {
        if (_market is null || _installing)
        {
            return;
        }

        var confirmText =
            $"{(IsInstalled(plugin.Id) ? "更新" : "安装")}「{plugin.Name}」v{plugin.Version}？\n\n" +
            $"作者：{plugin.Author ?? "未知"}\n" +
            $"协议：{plugin.License ?? "未声明"}\n" +
            $"大小：{PluginMarketRules.FormatSize(plugin.SizeBytes)}\n" +
            $"权限：{PluginMarketRules.PermissionSummary(plugin.Permissions)}\n\n" +
            "插件来自社区作者；不想用时可以在「已安装」里随时卸载。";

        if (!Dialogs.Confirm(this, confirmText, "插件市场"))
        {
            return;
        }

        _installing = true;
        CheckUpdatesButton.IsEnabled = false;
        MarketStatus.Text = $"正在安装「{plugin.Name}」v{plugin.Version}…";

        try
        {
            var result = await _market.InstallOrUpdateAsync(plugin);
            if (result.Success)
            {
                Dialogs.Info(this, result.Message, "插件市场");
            }
            else
            {
                Dialogs.Warn(this, result.Message, "安装失败");
            }
        }
        catch (Exception ex)
        {
            Dialogs.Warn(this, $"安装失败：{ex.Message}", "安装失败");
        }
        finally
        {
            _installing = false;
            CheckUpdatesButton.IsEnabled = true;
        }

        _reloadStates();
    }

    private bool IsInstalled(string pluginId)
        => _context.PluginService.ListAll()
            .Any(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

    /// <summary>版本选择框（历史版本回滚 / 重装当前版本，docs/research/11 §五）。</summary>
    private async Task PickAndInstallVersionAsync(MarketPlugin plugin, string installedVersion)
    {
        if (_market is null || _installing)
        {
            return;
        }

        var picker = new PluginVersionPickerWindow(plugin, installedVersion) { Owner = Window.GetWindow(this) };
        if (picker.ShowDialog() != true || string.IsNullOrWhiteSpace(picker.SelectedVersion))
        {
            return;
        }

        var version = picker.SelectedVersion;
        var confirmText =
            $"安装「{plugin.Name}」v{version}？\n\n" +
            $"作者：{plugin.Author ?? "未知"}\n" +
            $"协议：{plugin.License ?? "未声明"}\n" +
            $"权限：{PluginMarketRules.PermissionSummary(plugin.Permissions)}\n\n" +
            "安装后会替换当前版本；不想用了可以在「已安装」里随时卸载。";

        if (!Dialogs.Confirm(this, confirmText, "安装指定版本"))
        {
            return;
        }

        await InstallVersionAsync(plugin, version);
    }

    private async Task InstallVersionAsync(MarketPlugin plugin, string version)
    {
        if (_market is null || _installing)
        {
            return;
        }

        _installing = true;
        CheckUpdatesButton.IsEnabled = false;
        MarketStatus.Text = $"正在安装「{plugin.Name}」v{version}…";

        try
        {
            var result = await _market.InstallVersionAsync(plugin, version);
            if (result.Success)
            {
                Dialogs.Info(this, result.Message, "插件版本");
            }
            else
            {
                Dialogs.Warn(this, result.Message, "安装失败");
            }
        }
        catch (Exception ex)
        {
            Dialogs.Warn(this, $"安装失败：{ex.Message}", "安装失败");
        }
        finally
        {
            _installing = false;
            CheckUpdatesButton.IsEnabled = true;
        }

        _reloadStates();
    }

    private sealed record MarketCategoryItem(string Value, string Label)
    {
        public override string ToString() => Label;
    }
}
