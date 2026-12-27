using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ScreenMate.App.Settings;
using ScreenMate.App.Themes;
using ScreenMate.Core.Display;
using ScreenMate.Core.Secrets;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Startup;
using ScreenMate.Core.Themes;
using ScreenMate.Core.Update;
using ScreenMate.Plugins;

namespace ScreenMate.App;

/// <summary>设置窗口需要的上下文（由组合根提供）。</summary>
public sealed class SettingsContext
{
    public required AppSettings Settings { get; init; }

    /// <summary>插件管理服务（导入 / 卸载 / 列表）。</summary>
    public required PluginService PluginService { get; init; }

    /// <summary>插件模板目录（供「打开模板目录」按钮用）。</summary>
    public required string PluginTemplatePath { get; init; }

    /// <summary>日志目录（错误提示里引用）。</summary>
    public required string LogDirectory { get; init; }

    public required PluginSettingsStore PluginStore { get; init; }

    /// <summary>插件密钥存储（DPAPI 密文；宿主代持，插件拿不到明文）。</summary>
    public required SecretStore Secrets { get; init; }

    public required StartupService Startup { get; init; }

    public required string ExecutablePath { get; init; }

    /// <summary>当前可用的副屏列表（供副屏选择器使用）。</summary>
    public required Func<IReadOnlyList<DisplayInfo>> SecondaryScreens { get; init; }

    /// <summary>主屏矩形（虚拟桌面物理像素）——用来算「虚拟缝」宽度。</summary>
    public required Func<ScreenRect> PrimaryScreen { get; init; }

    /// <summary>可选作「副屏托管应用」的应用（按进程分组；来自窗口枚举）。</summary>
    public required Func<IReadOnlyList<ScreenMate.Content.Hosting.HostedAppCandidate>> ListHostedApps { get; init; }

    /// <summary>打开日志目录（设置 → 关于 → 开发者）。</summary>
    public Action? OpenLogDirectory { get; init; }

    /// <summary>开发模拟副屏当前是否开着（设置 → 关于 → 开发者）。</summary>
    public Func<bool>? SimulationEnabled { get; init; }

    /// <summary>开关开发模拟副屏（立即生效，不走草稿）。</summary>
    public Action<bool>? SetSimulation { get; init; }

    /// <summary>
    /// 设置保存后由组合根执行（热键重注册、壁纸重载、仪表盘重载）。
    ///
    /// <para>参数：<c>before</c> = 保存前的设置快照，<c>after</c> = 保存后的新设置（已落盘并已提交为生效值）。
    /// **两者必须是不同的对象**——组合根靠它们算「改了什么」（如换副屏要重启接管），
    /// 传同一个引用会让判定恒为 false（真机 bug：换副屏后接管不迁移）。</para>
    /// </summary>
    public required Action<AppSettings, AppSettings> OnSaved { get; init; }

    /// <summary>
    /// 生效设置的唯一写入口（写时复制草稿 + 「落盘 + 提交」在同一把锁里，docs/design/32）。
    /// 设置窗口的所有保存都走它 —— 与后台写入（场景调度 / 自动接管）互斥，
    /// 不再有「草稿已落盘、尚未提交」的几毫秒被后台改动覆盖的窗口。
    /// </summary>
    public required SettingsMutator SettingsMutator { get; init; }

    /// <summary>更新服务（供「关于」页签的检查更新使用）。</summary>
    public required IUpdateService Update { get; init; }

    /// <summary>
    /// 主题服务（读系统深浅色与强调色，供「外观」页显示当前状态；docs/design/38）。
    /// 没有主题服务时页面仍能用，只是少显示状态。
    /// </summary>
    public Themes.ThemeService? Theme { get; init; }

    /// <summary>网络壁纸协调器（壁纸页显示刷新状态 / 手动刷新用；可空）。</summary>
    public Coordinators.NetworkWallpaperCoordinator? NetworkWallpaper { get; init; }

    /// <summary>开启副屏布局编辑（光标解锁，用户直接在副屏上拖卡片）。</summary>
    public Action? EditLayout { get; init; }

    /// <summary>当前界面里启用的插件 id（按显示顺序；场景快照用）。</summary>
    public Func<List<string>>? EnabledPluginIds { get; set; }

