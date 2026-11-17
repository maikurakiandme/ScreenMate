// ScreenMate 插件 SDK（契约见 docs/design/02-plugin-api-v1.md）
// 提供：ScreenMate.register() 生命周期注册、事件订阅、bridge.call() 数据桥。
(function () {
  "use strict";

  const listeners = new Map();
  const webview = window.chrome && window.chrome.webview;

  function normalize(e) {
    const raw = e.data;
    if (typeof raw === "string") {
      try {
        return JSON.parse(raw);
      } catch (err) {
        return {};
      }
    }
    return raw || {};
  }

  if (webview) {
    webview.addEventListener("message", function (e) {
      const msg = normalize(e);
      const fns = listeners.get(msg.type) || [];
      fns.forEach(function (fn) { fn(msg.payload); });
    });
  }

  function call(method, params) {
    return new Promise(function (resolve, reject) {
      if (!webview) {
        reject(new Error("宿主桥不可用（不在 ScreenMate 宿主中运行）"));
        return;
      }
      const id = Math.random().toString(36).slice(2);
      function handler(e) {
        const msg = normalize(e);
        if (msg.id !== id) return;
        webview.removeEventListener("message", handler);
        if (msg.error) reject(new Error(msg.error));
        else resolve(msg.payload);
      }
      webview.addEventListener("message", handler);
      webview.postMessage({ type: "bridge.call", id: id, payload: { method: method, params: params || {} } });
    });
  }

  window.ScreenMate = {
    plugins: [],

    // 插件入口调用：ScreenMate.register({ init, start, ... })
    // 记录来源脚本，宿主据此把定义与插件目录一一对应（避免并发加载时张冠李戴）。
    register: function (definition) {
      definition.__script = document.currentScript;
      this.plugins.push(definition);
    },

    // 宿主 → 插件 事件：settingsChanged / inputModeChanged / visibilityChanged / tick
    on: function (type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },

    bridge: {
      // ctx.bridge.call('system.stats') -> Promise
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
