using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenMate.App.Hosting;
using ScreenMate.Content;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Monitoring;
using ScreenMate.Core.Net;
using ScreenMate.App.Monitoring;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 默认布局视觉预览探针（<c>--layout-shot &lt;out.png&gt;</c>）：用临时 AppData 目录
/// 起一个真实 WebView2（同一套 DashboardHost + 内置插件 + iframe 隔离），按给定的
/// 布局 / 外观 / 壁纸渲染一帧，用 CDP <c>Page.captureScreenshot</c> 存成 PNG。
/// 仅用于设计目检（不写用户设置、不进托盘）。
/// </summary>
internal static class LayoutShotProbe
{
    public static void Run(string[] args, Action<string>? log = null)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var outPath = ArgValue(args, "--layout-shot") ?? Path.Combine(Path.GetTempPath(), "screenmate-layout-shot.png");
        var (cssW, cssH) = ParseCss(args);
        var wallpaper = ArgValue(args, "--wallpaper");
        var layoutFile = ArgValue(args, "--layoutfile");
        // 官方预设（如 --preset official-cockpit）：布局 / 外观 / 皮肤都按预设快照来（参数可单独覆盖）。
        var presetArg = ArgValue(args, "--preset");
        var preset = string.IsNullOrWhiteSpace(presetArg) ? null : OfficialScenes.Find(presetArg, cssW, cssH);
        var opacity = int.TryParse(ArgValue(args, "--opacity"), out var o) ? o : preset?.CardOpacityPercent ?? 70;
        var blur = int.TryParse(ArgValue(args, "--blur"), out var b) ? b : preset?.CardBlurPx ?? 30;
        var border = ArgValue(args, "--border") is { } borderArg ? borderArg != "0" : preset?.CardBorder ?? true;
        var smart = ArgValue(args, "--smart") is { } smartArg ? smartArg != "0" : preset?.CardSmartColor ?? true;
        var skin = ArgValue(args, "--skin") ?? preset?.Skin ?? DashboardSkins.Standard;
        var columns = int.TryParse(ArgValue(args, "--columns"), out var c) ? c : 0;
        var waitMs = int.TryParse(ArgValue(args, "--wait"), out var w) ? w : 7000;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var root = Path.Combine(Path.GetTempPath(), "screenmate-layout-shot");
        if (Directory.Exists(root))
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }

        var paths = new AppPaths(root);
        var logSink = new ShotLog(message =>
        {
            log?.Invoke(message);
            try { File.AppendAllText(outPath + ".log", message + "\n"); } catch { /* ignore */ }
        });
        var bridge = new BridgeDispatcher(logSink);
        var previewSource = new PluginSource($"https://{DashboardHost.BuiltInHost}/plugins", paths.BuiltInPluginsRoot, IsBuiltIn: true);
        var previewDescriptors = new PluginLoader(new PluginSettingsStore(paths.PluginSettingsRoot)).Load(new[] { previewSource });
        var previewPermissions = previewDescriptors.ToDictionary(d => d.Id, d => d.Permissions, StringComparer.OrdinalIgnoreCase);
        bridge.PermissionResolver = id => id is not null && previewPermissions.TryGetValue(id, out var perms)
            ? perms
            : Array.Empty<string>();
        bridge.Register("log", _ => true);
        RegisterPreviewBridge(bridge, app.Dispatcher, logSink);

        var host = new DashboardHost(
            paths,
            () => new PluginLoader(new PluginSettingsStore(paths.PluginSettingsRoot)),
            bridge,
            logSink,
            app.Dispatcher,
            () => new[] { new PluginSource($"https://{DashboardHost.BuiltInHost}/plugins", paths.BuiltInPluginsRoot, IsBuiltIn: true) },
            diagnostics: false);

        // 布局文件：直接写到 web-data（页面自己 fetch）。
        string layoutJson;
        if (layoutFile is not null && File.Exists(layoutFile))
        {
            layoutJson = File.ReadAllText(layoutFile);
        }
        else if (preset is not null)
        {
            layoutJson = JsonSerializer.Serialize(new
            {
                mode = preset.LayoutMode,
                items = preset.Layout.Select(i => new { id = i.PluginId, x = i.X, y = i.Y, w = i.W, h = i.H }),
            }, new JsonSerializerOptions { WriteIndented = true });
        }
        else
        {
            layoutJson = "{\"mode\":\"grid\",\"items\":[]}";
        }

        File.WriteAllText(Path.Combine(paths.WebDataRoot, "layout.json"), layoutJson);

        // 主题文件：复制用户当前主题的强调色，卡片外观 / 皮肤按参数覆盖（读不到就用默认蓝）。
        var themeJson = BuildThemeJson(opacity, blur, border, smart, skin);
        File.WriteAllText(Path.Combine(paths.WebDataRoot, "theme.json"), themeJson);

        // 壁纸：单张图片所在目录交给 WallpaperHost；页面就绪后再推 wallpaperChanged。
        WallpaperHost? wallpaperHost = null;
        if (!string.IsNullOrWhiteSpace(wallpaper) && File.Exists(wallpaper))
        {
            wallpaperHost = new WallpaperHost(host, logSink);
            wallpaperHost.Apply(new WallpaperOptions(wallpaper!, 3600, WallpaperOrder.Sequential, WallpaperFit.Cover));
        }

        var view = new Microsoft.Web.WebView2.Wpf.WebView2();
        var window = new Window
        {
            Title = "ScreenMate layout shot",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Left = 0,
            Top = 0,
            Width = 1280,
            Height = 720,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = view,
        };

        var exitCode = 0;
        window.Loaded += async (_, _) =>
        {
            try
            {
                await host.EnsureReadyAsync(view, columns);
                await Task.Delay(1200);
                var core0 = view.CoreWebView2 ?? throw new InvalidOperationException("WebView2 未就绪");
                // 用 CDP 模拟目标 CSS 视口（与真实副屏一样大，不受本机主屏大小限制）→ 重新导航。
                await core0.CallDevToolsProtocolMethodAsync(
                    "Emulation.setDeviceMetricsOverride",
                    $"{{\"width\":{cssW},\"height\":{cssH},\"deviceScaleFactor\":1,\"mobile\":false}}");
                core0.Navigate($"https://{DashboardHost.BuiltInHost}/index.html?columns={columns}");
                await Task.Delay(1800);
                wallpaperHost?.StartRotation();
                await Task.Delay(waitMs);
                var core = view.CoreWebView2 ?? throw new InvalidOperationException("WebView2 未就绪");
                var meta = await core.ExecuteScriptAsync(
                    "JSON.stringify({iw:innerWidth,ih:innerHeight,cols:getComputedStyle(document.documentElement).getPropertyValue('--columns')," +
                    "grid:document.getElementById('grid')?.getBoundingClientRect().width," +
                    "cards:[...document.querySelectorAll('.plugin')].map(e=>({id:e.dataset.pluginId, r:Math.round(e.getBoundingClientRect().width)+'x'+Math.round(e.getBoundingClientRect().height)}))})");
                logSink.Info($"[layout-shot] meta {meta}");
                var evalScript = ArgValue(args, "--eval");
                if (!string.IsNullOrWhiteSpace(evalScript))
                {
                    logSink.Info($"[layout-shot] eval {await core.ExecuteScriptAsync(evalScript)}");
                }

                var raw = await core.CallDevToolsProtocolMethodAsync(
                    "Page.captureScreenshot",
                    "{\"format\":\"png\",\"captureBeyondViewport\":true}");
                using var doc = JsonDocument.Parse(raw);
                var b64 = doc.RootElement.GetProperty("data").GetString() ?? string.Empty;
                var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
                if (!string.IsNullOrEmpty(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                File.WriteAllBytes(outPath, Convert.FromBase64String(b64));
                logSink.Info($"[layout-shot] saved {outPath} css={cssW}x{cssH}");
            }
            catch (Exception ex)
            {
                logSink.Info($"[layout-shot] failed: {ex}");
                exitCode = 1;
            }
            finally
            {
                host.Dispose();
                wallpaperHost?.Dispose();
                window.Close();
                Environment.Exit(exitCode);
            }
        };

        app.Run(window);
    }

    private static string BuildThemeJson(int opacity, int blur, bool border, bool smart, string skin)
    {
        var fill = CardAppearance.FillCss(opacity);
        var accent = new
        {
            @base = "#0078D4",
            hover = "#006EC3",
            pressed = "#0065B2",
            subtle = "#D1E7F7",
            onAccent = "#000000",
            foreground = "#0078D4",
            foregroundOnGlass = "#479EE0",
        };

        // 如果用户当前有 theme.json，借用它的强调色（贴近真机观感）。
        try
        {
            var userTheme = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ScreenMate", "web-data", "theme.json");
            if (File.Exists(userTheme))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(userTheme));
                if (doc.RootElement.TryGetProperty("accent", out var a))
                {
                    string P(string name) => a.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
                    accent = new
                    {
                        @base = P("base"),
                        hover = P("hover"),
                        pressed = P("pressed"),
                        subtle = P("subtle"),
                        onAccent = P("onAccent"),
                        foreground = P("foreground"),
                        foregroundOnGlass = P("foregroundOnGlass"),
                    };
                }
            }
        }
        catch
        {
            // 借用失败就用默认蓝。
        }

        return JsonSerializer.Serialize(new
        {
            variant = "dark",
            skin = DashboardSkins.Normalize(skin),
            glassBlur = blur > 0,
            card = new { fill, opacity, blur, border, smart },
            accent,
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    private static void RegisterPreviewBridge(BridgeDispatcher bridge, Dispatcher dispatcher, IAppLog log)
    {
        var stats = new SystemStatsProvider(log);
        stats.Warmup();
        var net = new NetProxy();
        var storage = new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.OrdinalIgnoreCase);
        var settings = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);

        bridge.Register("system.info", _ => new
        {
            hostName = Environment.MachineName,
            os = Environment.OSVersion.VersionString,
            dotnet = Environment.Version.ToString(),
            app = "ScreenMate (preview)",
        }, "system-stats");
        bridge.Register("system.stats", _ => stats.GetSnapshot(), "system-stats");

        bridge.Register("secrets.list", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (!string.Equals(pluginId, "token-usage", StringComparison.OrdinalIgnoreCase))
            {
                return Array.Empty<object>();
            }

            return new[]
            {
                new { key = "minimaxKey", label = "MiniMax 订阅 Key", configured = true, updatedAt = DateTimeOffset.UtcNow },
            };
        }, "net");

        bridge.RegisterAsync("net.fetch", async parameters =>
        {
            var url = BridgeParameters.ReadString(parameters, "url") ?? string.Empty;
            var method = BridgeParameters.ReadString(parameters, "method") is { Length: > 0 } m ? m : "GET";
            var timeout = parameters.TryGetProperty("timeoutMs", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.Number
                ? t.GetInt32()
                : NetProxy.DefaultTimeoutMs;
            var response = await net.FetchAsync(new NetFetchRequest(url, method, null, null, timeout));
            log.Info($"[shot net.fetch] {url} → {response.Status} ok={response.Ok} err={response.Error} len={response.Body?.Length}");
            return new
            {
                ok = response.Ok,
                status = response.Status,
                contentType = response.ContentType,
                body = response.Body,
                error = response.Error,
            };
        }, "net");

        bridge.RegisterAsync("net.fetchSecret", parameters =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var payload = new
            {
                base_resp = new { status_code = 0 },
                model_remains = new[]
                {
                    new
                    {
                        model_name = "general",
                        current_interval_remaining_percent = 99,
                        current_weekly_status = 0,
                        current_weekly_remaining_percent = 10,
                        end_time = now + 2 * 3600 * 1000 + 17 * 60 * 1000,
                        weekly_end_time = now + 5 * 24 * 3600 * 1000,
                    },
                },
            };
            var body = JsonSerializer.Serialize(payload);
            log.Info($"[shot net.fetchSecret] {BridgeParameters.ReadString(parameters, "url")} → mock");
            return Task.FromResult<object?>(new
            {
                ok = true,
                status = 200,
                contentType = "application/json",
                body,
                error = (string?)null,
            });
        }, "net");

        bridge.Register("settings.get", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (pluginId is not null && settings.TryGetValue(pluginId, out var values))
            {
                return values;
            }

            return new Dictionary<string, object?>();
        });
        bridge.Register("settings.set", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters);
            if (pluginId is not null
                && parameters.TryGetProperty("values", out var values)
                && values.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                var dict = new Dictionary<string, object?>();
                foreach (var prop in values.EnumerateObject())
                {
                    dict[prop.Name] = prop.Value.Clone();
                }

                settings[pluginId] = dict;
            }

            return true;
        });
        bridge.Register("storage.get", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters) ?? string.Empty;
            var key = BridgeParameters.ReadString(parameters, "key") ?? string.Empty;
            var full = pluginId + "/" + key;
            return new { value = storage.TryGetValue(full, out var v) ? v.Clone() : (System.Text.Json.JsonElement?)null };
        });
        bridge.Register("storage.set", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters) ?? string.Empty;
            var key = BridgeParameters.ReadString(parameters, "key") ?? string.Empty;
            if (parameters.TryGetProperty("value", out var value))
            {
                storage[pluginId + "/" + key] = value.Clone();
            }

            return true;
        });
        bridge.Register("storage.remove", parameters =>
        {
            var pluginId = BridgeParameters.ReadPluginId(parameters) ?? string.Empty;
            var key = BridgeParameters.ReadString(parameters, "key") ?? string.Empty;
            return storage.Remove(pluginId + "/" + key);
        });
        bridge.Register("tray.publish", _ => true, "tray");
        bridge.Register("tray.clear", _ => true, "tray");
    }

    private sealed class ShotLog(Action<string> write) : IAppLog
    {
        public void Info(string message) => write(message);

        public void Warn(string message) => write("WARN " + message);

        public void Error(string message, Exception? exception = null)
            => write("ERROR " + message + (exception is null ? string.Empty : "：" + exception.Message));
    }

    private static string? ArgValue(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static (int W, int H) ParseCss(string[] args)
    {
        var raw = ArgValue(args, "--css") ?? "1920x1080";
        var parts = raw.ToLowerInvariant().Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
        {
            return (Math.Clamp(w, 320, 4096), Math.Clamp(h, 200, 2400));
        }

        return (1920, 1080);
    }
}
