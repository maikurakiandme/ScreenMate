// ScreenMate 插件 SDK（契约见 docs/design/02-plugin-api-v1.md，规模化改造见 docs/research/10）。
//
// v2（2026-12-13）：
// - 宿主桥改成**单监听 + Map 关联 + 微任务批量**（旧实现每次 call 都 addEventListener、
//   每条回包每个监听器各自 JSON.parse，在途请求多时是 O(n²)）；
// - 插件脚本由 PluginHost 注入**专属 facade**（不再需要 document.currentScript）。
//
// 提供：事件订阅、bridge.call / bridge.scoped（带 pluginId）。
(function () {
  "use strict";

  const listeners = new Map();
  const webview = window.chrome && window.chrome.webview;
  const pending = new Map(); // id -> { resolve, reject, timer }
  const queue = [];
  let seq = 0;
  let flushScheduled = false;

  // CSP 违规记录（2026-12-04）：index.html 加了 Content-Security-Policy，
  // 万一某条指令拦到了正常资源，诊断模式（--diagnostics）的页面自检会把这里的内容打到日志里。
  window.__smCspViolations = [];
  document.addEventListener("securitypolicyviolation", function (e) {
    if (window.__smCspViolations.length < 50) {
      window.__smCspViolations.push({
        directive: e.violatedDirective,
        blocked: e.blockedURI,
        source: e.sourceFile ? e.sourceFile + ":" + e.lineNumber : "",
        sample: (e.sample || "").slice(0, 120),
      });
    }
  });

  function normalize(e) {
    const raw = e && typeof e === "object" && "data" in e ? e.data : e;
    if (typeof raw === "string") {
      try {
        return JSON.parse(raw);
      } catch (err) {
        return {};
      }
    }
    return raw || {};
  }

  function settle(msg) {
    const entry = pending.get(msg.id);
    if (!entry) return;
    pending.delete(msg.id);
    clearTimeout(entry.timer);
    if (msg.error) entry.reject(new Error(msg.error));
    else entry.resolve(msg.payload);
  }

  function onHostMessage(e) {
    const msg = normalize(e);

    if (msg.type === "bridge.results" && Array.isArray(msg.results)) {
      msg.results.forEach(settle);
      return;
    }

    if (msg.id && pending.has(msg.id)) {
      settle(msg);
      return;
    }

    if (!msg.type) return;
    const fns = listeners.get(msg.type);
    if (!fns) return;
    // 复制一份再遍历：回调里退订不影响本轮派发。
    fns.slice().forEach(function (fn) {
      try {
        fn(msg.payload);
      } catch (err) {
        console.error("事件回调出错：" + msg.type, err);
      }
    });
  }

  if (webview) {
    webview.addEventListener("message", onHostMessage);
  }

  function flush() {
    flushScheduled = false;
    if (!queue.length) return;
    const calls = queue.splice(0, queue.length);
    if (!webview) return;
    try {
      webview.postMessage({
        type: "bridge.batch",
        calls: calls.map(function (c) {
          return { id: c.id, method: c.method, params: c.params };
        }),
      });
    } catch (err) {
      // 宿主已销毁（渲染目标恢复换窗口）：把所有在途调用整体失败，别让 Promise 永远挂着。
      calls.forEach(function (c) {
        const entry = pending.get(c.id);
        if (!entry) return;
        pending.delete(c.id);
        clearTimeout(entry.timer);
        entry.reject(new Error("宿主桥不可用"));
      });
    }
  }

  function call(method, params) {
    return new Promise(function (resolve, reject) {
      if (!webview) {
        reject(new Error("宿主桥不可用（不在 ScreenMate 宿主中运行）"));
        return;
      }

      const id = ++seq + "-" + Math.random().toString(36).slice(2, 8);
      const timer = setTimeout(function () {
        if (pending.delete(id)) {
          reject(new Error("桥调用超时：" + method));
        }
      }, 60000);

      pending.set(id, { resolve: resolve, reject: reject, timer: timer });
      queue.push({ id: id, method: method, params: params || {} });

      if (!flushScheduled) {
        flushScheduled = true;
        Promise.resolve().then(flush);
      }
    });
  }

  function on(type, fn) {
    if (!listeners.has(type)) listeners.set(type, []);
    listeners.get(type).push(fn);
  }

  function off(type, fn) {
    const fns = listeners.get(type);
    if (!fns) return;
    const index = fns.indexOf(fn);
    if (index >= 0) fns.splice(index, 1);
  }

  window.ScreenMate = {
    // 全部已注册插件定义（诊断自检用；插件侧拿到的是 PluginHost 注入的专属 facade）。
    plugins: [],

    on: on,
    off: off,

    bridge: {
      // 宿主桥调用：同一微任务内的多个调用会自动合并成一条 bridge.batch 消息。
      call: call,

      // 按插件身份作用域化的桥：自动带上 pluginId（设置读写等需要知道调用方）。
      scoped: function (pluginId) {
        return {
          call: function (method, params) {
            return call(method, Object.assign({}, params || {}, { pluginId: pluginId }));
          },
        };
      },
    },
  };
})();