    /// <summary>把当前界面上的值写回设置（场景快照等需要「此刻看到的东西」时用）。</summary>
    public Action? CaptureAll { get; set; }

    /// <summary>
    /// 恢复默认仪表盘（布局 + 外观 + 内置插件启用 / 顺序；保留壁纸与其他插件）。
    /// 立刻保存并应用 —— 事务化与页面刷新由设置窗口实现（docs/design/47）。
    /// </summary>
    public Action? RestoreDefaultDashboard { get; set; }

    /// <summary>
    /// 生效设置被窗口之外的写入整体改动后（应用内容预设含布局 / 外观 / 皮肤快照），
    /// 重建插件状态并把所有已打开页面重新读入生效值（避免旧页面里的待保存布局覆盖回去）。
    /// </summary>
    public Action? ReloadAllPages { get; set; }
}

/// <summary>
/// 设置窗口：左侧菜单（扁平分类）+ 右侧内容。
///
/// 结构与分工见 docs/design/13-cursor-boundary-and-layout.md：
/// - 窗口只管导航与「保存 / 取消」；
/// - 每个页面自己负责读（Load）/ 写（Capture）；
/// - 插件的详细设置在**每个插件自己的页面**里，从「插件」列表页下钻进入（Windows 11 式层级，
///   2026-12-10 用户决定：导航不再把插件折叠成树状子项，左侧各项保持对齐）；
///   下钻页高亮父项「插件」，标题上方有返回按钮。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsContext _context;
    private readonly List<PluginEntryState> _pluginStates = new();
    private readonly Dictionary<string, FrameworkElement> _pages = new();
    private readonly Dictionary<string, Func<FrameworkElement>> _pageFactories = new();
    private readonly Dictionary<string, TreeViewItem> _navItems = new();
    private bool _suppressNavEvents;

    /// <summary>当前显示的页面 key（插件下钻页形如 <c>plugin:&lt;id&gt;</c>）。</summary>
    private string _currentPageKey = "general";

    public SettingsWindow(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        // Win11 材质（Mica）+ 圆角；不支持的系统自动降级为实心表面（docs/design/38 §七）。
        WindowBackdrop.Apply(this, () => _context.Theme?.Variant == ThemeVariant.Dark);

        // 主题变了 → 标题栏深浅色跟着变。
        if (_context.Theme is not null)
        {
            _context.Theme.Changed += (_, _) => Dispatcher.Invoke(() =>
                WindowBackdrop.UpdateDarkMode(this, _context.Theme?.Variant == ThemeVariant.Dark));
        }

        // 场景快照要的是「界面上的当前值」：插件启用状态由设置窗口自己掌握（插件列表页）。
        _context.EnabledPluginIds = () => _pluginStates
            .Where(s => s.Enabled)
            .Select(s => s.Descriptor.Id)
            .ToList();

        _context.CaptureAll = CaptureAllPages;
        _context.RestoreDefaultDashboard = RestoreDefaultDashboard;
        _context.ReloadAllPages = ReloadAllPagesFromSettings;

        LoadPluginStates();
        BuildNavigation();
        ShowPage("general");
    }

    /// <summary>把所有已打开页面的当前值写回设置对象。</summary>
    private void CaptureAllPages()
    {
        foreach (var page in _pages.Values.OfType<ISettingsPage>())
        {
            page.Capture(_context.Settings);
        }
    }

    // ---- 导航 -------------------------------------------------------------------

    private void BuildNavigation()
    {
        NavTree.Items.Clear();
        _navItems.Clear();
        _pageFactories.Clear();

        // 扁平导航（Windows 11 式层级）：插件不再折叠成树状子项 ——
        // 「插件」是一页列表，点条目下钻进各插件的独立设置页；左侧各项保持对齐。
        AddNavItem("general", "常规", () => new GeneralPage(_context), glyph: "\uE80F");
        AddNavItem("appearance", "外观", () => new AppearancePage(_context), glyph: "\uE790");
        AddNavItem("secondary", "副屏", () => new SecondaryPage(_context), glyph: "\uE7F4");
        AddNavItem("display", "显示", () => new DisplayPage(_context), glyph: "\uE8A9");
        AddNavItem("wallpaper", "壁纸", () => new WallpaperPage(_context), glyph: "\uE8B9");
        AddNavItem("plugins", "插件", () => new PluginsPage(_context, _pluginStates, NavigateToPlugin, ReloadPlugins), glyph: "\uE71D");
        AddNavItem("about", "关于", () => new AboutPage(_context), glyph: "\uE946");
    }

    private void AddNavItem(
        string key,
        string? header,
        Func<FrameworkElement> factory,
        string? glyph = null)
    {
        var item = new TreeViewItem
        {
            // Header 必须是字符串：冒烟脚本靠 UIA 的 TreeItem 可访问名定位菜单项。
            Header = header ?? string.Empty,
            Tag = key,
            Style = (Style)FindResource("NavItemStyle"),
        };

        if (glyph is not null)
        {
            NavChrome.SetGlyph(item, glyph);
        }

        // 已选中的项再点一次（下钻页里点「插件」回列表）：SelectedItemChanged 不会触发，这里兆住。
        item.PreviewMouseLeftButtonDown += OnNavItemMouseDown;

        _navItems[key] = item;
        _pageFactories[key] = factory;
        NavTree.Items.Add(item);
    }

    private void OnNavItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TreeViewItem item
            && ReferenceEquals(NavTree.SelectedItem, item)
            && item.Tag is string key
            && key != _currentPageKey)
        {
            ShowPage(key);
        }
    }

    /// <summary>从插件的下钻设置页返回插件列表。</summary>
    private void OnBack(object sender, RoutedEventArgs e) => ShowPage("plugins");

    private void OnNavSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_suppressNavEvents)
        {
            return;
        }

        if (e.NewValue is TreeViewItem { Tag: string key })
        {
            ShowPage(key);
        }
    }

    /// <summary>切到某个页面（页面第一次打开时才创建）。</summary>
    private void ShowPage(string key)
    {
        if (!_pages.TryGetValue(key, out var page))
        {
            page = CreatePage(key);
            if (page is null)
            {
                // 插件的下钻页可能随卸载消失 → 回退到插件列表。
                if (key.StartsWith("plugin:", StringComparison.Ordinal))
                {
                    ShowPage("plugins");
                }

                return;
            }

            _pages[key] = page;
            if (page is ISettingsPage settingsPage)
            {
                settingsPage.Load(_context.Settings);
            }
        }

        _currentPageKey = key;
        BackButton.Visibility = key.StartsWith("plugin:", StringComparison.Ordinal)
            ? Visibility.Visible
            : Visibility.Collapsed;

        PageHost.Content = page;
        PageTitle.Text = (page as ISettingsPage)?.Title ?? string.Empty;

        var description = (page as ISettingsPage)?.Description;
        PageDescription.Text = description ?? string.Empty;
        PageDescription.Visibility = string.IsNullOrWhiteSpace(description)
            ? Visibility.Collapsed
            : Visibility.Visible;

        if (page is ISettingsPage shown)
        {
            shown.OnShown();
        }

        // 页面切换：300ms 淡入（官方 durationSlow）；顶层导航只做淡入、不做位移（docs/design/40 §八）。
        // 系统关闭「动态效果」时 FadeIn 内部直接跳过。
        Motion.FadeIn(page, Motion.Page);

        // 插件的下钻页没有自己的导航项 → 高亮父项「插件」（Windows 11 式层级）。
        var navKey = _navItems.ContainsKey(key) ? key : "plugins";
        if (_navItems.TryGetValue(navKey, out var navItem))
        {
            _suppressNavEvents = true;
            navItem.IsSelected = true;
            _suppressNavEvents = false;
        }
    }

    private FrameworkElement? CreatePage(string key)
    {
        if (_pageFactories.TryGetValue(key, out var factory))
        {
            return factory();
        }

        if (key.StartsWith("plugin:", StringComparison.Ordinal))
        {
            var pluginId = key["plugin:".Length..];
            var state = _pluginStates.FirstOrDefault(s =>
                string.Equals(s.Descriptor.Id, pluginId, StringComparison.OrdinalIgnoreCase));
            return state is null ? null : new PluginPage(_context, state);
        }

        return null;
    }

    /// <summary>从插件列表下钻到某个插件的独立设置页（Windows 11 式层级导航）。</summary>
    private void NavigateToPlugin(string pluginId) => ShowPage("plugin:" + pluginId);

    /// <summary>
    /// 外部（如副屏编辑模式）启用了或禁用了某个插件时，同步设置窗口里的插件启用状态，
    /// 避免设置窗口开着时点「保存」把副屏刚改的开关覆盖回去。
    /// </summary>
    public void SyncPluginEnabled(string pluginId, bool enabled)
    {
        var state = _pluginStates.FirstOrDefault(s =>
            string.Equals(s.Descriptor.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (state is null || state.Enabled == enabled)
        {
            return;
        }

        state.Enabled = enabled;
        if (_pages.TryGetValue("plugins", out var page) && page is PluginsPage pluginsPage)
        {
            pluginsPage.RefreshInstalledRows();
        }

        // 下钻页（单个插件）里也有启用开关 → 同步刷新显示（键按 id 大小写不敏感）。
        foreach (var pair in _pages)
        {
            if (!pair.Key.StartsWith("plugin:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!pair.Key["plugin:".Length..].Equals(pluginId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (pair.Value is PluginPage single)
            {
                single.RefreshEnabledState(enabled);
            }
        }
    }

    // ---- 插件列表 ---------------------------------------------------------------

    /// <summary>按当前设置重建插件状态列表（顺序 = 副屏显示顺序）。</summary>
    /// <remarks>
    /// 排序规则只有一份实现：<see cref="PluginOrderResolver"/>（Plugins 层，有单测）。
    /// 这里以前自己写了一遍 OrderBy/ThenBy，与组合根那份重复且都没测试（2026-12-04 合并）。
    /// </remarks>
    private void LoadPluginStates()
    {
        _pluginStates.Clear();

        var disabled = new HashSet<string>(_context.Settings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        var orderedIds = PluginOrderResolver.Sort(
            _context.PluginService.ListAll().Select(p => p.Id),
            _context.Settings.PluginOrder);

        var byId = _context.PluginService.ListAll().ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var id in orderedIds)
        {
            if (!byId.TryGetValue(id, out var plugin))
            {
                continue;
            }

            _pluginStates.Add(new PluginEntryState
            {
                Descriptor = plugin,
                Enabled = !disabled.Contains(plugin.Id),
            });
        }
    }

    /// <summary>导入 / 卸载插件后重建列表与导航。</summary>
    private void ReloadPlugins()
    {
        var currentKey = _currentPageKey;

        LoadPluginStates();

        // 插件相关的页面要重建（它们持有旧的状态对象）。
        foreach (var key in _pages.Keys.Where(k => k == "plugins" || k.StartsWith("plugin:", StringComparison.Ordinal)).ToList())
        {
            _pages.Remove(key);
        }

        BuildNavigation();

        // 下钻页可能随卸载消失 → ShowPage 会自动回退到插件列表。
        ShowPage(currentKey);
    }

    // ---- 恢复默认仪表盘 ---------------------------------------------------------

    /// <summary>
    /// 恢复默认仪表盘：先捕获所有已打开页面的当前值（不丢用户其他未保存改动），
    /// 再在同一份写时复制草稿里应用 <see cref="DefaultDashboard" /> 并落盘提交；
    /// 最后重建插件状态并回填所有已打开页面，立刻生效（docs/design/47）。
    /// </summary>
    private void RestoreDefaultDashboard()
    {
        AppSettings before;
        AppSettings draft;

        try
        {
            (before, draft) = _context.SettingsMutator.SaveAndCommit(target =>
            {
                foreach (var page in _pages.Values.OfType<ISettingsPage>())
                {
                    page.Capture(target);
                }

                var screens = _context.SecondaryScreens();
                var selected = screens.FirstOrDefault(s =>
                        string.Equals(s.Id, target.SecondaryScreenId, StringComparison.OrdinalIgnoreCase))
                    ?? screens.FirstOrDefault();
                var css = DefaultDashboard.CssViewport(selected);
                DefaultDashboard.Apply(target, css.Width, css.Height);
            });
        }
        catch (Exception ex)
        {
            Dialogs.Error(this, $"恢复默认仪表盘失败：{ex.Message}\n\n日志目录：{_context.LogDirectory}", "ScreenMate");
            return;
        }

        ReloadAllPagesFromSettings();

        try
        {
            _context.OnSaved(before, draft);
        }
        catch (Exception ex)
        {
            Dialogs.Error(
                this,
                $"恢复默认仪表盘后应用设置失败：{ex.Message}\n\n请检查磁盘空间与文件夹权限后重试。日志目录：{_context.LogDirectory}",
                "ScreenMate");
        }
    }

    /// <summary>
    /// 生效设置整体变化后（恢复默认仪表盘 / 应用内容预设）：丢弃插件下钻页的旧状态，
    /// 把所有已打开页面重新读入生效值，并刷新当前页。
    /// </summary>
    private void ReloadAllPagesFromSettings()
    {
        // 插件下钻页持有旧的 PluginEntryState 对象 → 丢弃，之后按需重建。
        foreach (var key in _pages.Keys
                     .Where(k => k.StartsWith("plugin:", StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            _pages.Remove(key);
        }

        LoadPluginStates();

        foreach (var page in _pages.Values.OfType<ISettingsPage>())
        {
            page.Load(_context.Settings);
        }

        if (_pages.TryGetValue(_currentPageKey, out var current) && current is ISettingsPage shown)
        {
            shown.OnShown();
        }
    }

    // ---- 保存 / 取消 ------------------------------------------------------------

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // 写时复制 + 唯一写入口：克隆生效值 → 界面改动采到草稿 → 落盘 → 提交，
        // 全程在 SettingsMutator 的同一把锁里（2026-12-13，docs/design/32）：
        // → 写盘失败时内存里的设置没被污染（用户看到的还是保存前的值）；
        // → 与后台写入互斥，不再有「草稿已落盘、尚未提交」时被后台改动覆盖的窗口；
        // → 组合根拿 before（快照）与 after（草稿）比较，能正确算出「改了什么」。
        AppSettings before;
        AppSettings draft;

        try
        {
            (before, draft) = _context.SettingsMutator.SaveAndCommit(target =>
            {
                foreach (var page in _pages.Values.OfType<ISettingsPage>())
                {
                    page.Capture(target);
                }
            });
        }
        catch (Exception ex)
        {
            Dialogs.Error(this, $"保存失败：{ex.Message}\n\n日志目录：{_context.LogDirectory}", "ScreenMate");
            return;
        }

        try
        {
            // 插件自己的字段与密钥单独落盘（密钥走 DPAPI，不进 plugin-settings）。
            // 放在主设置之后写：主设置写失败就什么都不生效，避免「一半生效」。
            foreach (var page in _pages.Values.OfType<PluginPage>())
            {
                page.SavePluginValues();
            }
        }
        catch (Exception ex)
        {
            Dialogs.Error(this, $"保存失败：{ex.Message}\n\n日志目录：{_context.LogDirectory}", "ScreenMate");
            return;
        }

        try
        {
            _context.OnSaved(before, draft);
        }
        catch (Exception ex)
        {
            Dialogs.Error(
                this,
                $"设置保存失败：{ex.Message}\n\n请检查磁盘空间与文件夹权限后重试。日志目录：{_context.LogDirectory}",
                "ScreenMate");
            return;
        }

        // 保存**不关窗**：设置窗口是常驻的非模态窗口，改一项保存一项，
        // 不用每次保存都把窗口关掉重新打开（2026-12-11 用户决定）。
        // 改动已经写盘并提交为生效值，界面上的值就是当前生效的值。
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        CloseWindow();
    }

    /// <summary>
    /// 关闭设置窗口。
    ///
    /// 注意：**不能**给 DialogResult 赋值——设置窗口是非模态打开的（<c>Show()</c>），
    /// WPF 只允许给 ShowDialog 打开的窗口设 DialogResult，否则抛 InvalidOperationException，
    /// 未处理异常会直接带崩整个进程（真机事故：点「保存」→ 界面卡住几秒 → 进程消失）。
    /// </summary>
    private void CloseWindow() => Close();
}
