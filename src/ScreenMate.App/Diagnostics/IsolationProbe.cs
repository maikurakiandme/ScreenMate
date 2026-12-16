using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 插件隔离探针（诊断工具，<c>--isolation-probe [N]</c>，默认 3 个插件；docs/research/11 §十一.1）。
///
/// <para>验证「每插件独立 iframe（独立 origin）+ 宿主按消息来源反推 pluginId」是否成立：</para>
/// <list type="number">
///   <item>能否为每个插件动态映射一个虚拟主机（<c>https://p-&lt;id&gt;.screenmate.local</c>），
///     并且用 <c>WebResourceRequested</c> 在该主机上按路径返回生成的 frame.html（与目录映射共存）；</item>
///   <item>iframe 内 <c>window.chrome.webview.postMessage</c> 是否存在、宿主收到的 <c>e.Source</c>
///     是不是 iframe 的 URL（→ 能反推真实 pluginId）；</item>
///   <item>跨源隔离是否生效：iframe 读不到父页面 DOM 与全局对象、读不到别的插件的 localStorage；</item>
///   <item>宿主 → 插件的推送链路：宿主 <c>PostWebMessageAsJson</c> 到父页面 → 父页面
///     <c>iframe.contentWindow.postMessage</c> 定向转发到各插件（以及宿主广播是否直达 iframe）；</item>
///   <item>规模：N 个插件同时映射的耗时（映射数量上限的初步信号）。</item>
/// </list>
///
/// <para>在单实例互斥体之前分流（见 <see cref="ProbeDispatcher" />），不影响正在跑的实例。
/// 输出行前缀 <c>[isolation-probe]</c>，最后一行是 <c>verdict PASS|FAIL</c>（退出码 1 = FAIL）。</para>
/// </summary>
internal static class IsolationProbe
{
    private const string MainHost = "probe.screenmate.local";
    private const string PluginHostSuffix = ".screenmate.local";

    public static void Run(string[] args, Action<string>? log = null)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var write = log ?? Console.WriteLine;
        var count = ParseCount(args);
        var ids = BuildIds(count);

        var root = Path.Combine(Path.GetTempPath(), "screenmate-isolation-probe");
        if (Directory.Exists(root))
        {
            try { Directory.Delete(root, recursive: true); } catch { /* 临时目录清不掉不影响探针 */ }
        }

