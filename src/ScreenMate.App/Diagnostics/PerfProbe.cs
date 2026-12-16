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

        // 压测插件（docs/research/11）：R8 隔离后插件在独立 iframe 里，页面不能再凭空造 blob 插件 →
        // 由探针在临时目录生成 N 个真实插件目录走同一条加载 / 隔离主机 / iframe 链路。
        var stressPluginsRoot = Path.Combine(paths.AppDataRoot, "stress-plugins");
        PrepareStressPlugins(stressPluginsRoot, count);

        var host = new DashboardHost(
            paths,
            () => new PluginLoader(new PluginSettingsStore(paths.PluginSettingsRoot)),
            bridge,
            logSink,
            app.Dispatcher,
            () => new[] { new PluginSource("https://screenmate.local/stress", stressPluginsRoot) },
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
    /// 用真实 WebRoot 加载 7 个内置插件，验证隔离 iframe / 托管定时器链路是否跑通，
    /// 把每张卡渲染出的文字打到日志，并**隔 2.5 秒比对两帧时钟文本**（时钟不走 = 托管定时器断了；
    /// 2026-12-16 踩过：只看首帧渲染的探针看不见「停在首帧」的时钟）。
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

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                var core = view.CoreWebView2 ?? throw new InvalidOperationException("WebView2 尚未就绪");
                var raw = await core.ExecuteScriptAsync(
                    "JSON.stringify({ ready: window.PluginHost && window.PluginHost.readyCount ? window.PluginHost.readyCount() : -1, " +
                    "host: window.PluginHost ? window.PluginHost.count() : -1, " +
                    "frames: document.querySelectorAll('iframe.plugin-frame').length, " +
                    "effects: window.ScreenEffects ? window.ScreenEffects.debugInfo() : null, " +
                    "errors: window.__smPluginErrors || [] })");
                var report = JsonSerializer.Deserialize<string>(raw);
                log?.Invoke($"[plugins-probe] report {report ?? "null"}");
                var frames1 = await host.CollectFrameReportAsync();
                log?.Invoke($"[plugins-probe] frames {frames1}");

                // 时钟在不在走：隔 2.5 秒（1s 定时器必过 2 拍）再读一次，文本没变 = 托管定时器没在跑。
                await Task.Delay(2500);
                var frames2 = await host.CollectFrameReportAsync();
                var clockTicks = ClockTicked(frames1, frames2);
                log?.Invoke($"[plugins-probe] clock ticks: {clockTicks}");
                if (!clockTicks)
                {
                    exitCode = 1;
                }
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

    /// <summary>两帧报告里的时钟文本有没有前进（相等 = 时钟冻结 / 托管定时器断了）。</summary>
    private static bool ClockTicked(string frames1, string frames2)
    {
        var first = ExtractFrameText(frames1, "clock");
        var second = ExtractFrameText(frames2, "clock");
        return first.Length > 0 && second.Length > 0
            && !string.Equals(first, second, StringComparison.Ordinal);
    }

    /// <summary>从 CollectFrameReportAsync 的 JSON 里取某个插件的文本（取不到返回空串）。</summary>
    private static string ExtractFrameText(string framesJson, string id)
    {
        try
        {
            using var doc = JsonDocument.Parse(framesJson);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var itemId)
                    && string.Equals(itemId.GetString(), id, StringComparison.Ordinal)
                    && item.TryGetProperty("text", out var text))
                {
                    return text.GetString() ?? string.Empty;
                }
            }
        }
        catch (JsonException)
        {
            // 报告格式不对：按「取不到」处理，让判据落在「时钟没走」上。
        }

        return string.Empty;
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

    /// <summary>
    /// 为压测生成 count 个真实插件目录（manifest 合法、宿主会走完整校验 + 隔离主机 + iframe 加载）。
    /// 每个插件：时钟样式的文字 + 一个 CSS 脉冲动画（第一张卡额外开 ctx.light，走光源链路）。
    /// </summary>
    private static void PrepareStressPlugins(string root, int count)
    {
        var manifestTemplate = new
        {
            name = "压测卡",
            version = "1.0.0",
            apiVersion = 1,
            entry = "index.js",
            style = "style.css",
            description = "性能压测用的合成插件卡片",
            author = "ScreenMate",
            license = "MIT",
            iconGlyph = "E823",
            category = "other",
            size = new { w = 2, h = 1 },
            minSize = new { w = 120, h = 64 },
            permissions = Array.Empty<string>(),
        };

        const string script = "(function () {\n"
            + "  ScreenMate.register({\n"
            + "    init: function (ctx) {\n"
            + "      this.ctx = ctx;\n"
            + "      var label = (ctx.settings && ctx.settings.label) || 'stress';\n"
            + "      ctx.root.innerHTML = '<div class=\"stress-body\"><div class=\"stress-bar\"></div><span class=\"stress-label\">' + label + '</span></div>';\n"
            + "      this.el = ctx.root.querySelector('.stress-label');\n"
            + "    },\n"
            + "    start: function () {\n"
            + "      var self = this;\n"
            + "      this.ctx.setInterval(function () { if (self.el) self.el.textContent = 'card ' + (Date.now() % 100000); }, 1000);\n"
            + "    },\n"
            + "  });\n"
            + "})();\n";

        const string style = ".stress-body { display: flex; flex-direction: column; justify-content: center; gap: var(--space-8); height: 100%; }\n"
            + ".stress-bar { height: var(--space-4); width: 70%; border-radius: var(--radius-small); background: var(--accent-base); animation: stress-pulse 2s ease-in-out infinite; }\n"
            + ".stress-label { font-size: var(--font-size-caption); color: var(--text-secondary); }\n"
            + "@keyframes stress-pulse { 0% { opacity: 0.35; transform: scaleX(0.5); } 50% { opacity: 1; transform: scaleX(1); } 100% { opacity: 0.35; transform: scaleX(0.5); } }\n";

        Directory.CreateDirectory(root);
        for (var i = 0; i < count; i++)
        {
            var id = "stress-" + i;
            var dir = Path.Combine(root, id);
            Directory.CreateDirectory(dir);
            var manifest = System.Text.Json.JsonSerializer.Serialize(new
            {
                id,
                name = "压测卡 " + (i + 1),
                manifestTemplate.version,
                manifestTemplate.apiVersion,
                manifestTemplate.entry,
                manifestTemplate.style,
                manifestTemplate.description,
                manifestTemplate.author,
                manifestTemplate.license,
                manifestTemplate.iconGlyph,
                manifestTemplate.category,
                manifestTemplate.size,
                manifestTemplate.minSize,
                manifestTemplate.permissions,
            });
            File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest, Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "index.js"), script, Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "style.css"), style, Encoding.UTF8);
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
