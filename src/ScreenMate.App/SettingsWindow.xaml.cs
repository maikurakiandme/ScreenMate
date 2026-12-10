using System.Windows;
using System.Windows.Controls;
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

    /// <summary>捕获当前前台窗口（返回进程名与标题；无前台窗口返回 null）。</summary>
    public required Func<(string ProcessName, string Title)?> CaptureForegroundWindow { get; init; }

    /// <summary>
    /// 设置保存后由组合根执行（热键重注册、壁纸重载、仪表盘重载）。
    ///
    /// <para>参数：<c>before</c> = 保存前的生效设置，<c>after</c> = 保存后的草稿。
    /// **两者必须是不同的对象**——组合根靠它们算「改了什么」（如换副屏要重启接管），
    /// 传同一个引用会让判定恒为 false（真机 bug：换副屏后接管不迁移）。</para>
    /// </summary>
    public required Action<AppSettings, AppSettings> OnSaved { get; init; }

    /// <summary>
    /// 写时复制保存（写盘成功才提交；失败不污染生效中的设置）。
    /// 见 <see cref="SettingsSaveService" />。
    /// </summary>
    public required SettingsSaveService SettingsSaver { get; init; }

    /// <summary>更新服务（供「关于」页签的检查更新使用）。</summary>
    public required IUpdateService Update { get; init; }

    /// <summary>
    /// 主题服务（读系统深浅色与强调色，供「外观」页显示当前状态；docs/design/38）。
    /// 没有主题服务时页面仍能用，只是少显示状态。
    /// </summary>
    public Themes.ThemeService? Theme { get; init; }

    /// <summary>开启副屏布局编辑（光标解锁，用户直接在副屏上拖卡片）。</summary>
    public Action? EditLayout { get; init; }

    /// <summary>当前界面里启用的插件 id（按显示顺序；场景快照用）。</summary>
    public Func<List<string>>? EnabledPluginIds { get; set; }

    /// <summary>把当前界面上的值写回设置（场景快照等需要「此刻看到的东西」时用）。</summary>
    public Action? CaptureAll { get; set; }

    /// <summary>关闭设置窗口（「应用此场景」后要关窗）。</summary>
    public Action? CloseWindow { get; init; }
}

