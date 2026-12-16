namespace ScreenMate.App.Diagnostics;

/// <summary>插件隔离探针用到的内嵌页面 / 脚本模板（从 <see cref="IsolationProbe" /> 拆出，避免单文件超 App 层行数预算）。</summary>
internal static class IsolationProbeScripts
{
    internal const string MainHtml = """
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

    internal const string MainScript = """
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

    internal const string FrameHtml = """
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

    internal const string BootScript = """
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

    internal const string PluginScript = """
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
