// 插件 iframe 内的 SDK（R8 插件隔离，docs/archive/11-plugin-market.md §6.2）。
//
// 宿主在插件自己的隔离源上（https://p-<label>-<hash>.screenmate.local/__sm/sdk.js）
// 提供本文件；frame.html 先加载它、再加载插件入口脚本。插件看到的对外契约与之前完全一致：
//   ScreenMate.register({ init(ctx), start(), onSettingsChanged, onSizeChanged,
//     onInputModeChanged, onVisibilityChanged, onAppearanceChanged, dispose })
//   ctx = { root, settings, size, plugin, theme, appearance, bridge, storage,
//           setInterval / clearInterval, light }
//
// 与宿主的通信（都是跨源、由宿主按消息来源校验身份，插件无法伪造自己的 pluginId）：
//   - 桥调用：window.chrome.webview.postMessage({ type:"bridge.batch", calls:[...] })
//     → 宿主 CoreWebView2Frame.WebMessageReceived（按 e.Source 的 host 反查 pluginId）
//     → 响应经 frame.PostWebMessageAsJson 回来（e.data 是对象或 JSON 字符串，两种都兼容）。
//   - 页面状态（settings / size / 外观 / 输入模式 / 可见性 / 动画预算）：由父页面（宿主页面）
//     postMessage 进来（event.origin 必须是 https://screenmate.local）。
//   - 光源（ctx.light）与动画状态：postMessage 给父页面（只看 event.source，不信自报 id）。
(function () {
  "use strict";

  var PARENT_ORIGIN = "https://screenmate.local";
  var webview = window.chrome && window.chrome.webview;

  // ---- 宿主桥（协议与页面侧 screenmate.js 一致）---------------------------------

  var pending = new Map(); // id -> { resolve, reject, timer }
  var queue = [];
  var seq = 0;
  var flushScheduled = false;

  function normalize(e) {
    var raw = e && typeof e === "object" && "data" in e ? e.data : e;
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
    var entry = pending.get(msg.id);
    if (!entry) return;
    pending.delete(msg.id);
    clearTimeout(entry.timer);
    if (msg.error) entry.reject(new Error(msg.error));
    else entry.resolve(msg.payload);
  }

  function onHostMessage(e) {
    var msg = normalize(e);
    if (msg.type === "bridge.results" && Array.isArray(msg.results)) {
      msg.results.forEach(settle);
      return;
    }
    if (msg.id && pending.has(msg.id)) {
      settle(msg);
    }
  }

  if (webview) {
    webview.addEventListener("message", onHostMessage);
  }

  function flush() {
    flushScheduled = false;
    if (!queue.length) return;
    var calls = queue.splice(0, queue.length);
    if (!webview) return;
    try {
      webview.postMessage({
        type: "bridge.batch",
        calls: calls.map(function (c) {
          return { id: c.id, method: c.method, params: c.params };
        }),
      });
    } catch (err) {
      calls.forEach(function (c) {
        var entry = pending.get(c.id);
        if (!entry) return;
        pending.delete(c.id);
        clearTimeout(entry.timer);
        entry.reject(new Error("宿主桥不可用"));
      });
    }
  }

  /// 桥调用：不带 pluginId（宿主按消息来源反查真实身份并注入）。
  function call(method, params) {
    return new Promise(function (resolve, reject) {
      if (!webview) {
        reject(new Error("宿主桥不可用（不在 ScreenMate 宿主中运行）"));
        return;
      }

      var id = ++seq + "-" + Math.random().toString(36).slice(2, 8);
      var timer = setTimeout(function () {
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

  // ---- 托管定时器（页面遮挡 / 隐藏时自动暂停，恢复不补跑）-------------------------

  var timers = new Map(); // id -> { fn, ms, next }
  var timerSeq = 0;
  var wake = null;
  var paused = false;
  var pausedByHost = false; // sm.paused（宿主页面被遮挡）；与可见性合并成一个暂停状态
  var pauseStartedAt = 0;

  /// 暂停状态只有一条通道：可见性与宿主暂停合并后走 setPaused——
  /// 不许直改 paused（曾经两条路各改一半，恢复时不重排 wake → 定时器永久死掉，2026-12-16 修）。
  function syncPaused() {
    setPaused(pausedByHost || !state.visible);
  }

  function scheduleWake() {
    if (wake) {
      clearTimeout(wake);
      wake = null;
    }
    if (paused || timers.size === 0) return;

    var soonest = Infinity;
    timers.forEach(function (t) {
      if (t.next < soonest) soonest = t.next;
    });
    if (!isFinite(soonest)) return;
    wake = setTimeout(runDueTimers, Math.max(0, soonest - Date.now()));
  }

  function runDueTimers() {
    wake = null;
    var now = Date.now();
    var snapshot = Array.from(timers.values());
    for (var i = 0; i < snapshot.length; i++) {
      var t = snapshot[i];
      if (t.next <= now) {
        t.next = now + t.ms;
        try {
          // 回调以注册对象为 this 调用（规范 docs/design/42 §4.2）：插件把状态挂在实例上
          // （render(this.ctx, this.el)）；裸调 t.fn() 会让 this 指向定时器记录 →
          // 每拍抛 TypeError 被这里吞掉、卡片停在首帧（2026-12-16 时钟不走的真凶）。
          if (def) t.fn.call(def);
          else t.fn();
        } catch (err) {
          console.error("插件定时器出错", err);
        }
      }
    }
    scheduleWake();
  }

  function addTimer(fn, ms) {
    var id = ++timerSeq;
    var step = Math.max(100, Number(ms) || 0);
    timers.set(id, { fn: fn, ms: step, next: Date.now() + step });
    scheduleWake();
    return id;
  }

  function removeTimer(id) {
    if (timers.delete(id)) {
      scheduleWake();
    }
  }

  function setPaused(value) {
    if (paused === value) return;
    if (value) {
      paused = true;
      pauseStartedAt = Date.now();
      if (wake) {
        clearTimeout(wake);
        wake = null;
      }
      return;
    }

    var delta = Date.now() - pauseStartedAt;
    paused = false;
    timers.forEach(function (t) {
      t.next += delta;
    });
    scheduleWake();
  }

  // ---- 与父页面通信 -------------------------------------------------------------

  function sendParent(msg) {
    try {
      parent.postMessage(Object.assign({ sm: true }, msg), PARENT_ORIGIN);
    } catch (err) {
      // 父页面没了（卸载中）：忽略
    }
  }

  var state = {
    plugin: { id: "", name: "", version: "" },
    settings: {},
    theme: null,
    size: { w: 0, h: 0 },
    appearance: {
      performanceTier: "balanced",
      reducedMotion: false,
      highContrast: false,
      colorScheme: "dark",
      skin: "standard",
    },
    inputMode: "locked",
    visible: true,
  };
  var themeVars = {};
  var appliedThemeVarNames = [];

  /// 皮肤 id 归一化（未知值按标准皮肤；docs/design/48）。
  function normalizeSkin(value) {
    return value === "cockpit" ? "cockpit" : "standard";
  }

  /// 皮肤落到 iframe 根元素（插件样式用 html[data-skin="cockpit"] 作用域化，标准皮肤不受影响）。
  function applySkin(appearance) {
    try {
      if (document.documentElement && document.documentElement.dataset) {
        document.documentElement.dataset.skin = normalizeSkin(appearance && appearance.skin);
      }
    } catch (err) {
      // 极简 DOM 垫片 / 异常环境：忽略
    }
  }

  applySkin(state.appearance);

  var root = document.getElementById("sm-root");
  var scopeEl = root ? root.parentElement : null;
  var def = null;
  var started = false;
  var lastReportedHeight = -1;

  /// 量「自然内容高度」（用于网格模式定卡片高度）：临时关掉撑满（data-fill=0）同步量一次再恢复，不触发绘制。
  function measureNaturalHeight() {
    if (!scopeEl) return 0;
    var el = document.documentElement;
    var prev = el.dataset.fill;
    el.dataset.fill = "0";
    var height = scopeEl.getBoundingClientRect().height;
    el.dataset.fill = prev === undefined ? "1" : prev;
    return Math.ceil(height);
  }

  function reportContentHeight(force) {
    if (!started) return;
    var height = measureNaturalHeight();
    if (height <= 0) return;
    if (!force && height === lastReportedHeight) return;
    lastReportedHeight = height;
    sendParent({ type: "content.height", height: height });
  }

  function applyThemeVars() {
    var el = document.documentElement;
    // 上一轮设过、这一轮没有的变量要清掉（例如关掉智能卡片底色后文字颜色要回到 tokens.css 默认值）。
    appliedThemeVarNames.forEach(function (name) {
      if (!themeVars || !Object.prototype.hasOwnProperty.call(themeVars, name)) {
        if (el.style.removeProperty) el.style.removeProperty(name);
      }
    });
    appliedThemeVarNames = [];
    Object.keys(themeVars || {}).forEach(function (name) {
      var value = themeVars[name];
      if (typeof value === "string" && value) {
        el.style.setProperty(name, value);
        appliedThemeVarNames.push(name);
      } else if (el.style.removeProperty) {
        el.style.removeProperty(name);
      }
    });
  }

  var ctx = {
    root: root,
    settings: state.settings,
    size: state.size,
    plugin: state.plugin,
    theme: state.theme,
    appearance: state.appearance,
    bridge: { call: call },
    storage: {
      get: function (key) {
        return call("storage.get", { key: key }).then(function (res) {
          return res && Object.prototype.hasOwnProperty.call(res, "value") ? res.value : null;
        });
      },
      set: function (key, value) {
        return call("storage.set", { key: key, value: value }).then(function () {
          return true;
        });
      },
      remove: function (key) {
        return call("storage.remove", { key: key });
      },
    },
    setInterval: function (fn, ms) {
      return addTimer(fn, ms);
    },
    clearInterval: function (handle) {
      removeTimer(handle);
    },
    light: {
      set: function (options) {
        sendParent({ type: "light.set", options: options || {} });
      },
      clear: function () {
        sendParent({ type: "light.clear" });
      },
    },
  };

  function invoke(name, arg) {
    if (!def || typeof def[name] !== "function") return;
    try {
      def[name](arg);
    } catch (err) {
      console.error("插件 " + name + " 出错：", err);
    }
  }

  // ---- 动画预算（宿主页面按性能档位下发允许与否）-------------------------------

  var animAllowed = true;
  var reportedAnimating = false;
  var pausedAnims = new Set();

  function scanAnimations() {
    if (typeof document.getAnimations !== "function") return [];
    try {
      return document.getAnimations();
    } catch (err) {
      return [];
    }
  }

  function enforceAnimations(force) {
    var anims = scanAnimations();
    var hasRunning = anims.some(function (a) {
      return a.playState === "running" || a.playState === "pending";
    }) || pausedAnims.size > 0;

    if (hasRunning !== reportedAnimating || force) {
      reportedAnimating = hasRunning;
      sendParent({ type: "anim.state", animating: hasRunning });
    }

    var allowed = animAllowed && state.visible && !paused;
    anims.forEach(function (a) {
      if (allowed) {
        if (pausedAnims.has(a)) {
          pausedAnims.delete(a);
          try {
            a.play();
          } catch (err) {
            // 已失效的动画忽略
          }
        }
      } else if (a.playState === "running" || a.playState === "pending") {
        try {
          a.pause();
          pausedAnims.add(a);
        } catch (err) {
          // 忽略
        }
      }
    });

    pausedAnims.forEach(function (a) {
      if (a.playState === "idle" || !a.effect) pausedAnims.delete(a);
    });
  }

  function animTick() {
    if (!started) {
      setTimeout(animTick, 1500);
      return;
    }
    enforceAnimations(false);
    setTimeout(animTick, 1500);
  }

  // ---- 生命周期 -----------------------------------------------------------------

  function fail(message) {
    sendParent({ type: "error", message: String(message || "未知错误") });
  }

  function startPlugin() {
    if (started) return;
    started = true;
    try {
      if (def.init) def.init(ctx);
      if (def.start) def.start();
    } catch (err) {
      console.error("插件初始化失败", err);
      fail((err && err.message) || err);
      return;
    }

    // start() 之后宿主（父页面）补发当前状态；这里把已知状态先回调一遍。
    if (state.size.w > 0 && state.size.h > 0) invoke("onSizeChanged", state.size);
    invoke("onAppearanceChanged", state.appearance);
    invoke("onInputModeChanged", state.inputMode);
    invoke("onVisibilityChanged", state.visible);
    document.documentElement.dataset.fill = "1";
    reportContentHeight(true);
    sendParent({ type: "ready" });
    enforceAnimations(true);
    startObservers();
  }

  // 内容变化（异步数据填充 / GPU 行增加等）→ 重新上报自然高度（网格模式卡片高度跟着走）。
  function startObservers() {
    if (!scopeEl || typeof MutationObserver !== "function") return;
    var pending = false;
    var schedule = function () {
      if (pending) return;
      pending = true;
      requestAnimationFrame(function () {
        pending = false;
        // 只有内容超出当前 iframe 高度才重量（避免每秒钟给稳定卡片做一次强制回流）。
        if (scopeEl && scopeEl.scrollHeight > scopeEl.clientHeight + 1) {
          reportContentHeight(false);
        }
      });
    };
    try {
      new MutationObserver(schedule).observe(scopeEl, { childList: true, subtree: true, characterData: true });
    } catch (err) {
      // 忽略
    }
    window.addEventListener("resize", schedule);
    setTimeout(function () {
      reportContentHeight(false);
    }, 600);
  }

  window.addEventListener("message", function (event) {
    if (event.source !== window.parent || event.origin !== PARENT_ORIGIN) return;
    var msg = event.data;
    if (!msg || msg.sm !== true) return;

    switch (msg.type) {
      case "sm.state":
        state.plugin = msg.plugin || state.plugin;
        state.settings = msg.settings || {};
        ctx.settings = state.settings;
        state.theme = msg.theme || null;
        ctx.theme = state.theme;
        state.size = msg.size || state.size;
        ctx.size = state.size;
        state.appearance = msg.appearance || state.appearance;
        ctx.appearance = state.appearance;
        applySkin(state.appearance);
        state.inputMode = msg.inputMode === "unlocked" ? "unlocked" : "locked";
        state.visible = msg.visible !== false;
        themeVars = msg.themeVars || {};
        applyThemeVars();
        syncPaused();
        startPlugin();
        break;

      case "sm.settings":
        state.settings = msg.settings || {};
        ctx.settings = state.settings;
        invoke("onSettingsChanged", ctx.settings);
        break;

      case "sm.size":
        if (msg.size) {
          state.size = { w: msg.size.w || 0, h: msg.size.h || 0 };
          ctx.size = state.size;
          invoke("onSizeChanged", state.size);
          // 尺寸变化后内容自然高度可能变了（降级阶梯 / 换行重排），立刻重量重报：
          // 否则宿主拿到的是过期值（旧实现在内容变矮时不报 —— 只在溢出才报 ——
          // 编辑器的内容高度下限会停在上一个变体，拖拽只能拖大不能拖小）。
          reportContentHeight(false);
        }
        break;

      case "sm.appearance":
        if (msg.appearance) {
          state.appearance = msg.appearance;
          ctx.appearance = state.appearance;
          applySkin(state.appearance);
          invoke("onAppearanceChanged", state.appearance);
        }
        break;

      case "sm.themeVars":
        themeVars = msg.themeVars || {};
        applyThemeVars();
        break;

      case "sm.inputMode":
        state.inputMode = msg.mode === "unlocked" ? "unlocked" : "locked";
        invoke("onInputModeChanged", state.inputMode);
        break;

      case "sm.visible":
        state.visible = msg.visible !== false;
        syncPaused();
        invoke("onVisibilityChanged", state.visible);
        enforceAnimations(true);
        break;

      case "sm.paused":
        pausedByHost = !!msg.paused;
        syncPaused();
        enforceAnimations(true);
        break;

      case "sm.animBudget":
        animAllowed = !!msg.allowed;
        enforceAnimations(false);
        break;

      default:
        break;
    }
  });

  window.addEventListener("error", function (event) {
    fail((event && event.message) || "脚本错误");
  });

  window.addEventListener("unhandledrejection", function (event) {
    fail("未处理的 Promise 异常：" + String((event && event.reason) || ""));
  });

  window.ScreenMate = {
    register: function (definition) {
      if (!definition || typeof definition !== "object" || typeof definition.init !== "function") {
        fail("插件必须在 ScreenMate.register({...}) 里提供 init(ctx)");
        return;
      }
      def = definition;
    },
  };

  // 等插件入口脚本执行完（同步 script 在 load 之前都会跑完）再向父页面报到。
  window.addEventListener("load", function () {
    sendParent({ type: "boot", origin: location.origin });
    if (!def) {
      fail("插件没有调用 ScreenMate.register");
    }
  });

  setTimeout(animTick, 1500);

  // 低频兜底：有些内容变化不是 DOM 变动（例如 CSS 状态切换 / 内容变矮）也会改高度。
  setInterval(function () {
    reportContentHeight(false);
  }, 4000);
})();
