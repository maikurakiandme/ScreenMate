using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenMate.App.Hosting;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Plugins;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 100 卡压测探针（诊断工具，<c>--perf-probe [张数]</c>，默认 100；docs/research/10 §6）。
///
/// <para>在单实例互斥体之前分流：自己起一个 WPF 窗口 + 一个 WebView2，用**和真机同一套**
/// DashboardHost 加载页面（URL 带 <c>?stress=N&amp;perf=1</c>）→ 页面按真实加载路径挂 N 张合成卡片
/// （Shadow DOM、blob 脚本、托管定时器、动画、光效全走一遍）→ 预热后采样
/// 帧时间 p50 / p95 / 最长帧、长任务、JS 堆、卡片数。结果打日志（`[perf-probe]`）。</para>
///
/// <para>注意：这是「窗口 1920×1080 的基线」，不是 4K 真机验收；4K 真机压测按
/// docs/research/10 的 P2 用 dev-sim / 真副屏跑。</para>
/// </summary>
internal static class PerfProbe
{
    private const int WarmupSeconds = 6;
    private const int MeasureSeconds = 8;

    public static void Run(string[] args, Action<string>? log = null)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var count = ParseCount(args);
        var (windowWidth, windowHeight) = ParseSize(args);
        var sizeLabel = $"{windowWidth}x{windowHeight}";

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var paths = new AppPaths(Path.Combine(Path.GetTempPath(), "screenmate-perf-probe"));
        var logSink = new CallbackLog(message => log?.Invoke(message));
        var bridge = new BridgeDispatcher(logSink);
        bridge.Register("log", _ => true);

        var host = new DashboardHost(
            paths,
            () => new PluginLoader(new PluginSettingsStore(paths.PluginSettingsRoot)),
            bridge,
            logSink,
            app.Dispatcher,
            () => Array.Empty<PluginSource>(),
            diagnostics: false);

        var view = new Microsoft.Web.WebView2.Wpf.WebView2();
        // 尺寸参数是**物理像素**（目标分辨率）；实际窗口按当前 DPI 缩放换算成 DIP，
        // 这样 WebView2 的 backing store 就是目标物理像素面积（docs/research/10 P2）。
        // 窗口无边框、允许大于屏幕。窗口先给一个小尺寸，Loaded 后再按 DPI 换算调整。
        // 注意：Windows 会把窗口高度夹到屏幕高度以内（宽度不夹）→ 用更宽的尺寸凑等效面积。
        var window = new Window
        {
            Title = "ScreenMate perf probe",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Width = 320,
            Height = 240,
            Left = 0,
            Top = 0,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false,
            Content = view,
        };

        var exitCode = 0;

        window.Loaded += async (_, _) =>
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(window);
                var scale = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                var widthDip = windowWidth / scale;
                var heightDip = windowHeight / scale;
                view.Width = widthDip;
                view.Height = heightDip;
                window.Width = widthDip;
                window.Height = heightDip;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                log?.Invoke($"[perf-probe] size={sizeLabel} targetPhysical={windowWidth}x{windowHeight} "
                    + $"dpiScale={scale:0.##} windowDip={window.ActualWidth:0}x{window.ActualHeight:0} "
                    + $"viewDip={view.ActualWidth:0}x{view.ActualHeight:0}");

                await host.EnsureReadyAsync(view, 4, wallpaperFolder: null, stress: count);
                var core = view.CoreWebView2;
                if (core is not null)
                {
                    // 开启 CDP Performance 域（不依赖 DevTools UI）：采样时取布局 / 脚本 / 任务耗时。
                    await core.CallDevToolsProtocolMethodAsync("Performance.enable", "{}");
                }

