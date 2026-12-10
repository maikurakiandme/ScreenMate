using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenMate.App.Hosting;
using ScreenMate.Core.Themes;

// System.Windows 里也有一个 ThemeMode（WPF 的主题枚举），这里明确用我们自己的。
using ThemeMode = ScreenMate.Core.Themes.ThemeMode;

namespace ScreenMate.App.Themes;

/// <summary>
/// 界面主题服务（docs/design/38）。
///
/// <para><b>职责</b>：① 读系统的深浅色与强调色；② 换掉 WPF 侧的颜色资源字典（浅色 / 深色两套）；
/// ③ 把强调色推给仪表盘页面（WebView2 读不到注册表，必须由宿主推）。</para>
///
/// <para><b>范围</b>：只作用于<b>设置窗口与欢迎窗口</b>；副屏仪表盘恒定深色玻璃层
/// （要压在任意壁纸上都能看清，见 docs/design/38 §4.1）。</para>
///
/// <para><b>为什么不引第三方库</b>：Win32 没有 <c>SPI_GETACCENTCOLOR</c>，系统强调色只能从注册表读
/// （见 <see cref="ThemeSystemProbe" />）；深浅色同理。三处注册表读取足够，不值得为它改 TFM 引 WinRT。</para>
///
/// <para><b>系统主题变了怎么知道</b>：Win32 没有 <c>SystemEvents</c>（<c>Microsoft.Win32.SystemEvents</c>
/// 不在 WindowsDesktop 共享框架里，引它要新增依赖）→ 自己开一个隐藏的 <see cref="HwndSource" /> 收
/// <c>WM_SETTINGCHANGE</c>。<b>没变化就不动资源字典</b>（换字典会让界面闪一下）。</para>
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int GWL_EXSTYLE = -20;

    /// <summary>WS_EX_TOOLWINDOW：工具窗口不进任务栏、也不进 Alt+Tab。</summary>
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private readonly AppPaths _paths;
    private readonly Func<DashboardHost?> _dashboard;
    private readonly Action<string>? _log;
    private readonly HwndSource _watcher;

    private ThemeMode _mode = ThemeMode.Auto;
    private ThemeVariant _variant = ThemeVariant.Dark;
    private ThemeAccentSet _accent;
    private bool _highContrast;

    /// <summary>主题变了（用户改了系统主题或设置保存了）。</summary>
    public event EventHandler? Changed;

    /// <param name="paths">路径（写 web-data/theme.json 用）。</param>
    /// <param name="dashboard">仪表盘宿主（推强调色给页面用；启动早期可能还没有）。</param>
    /// <param name="log">日志。</param>
    public ThemeService(AppPaths paths, Func<DashboardHost?> dashboard, Action<string>? log = null)
    {
        _paths = paths;
        _dashboard = dashboard;
        _log = log;

        var surface = ThemeTokens.ColorOf("SurfaceBase", ThemeVariant.Dark)!.Value;
        _accent = ThemeAccent.Derive(ThemeTokens.AccentDarkDefault, surface);

        // 隐藏的消息窗口：只用来收 WM_SETTINGCHANGE。
        // 必须是工具窗口 —— 否则会在任务栏留一个空白条目（托盘应用的常见坑）。
        var parameters = new HwndSourceParameters("ScreenMateThemeWatcher")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
        };

        _watcher = new HwndSource(parameters);
        _watcher.AddHook(OnWindowMessage);
        SetWindowLongPtr(
            _watcher.Handle,
            GWL_EXSTYLE,
            new IntPtr(GetWindowLongPtr(_watcher.Handle, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW));
    }

    /// <summary>当前生效的变体。</summary>
    public ThemeVariant Variant => _variant;

    /// <summary>当前强调色组。</summary>
    public ThemeAccentSet Accent => _accent;

    /// <summary>系统是不是高对比度（高对比度下不注入自己的强调色）。</summary>
    public bool IsHighContrast => _highContrast;

    /// <summary>按设置里的模式初始化（启动时调用）。</summary>
    /// <param name="mode">主题模式。</param>
    public void Initialize(ThemeMode mode)
    {
        _mode = mode;
        Refresh(force: true);
    }

    /// <summary>设置保存后切换模式。</summary>
    /// <param name="mode">主题模式。</param>
    public void SetMode(ThemeMode mode)
    {
        if (_mode == mode)
        {
            return;
        }

        _mode = mode;
        Refresh(force: true);
    }

    /// <summary>
    /// 重新读系统主题（系统主题变了 / 设置窗口打开时）。
    /// </summary>
    /// <param name="force">为 true 时即使没变化也重新应用（初始化用）。</param>
    public void Refresh(bool force = false)
    {
        var highContrast = ThemeSystemProbe.IsHighContrast();
        var systemLight = ThemeSystemProbe.IsSystemLight();
        var variant = ThemeModes.Resolve(_mode, systemLight);

        var surface = ThemeTokens.ColorOf("SurfaceBase", variant)!.Value;
        var fallback = ThemeTokens.ColorOf("AccentBase", variant)!.Value;
        var baseAccent = highContrast ? fallback : ThemeSystemProbe.ReadAccentColor() ?? fallback;
        var accent = ThemeAccent.Derive(baseAccent, surface);

        // 没变化就别动资源字典（换字典会让界面闪一下）。
        if (!force && variant == _variant && accent == _accent && highContrast == _highContrast)
        {
            return;
        }

        _variant = variant;
        _accent = accent;
        _highContrast = highContrast;

        ApplyResources();
        PushToPage();

        _log?.Invoke($"主题：{_variant}（系统{(systemLight ? "浅色" : "深色")}），强调色 {_accent.Base.ToHexRgb()}。");
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>把强调色换进 WPF 资源（并刷新引用它的控件）。</summary>
    private void ApplyResources()
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        var file = Variant == ThemeVariant.Light ? "Tokens.Light.xaml" : "Tokens.Dark.xaml";
        var dictionary = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{file}", UriKind.Absolute) };

        var merged = resources.MergedDictionaries;

        // 约定：索引 0 = 度量（Metrics.xaml，与主题无关），索引 1 = 当前颜色字典。
        if (merged.Count == 0)
        {
            merged.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Metrics.xaml", UriKind.Absolute) });
        }

        if (merged.Count == 1)
        {
            merged.Add(dictionary);
        }
        else
        {
            merged[1] = dictionary;
        }

        // 强调色覆盖：XAML 里的画刷是**冻结的共享实例**，不能改它的 Color ——
        // 只能换成新画刷放进顶层资源（顶层优先于合并字典）。
        SetBrush(resources, "AccentBaseBrush", Accent.Base);
        SetBrush(resources, "AccentHoverBrush", Accent.Hover);
        SetBrush(resources, "AccentPressedBrush", Accent.Pressed);
        SetBrush(resources, "AccentSubtleBrush", Accent.Subtle);
        SetBrush(resources, "OnAccentBrush", Accent.OnAccent);

        // 窗口表面：材质可用时半透明（Mica 透出来），否则实心。
        // 窗口根容器用 DynamicResource 引用它 → 主题切换后仍然跟随（docs/design/39 A4）。
        var plan = ThemeBackdrop.Plan(Environment.OSVersion.Version.Build, _variant == ThemeVariant.Dark);
        var windowSurface = ThemeTokens.ColorOf("SurfaceWindow", _variant)!.Value;
        SetBrush(resources, "SurfaceWindowBrush", plan.TranslucentSurface
            ? windowSurface with { A = TranslucentSurfaceAlpha }
            : windowSurface);
    }

    /// <summary>材质生效时窗口表面的不透明度（0xD1 ≈ 0.82：透得出材质，又不影响文字对比度）。</summary>
    private const byte TranslucentSurfaceAlpha = 0xD1;

    private static void SetBrush(ResourceDictionary resources, string key, ThemeColor color)
        => resources[key] = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));

    /// <summary>把强调色写进 web-data 并推给页面（WebView2 读不到注册表）。</summary>
    public void PushToPage()
    {
        var payload = PagePayload();

        try
        {
            Directory.CreateDirectory(_paths.WebDataRoot);
            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(_paths.WebDataRoot, "theme.json"), json);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"写主题文件失败：{ex.Message}");
        }

        _dashboard()?.SendEvent("theme", payload);
    }

    /// <summary>给页面的载荷（强调色 + 变体名）。</summary>
    /// <returns>可序列化的对象。</returns>
    public object PagePayload() => new
    {
        variant = Variant == ThemeVariant.Light ? "light" : "dark",
        accent = new
        {
            @base = Accent.Base.ToHexRgb(),
            hover = Accent.Hover.ToHexRgb(),
            pressed = Accent.Pressed.ToHexRgb(),
            subtle = Accent.Subtle.ToHexRgb(),
            onAccent = Accent.OnAccent.ToHexRgb(),
        },
    };

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_SETTINGCHANGE)
        {
            // 系统主题 / 强调色 / 高对比度变化 → 重读一次。
            // 注册表读两次而已，代价可忽略；「没变化不动资源」由 Refresh 内部保证。
            Refresh();
        }

        return IntPtr.Zero;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _watcher.RemoveHook(OnWindowMessage);
        _watcher.Dispose();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