        var mainDir = Path.Combine(root, "main");
        Directory.CreateDirectory(mainDir);
        var pluginDirs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            var dir = Path.Combine(root, "plugins", id);
            Directory.CreateDirectory(dir);
            pluginDirs[id] = dir;
            File.WriteAllText(Path.Combine(dir, "plugin.js"), PluginScript.Replace("__ID__", id), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "frame.html"), FrameHtml.Replace("__ID__", id), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "boot.js"), BootScript.Replace("__ID__", id), Encoding.UTF8);
        }

        File.WriteAllText(Path.Combine(mainDir, "index.html"), MainHtml, Encoding.UTF8);
        File.WriteAllText(
            Path.Combine(mainDir, "main.js"),
            MainScript.Replace("__IDS__", JsonSerializer.Serialize(ids)),
            Encoding.UTF8);

        var state = new ProbeState(ids, write);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var view = new Microsoft.Web.WebView2.Wpf.WebView2();
        var window = new Window
        {
            Title = "ScreenMate isolation probe",
            Width = 900,
            Height = 560,
            Left = 0,
            Top = 0,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = view,
        };

        window.Loaded += async (_, _) =>
        {
            try
            {
                await view.EnsureCoreWebView2Async();
                var core = view.CoreWebView2!;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;

                state.Trace("导航准备：建立虚拟主机映射");
                var sw = Stopwatch.StartNew();

                core.SetVirtualHostNameToFolderMapping(MainHost, mainDir, CoreWebView2HostResourceAccessKind.DenyCors);

                state.MappingMs = sw.ElapsedMilliseconds;
                state.Trace($"映射完成：{ids.Count} 个插件主机 / {state.MappingMs}ms");

                // WebResourceRequested：在每个插件主机的 /__sm/frame.html 返回生成的 iframe 文档
                // （与目录映射共存：plugin.js / style.css / assets 仍由目录映射提供）。
                foreach (var id in ids)
                {
                    core.AddWebResourceRequestedFilter(
                        $"https://{PluginHost(id)}/*",
                        CoreWebView2WebResourceContext.All);
                }

                core.WebResourceRequested += (_, e) =>
                {
                    var uri = new Uri(e.Request.Uri);
                    var id = HostToId(uri.Host);
                    string? body = null;
                    var contentType = "text/plain; charset=utf-8";
                    if (uri.AbsolutePath == "/__sm/frame.html")
                    {
                        body = FrameHtml.Replace("__ID__", id);
                        contentType = "text/html; charset=utf-8";
                    }
                    else if (uri.AbsolutePath is "/plugin.js" or "/boot.js")
                    {
                        var file = Path.Combine(root, "plugins", id, uri.AbsolutePath.TrimStart('/'));
                        if (File.Exists(file))
                        {
                            body = File.ReadAllText(file);
                            contentType = "text/javascript; charset=utf-8";
                        }
                    }

                    if (body is null)
                    {
                        state.InterceptedOther.Add(e.Request.Uri);
                        return;
                    }

                    state.Intercepted++;
                    var stream = new MemoryStream(Encoding.UTF8.GetBytes(body));
                    e.Response = core.Environment.CreateWebResourceResponse(
                        stream,
                        200,
                        "OK",
                        $"Content-Type: {contentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                };

                core.WebMessageReceived += (_, e) => state.OnMessage("core", e.Source, e.WebMessageAsJson);
                core.FrameCreated += (_, e) =>
                {
                    var frame = e.Frame;
                    state.Trace($"FrameCreated name={frame.Name} id={frame.FrameId}");
                    frame.NavigationCompleted += (_, args) =>
                    {
                        state.Trace($"FrameNavigationCompleted name={frame.Name} success={args.IsSuccess} err={args.WebErrorStatus}");
                        if (args.IsSuccess)
                        {
                            try
                            {
                                frame.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "host.frame", nonce = "frame-1" }));
                            }
                            catch (Exception ex)
                            {
                                state.Trace($"frame.PostWebMessageAsJson 失败：{ex.Message}");
                            }
                        }
                    };
                    frame.WebMessageReceived += (_, args) =>
                        state.OnMessage("frame:" + frame.Name, args.Source, args.WebMessageAsJson);
                };
                core.WebResourceResponseReceived += (_, e) =>
                {
                    if (e.Request.Uri.Contains("p-", StringComparison.Ordinal))
                    {
                        state.Trace($"响应 {e.Request.Uri} -> {e.Response.StatusCode}");
                    }
                };

                core.NavigationCompleted += async (_, e) =>
                {
                    state.Trace($"主页面导航完成：success={e.IsSuccess} uri={core.Source}");
                    if (!e.IsSuccess)
                    {
                        state.NavigationFailed = true;
                        return;
                    }

                    // 父页面 CSP 检查：读一下 iframe 的 document 应该被拦（SecurityError）。
                    try
                    {
                        var probe = await core.ExecuteScriptAsync(
                            "(function(){try{var f=document.getElementById('frame-'+window.__firstId);return f.contentDocument?'ACCESSIBLE':'null';}catch(e){return 'blocked:'+e.name;}})()");
                        state.Trace($"父页面读 iframe DOM：{probe}");
                    }
                    catch (Exception ex)
                    {
                        state.Trace($"父页面读 iframe DOM 探针异常：{ex.Message}");
                    }

                    await Task.Delay(1200);
                    state.NavigateMs = sw.ElapsedMilliseconds;

                    // 宿主 → 父页面 → iframe 定向转发（实现拟用的推送路径）
                    core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "host.relay", nonce = "relay-1" }));

                    // 宿主直接广播（验证是否直达 iframe——只是信息，不要求）
                    core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "host.direct", nonce = "direct-1" }));
                };

                await Task.Delay(150);
                core.Navigate($"https://{MainHost}/index.html");
            }
            catch (Exception ex)
            {
                state.Fatal = ex.Message;
                state.Trace($"异常：{ex}");
                window.Close();
            }
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var ok = state.Report(write);
            Environment.ExitCode = ok ? 0 : 1;
            window.Close();
            Environment.Exit(Environment.ExitCode);
        };
        timer.Start();

        app.Run(window);
    }

    private static string PluginHost(string id) => $"p-{id}{PluginHostSuffix}";

    private static string HostToId(string host)
    {
        if (host.StartsWith("p-", StringComparison.Ordinal)
            && host.EndsWith(PluginHostSuffix, StringComparison.Ordinal))
        {
            return host[2..^PluginHostSuffix.Length];
        }

        return host;
    }

    private static int ParseCount(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--isolation-probe", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(args[i + 1], out var parsed))
            {
                return Math.Clamp(parsed, 1, 60);
            }
        }

        return 3;
    }

    private static List<string> BuildIds(int count)
    {
        // 第一个故意叫 "a"（localStorage 跨源读测试用）。
        var ids = new List<string> { "a" };
        for (var i = 1; i < count; i++)
        {
            ids.Add(i < 26 ? ((char)('b' + i - 1)).ToString() : $"p{i}");
        }

        return ids;
    }

    private sealed class ProbeState(List<string> ids, Action<string> write)
    {
        private readonly List<(string Source, string SourceHost, JsonElement Payload)> _messages = [];
        private readonly Dictionary<string, List<(string Source, string SourceHost, JsonElement Payload)>> _byId = new(StringComparer.Ordinal);

        public long MappingMs { get; set; }

        public long NavigateMs { get; set; }

        public int Intercepted { get; set; }

        public List<string> InterceptedOther { get; } = [];

        public bool NavigationFailed { get; set; }

        public string? Fatal { get; set; }

        public void Trace(string message) => write($"[isolation-probe] {message}");

        public void OnMessage(string channel, string source, string json)
        {
            string host;
            try
            {
                host = new Uri(source).Host;
            }
            catch
            {
                host = "(unparseable)";
            }

            JsonElement payload;
            try
            {
                using var doc = JsonDocument.Parse(json);
                payload = doc.RootElement.Clone();
            }
            catch
            {
                payload = JsonSerializer.SerializeToElement(new { probe = "unparseable" });
            }

            var probe = GetString(payload, "probe");
            var claimed = GetString(payload, "claimedId");
            var forged = GetString(payload, "forgedId");

            if (probe != "iframe.load")
            {
                Trace($"消息渠道={channel} probe={probe} claimed={claimed} forged={forged} host={host} source={source}"
                    + (probe is "csp" or "frame.error" or "frame.csp" ? $" payload={json}" : string.Empty));
            }

            _messages.Add((source, host, payload));
            if (!string.IsNullOrEmpty(claimed))
            {
                if (!_byId.TryGetValue(claimed, out var list))
                {
                    list = [];
                    _byId[claimed] = list;
                }

                list.Add((source, host, payload));
            }


        }

        public bool Report(Action<string> log)
        {
            var failures = new List<string>();
            log($"[isolation-probe] 汇总：plugins={ids.Count} mappingMs={MappingMs} navMs={NavigateMs} "
                + $"intercepted={Intercepted} 消息总数={_messages.Count}");

            if (Fatal is not null)
            {
                failures.Add($"致命异常：{Fatal}");
            }

            if (NavigationFailed)
            {
                failures.Add("主页面导航失败");
            }

            log($"[isolation-probe] WebResourceRequested 拦截次数={Intercepted} 未处理={InterceptedOther.Count}");
            if (Intercepted < ids.Count * 2)
            {
                failures.Add($"WebResourceRequested 拦截次数 {Intercepted} < {ids.Count * 2}（frame.html + plugin.js）");
            }

            foreach (var id in ids)
            {
                var expectedHost = PluginHost(id);
                _byId.TryGetValue(id, out var messages);
                messages ??= [];

                var hello = messages.FirstOrDefault(m =>
                    GetString(m.Payload, "probe") == "hello" && m.SourceHost == expectedHost);
                if (hello.Payload.ValueKind == JsonValueKind.Undefined)
                {
                    // 区分「没收到」与「chrome.webview 在 iframe 里不存在（走了父页面 relay）」
                    var relayed = messages.FirstOrDefault(m => GetString(m.Payload, "probe") == "hello");
                    if (relayed.Payload.ValueKind != JsonValueKind.Undefined)
                    {
                        failures.Add($"{id}：消息来源不是插件主机（source={relayed.SourceHost}，期望 {expectedHost}）");
                    }
                    else
                    {
                        failures.Add($"{id}：没有收到 hello 消息");
                    }

                    continue;
                }

                if (GetString(hello.Payload, "parentDom") is not { } parentDom || !parentDom.StartsWith("blocked:", StringComparison.Ordinal))
                {
                    failures.Add($"{id}：iframe 能读父页面 DOM（{GetString(hello.Payload, "parentDom")}）");
                }

                var parentScreenMate = GetString(hello.Payload, "parentScreenMate");
                if (parentScreenMate is null
                    || (parentScreenMate != "undefined" && !parentScreenMate.StartsWith("blocked:", StringComparison.Ordinal)))
                {
                    failures.Add($"{id}：iframe 能看到父页面的 ScreenMate（{GetString(hello.Payload, "parentScreenMate")}）");
                }

                if (GetString(hello.Payload, "hostScreenMate") != "undefined" || GetString(hello.Payload, "hostPluginHost") != "undefined")
                {
                    failures.Add($"{id}：iframe 里泄漏了宿主全局对象（{GetString(hello.Payload, "hostScreenMate")}/{GetString(hello.Payload, "hostPluginHost")}）");
                }

                var lsCross = messages
                    .Where(m => GetString(m.Payload, "probe") == "ls.cross")
                    .Select(m => m.Payload)
                    .FirstOrDefault(p => GetString(p, "claimedId") == id);
                if (lsCross.ValueKind != JsonValueKind.Undefined && id != "a")
                {
                    var value = GetString(lsCross, "value");
                    if (!string.IsNullOrEmpty(value) && value != "null")
                    {
                        failures.Add($"{id}：读到了插件 a 的 localStorage（{value}）");
                    }
                }

                var relay = messages.FirstOrDefault(m =>
                    GetString(m.Payload, "probe") == "relay.ack" && GetString(m.Payload, "nonce") == "relay-1");
                if (relay.Payload.ValueKind == JsonValueKind.Undefined)
                {
                    failures.Add($"{id}：没有收到宿主 → 父页面 → iframe 转发的 relay.ack");
                }
                else if (GetString(relay.Payload, "fromOrigin") != $"https://{MainHost}")
                {
                    failures.Add($"{id}：relay 的 fromOrigin 应为父页面，实际 {GetString(relay.Payload, "fromOrigin")}");
                }

                if (!hello.Payload.TryGetProperty("hasWebview", out var hasWebviewEl) || hasWebviewEl.ValueKind != JsonValueKind.True)
                {
                    failures.Add($"{id}：iframe 内没有 chrome.webview");
                }

                var frameAck = messages.FirstOrDefault(m =>
                    GetString(m.Payload, "probe") == "frame.ack" && GetString(m.Payload, "nonce") == "frame-1");
                if (frameAck.Payload.ValueKind == JsonValueKind.Undefined)
                {
                    failures.Add($"{id}：没有收到 CoreWebView2Frame.PostWebMessageAsJson 的 frame.ack");
                }

                var direct = messages.FirstOrDefault(m =>
                    GetString(m.Payload, "probe") == "host.direct" && GetString(m.Payload, "nonce") == "direct-1");
                if (direct.Payload.ValueKind != JsonValueKind.Undefined)
                {
                    log($"[isolation-probe] {id}：宿主 PostWebMessageAsJson 可直达 iframe（source={direct.SourceHost}）");
                }
            }

            if (InterceptedOther.Count > 0)
            {
                log($"[isolation-probe] 注意：有未响应的插件主机请求（404）：{string.Join(", ", InterceptedOther.Take(3))}");
            }

            if (failures.Count == 0)
            {
                log($"[isolation-probe] verdict PASS（{ids.Count} 个插件：独立 origin / Source 归属 / 隔离 / 推送 全部成立）");
                return true;
            }

            foreach (var f in failures)
            {
                log($"[isolation-probe] FAIL：{f}");
            }

            log($"[isolation-probe] verdict FAIL（{failures.Count} 项）");
            return false;
        }

        private static string? GetString(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
    }

    private const string MainHtml = """
<!doctype html>
<html>
<head>
  <meta charset="utf-8" />
  <title>isolation probe</title>
  <meta http-equiv="Content-Security-Policy" content="default-src 'self'; script-src 'self'; frame-src https://*.screenmate.local; style-src 'self' 'unsafe-inline'; connect-src 'self' https://*.screenmate.local" />
</head>
<body>
  <div id="frames"></div>
  <script src="main.js"></script>
</body>
</html>
""";

    private const string MainScript = """
(function () {
  var ids = __IDS__;
  window.__firstId = ids[0];
  var container = document.getElementById('frames');

  // 兜底转发：iframe 里没有 chrome.webview 时，插件把消息带 __sm_relay 交给父页面转投宿 主。
  window.addEventListener('message', function (e) {
    var data = e.data;
    if (!data || data.__sm_relay !== true) return;
    try { window.chrome.webview.postMessage(data.payload); } catch (err) { /* ignore */ }
  });

  // 宿主推送（PostWebMessageAsJson 只到顶层文档）→ 按 iframe origin 定向转发。
  window.chrome.webview.addEventListener('message', function (e) {
    var msg = typeof e.data === 'string' ? JSON.parse(e.data) : e.data;
    if (!msg || msg.type !== 'host.relay') return;
    ids.forEach(function (id) {
      var f = document.getElementById('frame-' + id);
      if (f && f.contentWindow) f.contentWindow.postMessage(msg, 'https://p-' + id + '.screenmate.local');
    });
  });

  window.addEventListener('securitypolicyviolation', function (e) {
    try {
      window.chrome.webview.postMessage({ probe: 'csp', directive: e.violatedDirective, blocked: e.blockedURI });
    } catch (err) { /* ignore */ }
  });

  ids.forEach(function (id) {
    var f = document.createElement('iframe');
    f.id = 'frame-' + id;
    f.name = 'sm-' + id;
    f.onload = function () {
      window.chrome.webview.postMessage({ probe: 'iframe.load', claimedId: id });
    };
    f.onerror = function () {
      window.chrome.webview.postMessage({ probe: 'iframe.error', claimedId: id });
    };
    f.src = 'https://p-' + id + '.screenmate.local/__sm/frame.html';
    f.style.width = '200px';
    f.style.height = '120px';
    container.appendChild(f);
  });

})();
""";

    private const string FrameHtml = """
<!doctype html>
<html>
<head>
  <meta charset="utf-8" />
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'" />
</head>
<body>
  <div id="root" data-plugin="__ID__"></div>
  <script src="/boot.js"></script>
  <script src="/plugin.js"></script>
</body>
</html>
""";

    private const string BootScript = """
(function () {
  var ID = "__ID__";
  function relay(msg) {
    try {
      if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(msg);
      else parent.postMessage({ __sm_relay: true, payload: msg }, '*');
    } catch (err) { /* ignore */ }
  }
  window.onerror = function (message, source, line) {
    relay({ probe: 'frame.error', claimedId: ID, message: String(message), source: String(source), line: line });
  };
  document.addEventListener('securitypolicyviolation', function (e) {
    relay({ probe: 'frame.csp', claimedId: ID, directive: e.violatedDirective, blocked: e.blockedURI });
  });
  window.__booted = true;
  relay({ probe: 'boot', claimedId: ID, hasWebview: !!(window.chrome && window.chrome.webview), origin: location.origin });
})();
""";

    private const string PluginScript = """
(function () {
  var ID = "__ID__";
  var canWebview = !!(window.chrome && window.chrome.webview);
  function send(msg) {
    if (canWebview) { window.chrome.webview.postMessage(msg); return; }
    try { parent.postMessage({ __sm_relay: true, payload: msg }, '*'); } catch (err) { /* ignore */ }
  }

  var report = {
    probe: 'hello',
    claimedId: ID,
    forgedId: 'clock',
    origin: location.origin,
    href: location.href,
    hasWebview: canWebview,
    hostScreenMate: typeof window.ScreenMate,
    hostPluginHost: typeof window.PluginHost
  };
  try { report.parentDom = parent.document ? 'ACCESSIBLE' : 'null'; } catch (e) { report.parentDom = 'blocked:' + e.name; }
  try { report.parentScreenMate = typeof parent.ScreenMate; } catch (e) { report.parentScreenMate = 'blocked:' + e.name; }
  try { localStorage.setItem('sm-probe-' + ID, ID); report.lsWrite = 'ok'; } catch (e) { report.lsWrite = 'blocked:' + e.name; }
  try { report.lsReadA = ID === 'a' ? 'self' : localStorage.getItem('sm-probe-a'); } catch (e) { report.lsReadA = 'blocked:' + e.name; }
  send(report);

  setTimeout(function () {
    var v;
    try { v = localStorage.getItem('sm-probe-a'); } catch (e) { v = 'blocked:' + e.name; }
    send({ probe: 'ls.cross', claimedId: ID, value: v });
  }, 1200);

  if (canWebview) {
    window.chrome.webview.addEventListener('message', function (e) {
      var msg = typeof e.data === 'string' ? JSON.parse(e.data) : e.data;
      if (msg && msg.type === 'host.direct') send({ probe: 'host.direct', claimedId: ID, nonce: msg.nonce });
      if (msg && msg.type === 'host.frame') send({ probe: 'frame.ack', claimedId: ID, nonce: msg.nonce });
    });
  }

  window.addEventListener('message', function (e) {
    var msg = e.data;
    if (msg && msg.type === 'host.relay') {
      send({ probe: 'relay.ack', claimedId: ID, nonce: msg.nonce, fromOrigin: e.origin });
    }
  });
})();
""";
}