                log?.Invoke($"[perf-probe] size={sizeLabel} 已加载 {count} 张合成卡片，预热 {WarmupSeconds}s 后采样 {MeasureSeconds}s…");
            }
            catch (Exception ex)
            {
                log?.Invoke($"[perf-probe] 加载失败：{ex.Message}");
                exitCode = 1;
                window.Close();
            }
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(WarmupSeconds) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await Task.Delay(MeasureSeconds * 1000);
            try
            {
                var core = view.CoreWebView2
                    ?? throw new InvalidOperationException("WebView2 尚未就绪");
                var raw = await core.ExecuteScriptAsync(
                    "window.ScreenPerf ? JSON.stringify(window.ScreenPerf.report()) : 'null'");
                var report = JsonSerializer.Deserialize<string>(raw);
                log?.Invoke($"[perf-probe] size={sizeLabel} report {report ?? "null"}");

                var cdp = await CollectCdpMetricsAsync(core);
                log?.Invoke($"[perf-probe] size={sizeLabel} cdp {cdp}");
            }
            catch (Exception ex)
            {
                log?.Invoke($"[perf-probe] 采样失败：{ex.Message}");
                exitCode = 1;
            }
            finally
            {
                host.Dispose();
                window.Close();
                Environment.Exit(exitCode);
            }
        };
        timer.Start();

        app.Run(window);
    }

    /// <summary>
    /// 内置插件冒烟探针（<c>--plugins-probe</c>）：不接管、不进托盘，只在临时窗口里
    /// 用真实 WebRoot 加载 6 个内置插件，验证 Shadow DOM / blob 脚本 / 托管定时器链路是否跑通，
    /// 并把每张卡渲染出的文字前 40 字打到日志。
    /// </summary>
    public static void RunPlugins(Action<string>? log = null)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var paths = new AppPaths(Path.Combine(Path.GetTempPath(), "screenmate-plugins-probe"));
        var logSink = new CallbackLog(message => log?.Invoke(message));
        var bridge = new BridgeDispatcher(logSink);
        bridge.Register("log", _ => true);

        // 打开台灯（临时目录里的设置，不碰用户数据）：验证 ctx.light 在真实插件里的链路。
        new PluginSettingsStore(paths.PluginSettingsRoot).Save("lamp", new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["enabled"] = System.Text.Json.JsonSerializer.SerializeToElement(true),
        });

        var host = new DashboardHost(
            paths,
            () => new PluginLoader(new PluginSettingsStore(paths.PluginSettingsRoot)),
            bridge,
            logSink,
            app.Dispatcher,
            () => new[] { new PluginSource($"https://{DashboardHost.BuiltInHost}/plugins", paths.BuiltInPluginsRoot, IsBuiltIn: true) },
            diagnostics: false);

        var view = new Microsoft.Web.WebView2.Wpf.WebView2();
        var window = new Window
        {
            Title = "ScreenMate plugins probe",
            Width = 1920,
            Height = 1080,
            Left = 0,
            Top = 0,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = view,
        };

        var exitCode = 0;

        window.Loaded += async (_, _) =>
        {
            try
            {
                await host.EnsureReadyAsync(view, 4);
            }
            catch (Exception ex)
            {
                log?.Invoke($"[plugins-probe] 加载失败：{ex.Message}");
                exitCode = 1;
                window.Close();
            }
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                var core = view.CoreWebView2 ?? throw new InvalidOperationException("WebView2 尚未就绪");
                var raw = await core.ExecuteScriptAsync(
                    "JSON.stringify({ registered: window.ScreenMate ? window.ScreenMate.plugins.length : -1, " +
                    "host: window.PluginHost ? window.PluginHost.count() : -1, " +
                    "cards: Array.from(window.PluginHost ? window.PluginHost.instances() : []).map(function (i) { " +
                    "var r = i.el.querySelector('.plugin-body').shadowRoot; " +
                    "var c = r ? r.querySelector('.sm-content') : null; " +
                    "return { id: i.id, text: (c ? c.textContent : '').trim().replace(/\\s+/g, ' ').slice(0, 40) }; " +
                    "}), effects: window.ScreenEffects ? window.ScreenEffects.debugInfo() : null, " +
                    "errors: window.__smPluginErrors || [] })");
                var report = JsonSerializer.Deserialize<string>(raw);
                log?.Invoke($"[plugins-probe] report {report ?? "null"}");
            }
            catch (Exception ex)
            {
                log?.Invoke($"[plugins-probe] 采样失败：{ex.Message}");
                exitCode = 1;
            }
            finally
            {
                host.Dispose();
                window.Close();
                Environment.Exit(exitCode);
            }
        };
        timer.Start();

        app.Run(window);
    }

    /// <summary>读 CDP Performance.getMetrics 的关键项（布局 / 样式重算 / 脚本 / 任务耗时 / JS 堆）。</summary>
    private static async Task<string> CollectCdpMetricsAsync(Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal)
        {
            "Nodes", "JSEventListeners", "LayoutCount", "RecalcStyleCount",
            "LayoutDuration", "RecalcStyleDuration", "ScriptDuration", "TaskDuration", "JSHeapUsedSize",
        };

        try
        {
            var json = await core.CallDevToolsProtocolMethodAsync("Performance.getMetrics", "{}");
            using var doc = JsonDocument.Parse(json);
            var result = new Dictionary<string, double>();
            if (doc.RootElement.TryGetProperty("metrics", out var metrics) && metrics.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in metrics.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("name", out var nameEl)
                        || !item.TryGetProperty("value", out var valueEl)
                        || nameEl.ValueKind != JsonValueKind.String
                        || valueEl.ValueKind != JsonValueKind.Number)
                    {
                        continue;
                    }

                    var name = nameEl.GetString();
                    if (name is not null && wanted.Contains(name))
                    {
                        result[name] = valueEl.GetDouble();
                    }
                }
            }

            return JsonSerializer.Serialize(result);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message });
        }
    }

    private static (int Width, int Height) ParseSize(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            string? value = null;
            if (string.Equals(args[i], "--size", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                value = args[i + 1];
            }
            else if (args[i].StartsWith("--size=", StringComparison.OrdinalIgnoreCase))
            {
                value = args[i]["--size=".Length..];
            }

            if (value is null)
            {
                continue;
            }

            var parts = value.ToLowerInvariant().Split('x');
            if (parts.Length == 2
                && int.TryParse(parts[0], out var width)
                && int.TryParse(parts[1], out var height)
                && width >= 640 && height >= 480)
            {
                return (Math.Min(width, 7680), Math.Min(height, 4320));
            }
        }

        return (1920, 1080);
    }

    private static int ParseCount(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--perf-probe", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(args[i + 1], out var parsed))
            {
                return Math.Clamp(parsed, 1, 200);
            }
        }

        return 100;
    }

    private sealed class CallbackLog(Action<string> write) : IAppLog
    {
        public void Info(string message) => write(message);

        public void Warn(string message) => write("WARN " + message);

        public void Error(string message, Exception? exception = null)
            => write("ERROR " + message + (exception is null ? string.Empty : "：" + exception.Message));
    }
}