/// <summary>
/// 设置窗口：左侧菜单（分类 + 每个插件一个独立设置页）+ 右侧内容。
///
/// 结构与分工见 docs/design/13-cursor-boundary-and-layout.md：
/// - 窗口只管导航与「保存 / 取消」；
/// - 每个页面自己负责读（Load）/ 写（Capture）；
/// - 插件的详细设置在**每个插件自己的页面**里，插件之间靠图标 + 名称 + id + 版本 + 说明区分。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsContext _context;
    private readonly List<PluginEntryState> _pluginStates = new();
    private readonly Dictionary<string, FrameworkElement> _pages = new();
    private readonly Dictionary<string, TreeViewItem> _navItems = new();
    private bool _suppressNavEvents;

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

        // 场景快照要的是「界面上的当前值」：插件启用状态由设置窗口自己掌握（插件总览页）。
        _context.EnabledPluginIds = () => _pluginStates
            .Where(s => s.Enabled)
            .Select(s => s.Descriptor.Id)
            .ToList();

        _context.CaptureAll = CaptureAllPages;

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

        AddNavItem("general", "常规", () => new GeneralPage(_context), glyph: "\uE80F");
        AddNavItem("appearance", "外观", () => new AppearancePage(_context), glyph: "\uE790");
        AddNavItem("secondary", "副屏", () => new SecondaryPage(_context), glyph: "\uE7F4");
        AddNavItem("display", "显示与布局", () => new DisplayPage(_context), glyph: "\uE8A9");
        AddNavItem("wallpaper", "壁纸", () => new WallpaperPage(_context), glyph: "\uE8B9");

        // 插件：父节点是分组（可折叠），子节点是每个插件自己的设置页。
        var group = new TreeViewItem
        {
            Header = "插件",
            IsExpanded = true,
            Style = (Style)FindResource("NavGroupStyle"),
        };
        NavChrome.SetGlyph(group, "\uE71D");
        NavTree.Items.Add(group);

        // 插件总览原来 Header 是空串 → 导航里是一行看不见也点不到的空白行（2026-12-10 目检发现）。
        AddNavItem("plugins", "插件总览", () => new PluginsPage(_context, _pluginStates, NavigateToPlugin, ReloadPlugins), group, glyph: null);

        foreach (var state in _pluginStates)
        {
            var plugin = state.Descriptor;
            var key = "plugin:" + plugin.Id;
            // 宿主 chrome 一律用单色图标字形（manifest 的 iconGlyph）；
            // 只有老插件没有字形时才回退到 emoji 标识（docs/design/40 §4）。
            if (plugin.HasGlyph)
            {
                AddNavItem(key, plugin.Name, () => new PluginPage(_context, state), group, glyph: plugin.IconGlyph);
            }
            else
            {
                AddNavItem(key, $"{plugin.Badge}  {plugin.Name}", () => new PluginPage(_context, state), group, glyph: null);
            }
        }

        AddNavItem("scenes", "场景", () => new ScenesPage(_context), glyph: "\uE8F1");
        AddNavItem("schedule", "定时", () => new SchedulePage(_context), glyph: "\uE917");
        AddNavItem("about", "关于", () => new AboutPage(_context), glyph: "\uE946");
    }

    private void AddNavItem(
        string key,
        string? header,
        Func<FrameworkElement> factory,
        TreeViewItem? parent = null,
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

        _navItems[key] = item;
        if (parent is null)
        {
            NavTree.Items.Add(item);
        }
        else
        {
            parent.Items.Add(item);
        }
    }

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
                return;
            }

            _pages[key] = page;
            if (page is ISettingsPage settingsPage)
            {
                settingsPage.Load(_context.Settings);
            }
        }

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

        if (_navItems.TryGetValue(key, out var navItem))
        {
            _suppressNavEvents = true;
            navItem.IsSelected = true;
            _suppressNavEvents = false;
        }
    }

    private FrameworkElement? CreatePage(string key)
    {
        if (key == "general")
        {
            return new GeneralPage(_context);
        }

        if (key == "appearance")
        {
            return new AppearancePage(_context);
        }

        if (key == "secondary")
        {
            return new SecondaryPage(_context);
        }

        if (key == "display")
        {
            return new DisplayPage(_context);
        }

        if (key == "wallpaper")
        {
            return new WallpaperPage(_context);
        }

        if (key == "plugins")
        {
            return new PluginsPage(_context, _pluginStates, NavigateToPlugin, ReloadPlugins);
        }

        if (key == "scenes")
        {
            return new ScenesPage(_context);
        }

        if (key == "schedule")
        {
            return new SchedulePage(_context);
        }

        if (key == "about")
        {
            return new AboutPage(_context);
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

    /// <summary>从插件总览跳到某个插件的独立设置页。</summary>
    private void NavigateToPlugin(string pluginId)
    {
        var key = "plugin:" + pluginId;
        if (_navItems.TryGetValue(key, out var item))
        {
            item.IsSelected = true;
            return;
        }

        ShowPage(key);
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
        var currentKey = SelectedNavKey();

        LoadPluginStates();

        // 插件相关的页面要重建（它们持有旧的状态对象）。
        foreach (var key in _pages.Keys.Where(k => k == "plugins" || k.StartsWith("plugin:", StringComparison.Ordinal)).ToList())
        {
            _pages.Remove(key);
        }

        BuildNavigation();
        ShowPage(currentKey ?? "plugins");
    }

    private string? SelectedNavKey()
        => (NavTree.SelectedItem as TreeViewItem)?.Tag as string;

    // ---- 保存 / 取消 ------------------------------------------------------------

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // 写时复制：界面改动写到**草稿**上，生效中的设置保持不动。
        // → 写盘失败时内存里的设置没被污染（用户看到的还是保存前的值）；
        // → 组合根拿 before（生效值）与 after（草稿）比较，能正确算出「改了什么」。
        var before = _context.Settings;
        AppSettings draft;

        try
        {
            draft = _context.SettingsSaver.Save(before, target =>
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

        CloseWindow();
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
