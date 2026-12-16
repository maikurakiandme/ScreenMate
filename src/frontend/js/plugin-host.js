// 插件宿主（SDK v2 运行时，docs/research/10-scale-to-100-plugins.md）：
// - 每张卡片一个 Shadow DOM（插件样式只进自己的 shadow root，100 个插件不再抢全局命名空间）；
// - 插件脚本包一层后经 blob URL 执行（顶层声明隔离、不需要 document.currentScript、不用 unsafe-eval）；
// - 托管定时器 ctx.setInterval（全页一个调度器，可统一暂停/恢复）；
// - ResizeObserver 推 ctx.size 与 def.onSizeChanged；
// - 增量 mount / unmount / update / sync（宿主推 pluginsChanged 后只改差异，不整页重载）。
(function () {
  "use strict";

  const BASE_CSS = [
    ":host { display: flex; flex-direction: column; min-height: 0; }",
    ".sm-scope { flex: 1 1 auto; min-height: 0; display: flex; flex-direction: column; container-type: inline-size; }",
    ".sm-content { flex: 1 1 auto; min-height: 0; display: flex; flex-direction: column; }",
    ".sm-content > * { flex: 1 1 auto; min-height: 0; min-width: 0; }",
    ".plugin-state { display: flex; align-items: center; justify-content: center; gap: var(--space-8);",
    "  height: 100%; color: var(--text-secondary); font-size: var(--font-size-caption); text-align: center; }",
    ".plugin-state.error { color: var(--danger); }",
  ].join("\n");

  let baseSheet = null;
  function baseStyleSheet() {
    if (!baseSheet) {
      baseSheet = new CSSStyleSheet();
      baseSheet.replaceSync(BASE_CSS);
    }
    return baseSheet;
  }

  const entries = new Map(); // pluginId -> entry
  let cards = new Map(); // pluginId -> card element（configure 时换成 dashboard 共享的那个 Map）
  let api = null; // { grid, cards, onCardAdded, onCardRemoved }

  // 宿主状态快照（插座 → 插件）：新挂载的插件在 start 之后立刻收到这些状态，
  // 不依赖「事件恰好发生在挂载之后」（规范 docs/design/42）。
  let inputMode = "locked";
  let visible = true;
  let appearance = {
    performanceTier: "balanced",
    reducedMotion: false,
    highContrast: false,
    colorScheme: "dark",
  };

  /// 调用插件的可选生命周期回调：单个插件抛错不拖垮其它插件 / 宿主。
  function invoke(entry, name, arg) {
    const fn = entry.def && entry.def[name];
    if (typeof fn !== "function") return;
    try {
      fn.call(entry.def, arg);
    } catch (err) {
      console.error("插件 " + name + " 出错：" + entry.id, err);
    }
  }

  // ---- 托管定时器（单调度器）-------------------------------------------------

  const timers = new Map(); // id -> { fn, ms, next, owner }
  let timerSeq = 0;
  let wake = null;
  let paused = false;
  let pauseStartedAt = 0;

  function scheduleWake() {
    if (wake) {
      clearTimeout(wake);
      wake = null;
    }
    if (paused || timers.size === 0) return;

    let soonest = Infinity;
    timers.forEach(function (t) {
      if (t.next < soonest) soonest = t.next;
    });
    if (!isFinite(soonest)) return;
    wake = setTimeout(runDueTimers, Math.max(0, soonest - Date.now()));
  }

  function runDueTimers() {
    wake = null;
    const now = Date.now();
    const snapshot = Array.from(timers.values());
    for (let i = 0; i < snapshot.length; i++) {
      const t = snapshot[i];
      if (t.next <= now) {
        // 跳过错过的节拍（恢复后不补跑一串）；下一次从当前时间重新对齐。
        t.next = now + t.ms;
        try {
          t.fn();
        } catch (err) {
          console.error("插件定时器出错", err);
        }
      }
    }
    scheduleWake();
  }

  function addTimer(fn, ms, owner) {
    const id = ++timerSeq;
    const step = Math.max(100, Number(ms) || 0);
    timers.set(id, { fn: fn, ms: step, next: Date.now() + step, owner: owner });
    scheduleWake();
    return id;
  }

  function removeTimer(id) {
    if (timers.delete(id)) {
      scheduleWake();
    }
  }

  /// 暂停全部托管定时器（页面被遮挡 / 不显示时）；恢复时把到期时间整体后移，不补跑。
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

    const delta = Date.now() - pauseStartedAt;
    paused = false;
    timers.forEach(function (t) {
      t.next += delta;
    });
    scheduleWake();
  }

  // ---- 尺寸观测（rAF 合并）-----------------------------------------------------

  const resized = new Set();
  let resizeScheduled = false;

  function queueSizeCheck(entry) {
    resized.add(entry);
    if (resizeScheduled) return;
    resizeScheduled = true;
    requestAnimationFrame(flushSizes);
  }

  function flushSizes() {
    resizeScheduled = false;
    const batch = Array.from(resized);
    resized.clear();
    batch.forEach(function (entry) {
      if (!entry.el.isConnected) return;
      const rect = entry.el.getBoundingClientRect();
      const width = Math.round(rect.width);
      const height = Math.round(rect.height);
      if (width <= 0 || height <= 0) return;
      if (entry.size.w === width && entry.size.h === height) return;
      entry.size.w = width;
      entry.size.h = height;
      if (entry.def && entry.def.onSizeChanged) {
        try {
          entry.def.onSizeChanged({ w: width, h: height });
        } catch (err) {
          console.error("插件 onSizeChanged 出错：" + entry.id, err);
        }
      }
    });
  }

  // ---- 加载 --------------------------------------------------------------------

  function fetchText(url) {
    return fetch(url).then(function (response) {
      if (!response.ok) throw new Error("HTTP " + response.status + "：" + url);
      return response.text();
    });
  }

  function showError(entry, message) {
    const node = document.createElement("div");
    node.className = "plugin-state error";
    node.setAttribute("role", "status");
    node.textContent = message;
    entry.content.appendChild(node);
  }

  /// 在隔离作用域里执行插件脚本：源码包一层 IIFE 交给 blob URL 的 <script>，
  /// 插件只能看到注入的 ScreenMate facade；顶层声明不会泄漏到页面全局。
  function runPluginScript(meta, source) {
    return new Promise(function (resolve, reject) {
      let registered = null;
      let failure = null;

      const facade = {
        plugins: window.ScreenMate.plugins,
        register: function (definition) {
          registered = definition;
          window.ScreenMate.plugins.push(definition);
        },
      };

      window.__smActiveRegistrar = {
        facade: facade,
        fail: function (err) {
          failure = err;
        },
      };

      const wrapped = "(function(ScreenMate){\"use strict\";\ntry {\n"
        + source
        + "\n} catch (__smErr) { if (window.__smActiveRegistrar) window.__smActiveRegistrar.fail(__smErr); }\n"
        + "})(window.__smActiveRegistrar.facade);\n//# sourceURL=" + meta.entry;
      const url = URL.createObjectURL(new Blob([wrapped], { type: "text/javascript" }));
      const script = document.createElement("script");
      script.src = url;
      script.async = true;

      function cleanup() {
        URL.revokeObjectURL(url);
        if (script.parentNode) script.parentNode.removeChild(script);
        window.__smActiveRegistrar = null;
      }

      script.onload = function () {
        cleanup();
        if (failure) reject(failure);
        else if (!registered) reject(new Error("插件没有调用 ScreenMate.register"));
        else if (typeof registered !== "object" || typeof registered.init !== "function") {
          reject(new Error("插件必须在 ScreenMate.register({...}) 里提供 init(ctx)"));
        } else resolve(registered);
      };
      script.onerror = function () {
        cleanup();
        reject(new Error("脚本加载失败：" + meta.entry));
      };

      document.head.appendChild(script);
    });
  }

  function createCard(meta) {
    const card = document.createElement("section");
    card.className = "plugin";
    card.id = "plugin-" + meta.id;
    card.setAttribute("role", "group");
    card.setAttribute("aria-label", meta.name || meta.id);
    card.style.gridColumn = "span " + Math.min((meta.size && meta.size.w) || 2, 4);

    // 卡片头由宿主渲染（图标 + 标题）：插件只填内容，不自己画外壳（docs/design/40 §7）。
    const head = document.createElement("header");
    head.className = "plugin-head";
    const icon = document.createElement("span");
    icon.className = "plugin-icon";
    icon.textContent = meta.iconGlyph || meta.icon || (meta.name || meta.id || "?").slice(0, 1);
    icon.setAttribute("aria-hidden", "true");
    const title = document.createElement("span");
    title.className = "plugin-title";
    title.textContent = meta.name || meta.id;
    head.appendChild(icon);
    head.appendChild(title);

    const body = document.createElement("div");
    body.className = "plugin-body";

    card.appendChild(head);
    card.appendChild(body);
    return { card: card, body: body };
  }

  function createCtx(entry) {
    const scoped = window.ScreenMate.bridge.scoped(entry.id);
    const ctx = {
      // 插件身份（只读信息；真正的作用域由宿主按桥调用里的 pluginId 决定）。
      plugin: {
        id: entry.id,
        name: entry.meta.name || entry.id,
        version: entry.meta.version || "",
      },
      root: entry.content,
      settings: entry.meta.settings || {},
      size: entry.size,
      bridge: scoped,
      theme: entry.meta.theme || null,
      appearance: appearance,

      // 宿主私有键值存储（JSON 值；按插件分文件，取代共享的 localStorage，规范 docs/design/42）。
      storage: {
        get: function (key) {
          return scoped.call("storage.get", { key: key }).then(function (res) {
            return res && Object.prototype.hasOwnProperty.call(res, "value") ? res.value : null;
          });
        },
        set: function (key, value) {
          return scoped.call("storage.set", { key: key, value: value }).then(function () {
            return true;
          });
        },
        remove: function (key) {
          return scoped.call("storage.remove", { key: key });
        },
      },

      // 托管定时器：宿主统一调度，页面隐藏时自动暂停、恢复后不补跑。
      setInterval: function (fn, ms) {
        const handle = addTimer(fn, ms, entry.id);
        entry.timers.add(handle);
        return handle;
      },
      clearInterval: function (handle) {
        entry.timers.delete(handle);
        removeTimer(handle);
      },

      // 氛围光（docs/research/10 §4）：插件只注册自己的光源，不能碰别的卡片。
      light: {
        set: function (options) {
          if (window.ScreenEffects) window.ScreenEffects.lightSet(entry.id, entry.el, options || {});
        },
        clear: function () {
          if (window.ScreenEffects) window.ScreenEffects.lightClear(entry.id);
        },
      },
    };
    return ctx;
  }

  /// 量一下卡片当前像素尺寸（卡片已进 DOM，脚本加载后量才是准的）。
  function measure(entry) {
    const rect = entry.el.getBoundingClientRect();
    const width = Math.round(rect.width);
    const height = Math.round(rect.height);
    if (width > 0 && height > 0) {
      entry.size.w = width;
      entry.size.h = height;
    }
  }

  /// start() 之后把宿主当前状态补发给插件（尺寸 / 输入模式 / 可见性 / 外观）。
  function deliverState(entry) {
    entry.ctx.appearance = appearance;
    if (entry.size.w > 0 && entry.size.h > 0) {
      invoke(entry, "onSizeChanged", { w: entry.size.w, h: entry.size.h });
    }
    invoke(entry, "onAppearanceChanged", appearance);
    invoke(entry, "onInputModeChanged", inputMode);
    invoke(entry, "onVisibilityChanged", visible);
  }

  async function mount(meta) {
    if (entries.has(meta.id)) {
      unmount(meta.id);
    }

    const parts = createCard(meta);
    const card = parts.card;
    const body = parts.body;

    const shadow = body.attachShadow({ mode: "open" });
    const scope = document.createElement("div");
    scope.className = "sm-scope";
    const content = document.createElement("div");
    content.className = "sm-content";
    scope.appendChild(content);
    shadow.appendChild(scope);

    const rect = card.getBoundingClientRect();
    const entry = {
      id: meta.id,
      meta: meta,
      el: card,
      body: body,
      shadow: shadow,
      content: content,
      def: null,
      ctx: null,
      timers: new Set(),
      size: { w: Math.round(rect.width), h: Math.round(rect.height) },
    };
    entry.ctx = createCtx(entry);

    api.grid.appendChild(card);
    entries.set(meta.id, entry);
    cards.set(meta.id, card);
    if (api.onCardAdded) api.onCardAdded(card, meta.id);

    // 样式：设计 token 用 CSS 自定义属性从宿主继承（穿透 shadow 边界）。
    const sheets = [baseStyleSheet()];
    if (meta.style) {
      try {
        const css = await fetchText(meta.style);
        const sheet = new CSSStyleSheet();
        sheet.replaceSync(css);
        sheets.push(sheet);
      } catch (err) {
        console.warn("插件样式加载失败：" + meta.id, err);
      }
    }
    shadow.adoptedStyleSheets = sheets;

    // 脚本：失败只影响这一张卡，不拖垮其它插件。
    try {
      const source = await fetchText(meta.entry);
      const def = await runPluginScript(meta, source);
      if (!entries.has(meta.id)) return entry; // 加载期间被卸载
      entry.def = def;
      measure(entry);
      if (def.init) def.init(entry.ctx);
      if (def.start) def.start();
      deliverState(entry);
    } catch (err) {
      // 初始化失败：清掉 init 里可能已经挂上的托管定时器（否则残留回调继续跑）。
      entry.timers.forEach(function (handle) {
        removeTimer(handle);
      });
      entry.timers.clear();
      console.error("插件加载失败：" + meta.id, err);
      window.__smPluginErrors = window.__smPluginErrors || [];
      window.__smPluginErrors.push(meta.id + "：" + String((err && err.message) || err));
      showError(entry, "插件加载失败：" + meta.id);
    }

    const observer = new ResizeObserver(function () {
      queueSizeCheck(entry);
    });
    observer.observe(card);
    entry.observer = observer;

    return entry;
  }

  function unmount(id) {
    const entry = entries.get(id);
    if (!entry) return;

    entries.delete(id);
    cards.delete(id);

    entry.timers.forEach(function (handle) {
      removeTimer(handle);
    });
    entry.timers.clear();

    if (entry.observer) {
      entry.observer.disconnect();
      entry.observer = null;
    }

    if (entry.def && entry.def.dispose) {
      try {
        entry.def.dispose();
      } catch (err) {
        console.error("插件 dispose 出错：" + id, err);
      }
    }

    if (window.ScreenEffects) window.ScreenEffects.lightClear(id);
    if (entry.el.parentNode) entry.el.parentNode.removeChild(entry.el);
    resized.delete(entry);
    if (api.onCardRemoved) api.onCardRemoved(id);
  }

  function update(meta) {
    const entry = entries.get(meta.id);
    if (!entry) return false;

    // 入口或版本变了 → 重挂（拿不到热替换的语义，重建最稳）。
    if (entry.meta.version !== meta.version || entry.meta.entry !== meta.entry) {
      unmount(meta.id);
      return false;
    }

    const before = JSON.stringify(entry.meta.settings || {});
    const after = JSON.stringify(meta.settings || {});
    entry.meta = meta;
    entry.el.style.gridColumn = "span " + Math.min((meta.size && meta.size.w) || 2, 4);
    entry.el.setAttribute("aria-label", meta.name || meta.id);
    entry.ctx.theme = meta.theme || null;

    const head = entry.el.querySelector(".plugin-head");
    if (head) {
      const icon = head.querySelector(".plugin-icon");
      const title = head.querySelector(".plugin-title");
      if (icon) icon.textContent = meta.iconGlyph || meta.icon || (meta.name || meta.id || "?").slice(0, 1);
      if (title) title.textContent = meta.name || meta.id;
    }

    if (before !== after) {
      entry.ctx.settings = meta.settings || {};
      invoke(entry, "onSettingsChanged", entry.ctx.settings);
    }

    return true;
  }

  /// 页面热更新某个插件的设置（来自宿主 settingsChanged 事件）。
  function updateSettings(id, settings) {
    const entry = entries.get(id);
    if (!entry) return;
    entry.meta.settings = settings || {};
    entry.ctx.settings = entry.meta.settings;
    invoke(entry, "onSettingsChanged", entry.ctx.settings);
  }

  // ---- 宿主状态推送（输入模式 / 可见性 / 外观）---------------------------------

  function setInputMode(mode) {
    const next = mode === "unlocked" ? "unlocked" : "locked";
    if (next === inputMode) return;
    inputMode = next;
    entries.forEach(function (entry) {
      invoke(entry, "onInputModeChanged", inputMode);
    });
  }

  function setVisible(value) {
    const next = !!value;
    if (next === visible) return;
    visible = next;
    entries.forEach(function (entry) {
      invoke(entry, "onVisibilityChanged", visible);
    });
  }

  /// 外观快照（性能档位 / 减少动效 / 高对比度 / 配色）：只推变化了的字段合并结果。
  function setAppearance(patch) {
    if (!patch) return;
    appearance = Object.assign({}, appearance, patch);
    entries.forEach(function (entry) {
      entry.ctx.appearance = appearance;
      invoke(entry, "onAppearanceChanged", appearance);
    });
  }

  /// 与宿主清单同步：缺的挂上、多的卸掉、有的更新、顺序对齐。串行挂载（隔离作用域需要顺序）。
  /// 多次 sync 串行排队：插件变更事件密集时不会交叉执行（避免覆盖脚本加载用的全局 registrar）。
  let syncChain = Promise.resolve();

  function sync(manifest) {
    syncChain = syncChain.then(function () {
      return syncOnce(manifest);
    }).catch(function (err) {
      console.error("插件同步失败", err);
      return entries.size;
    });
    return syncChain;
  }

  async function syncOnce(manifest) {
    const wanted = new Map();
    (manifest || []).forEach(function (meta) {
      if (meta && meta.id) wanted.set(meta.id, meta);
    });

    Array.from(entries.keys()).forEach(function (id) {
      if (!wanted.has(id)) unmount(id);
    });

    for (let i = 0; i < (manifest || []).length; i++) {
      const meta = manifest[i];
      if (!meta || !meta.id) continue;
      if (entries.has(meta.id)) {
        if (!update(meta)) {
          await mount(meta);
        }
      } else {
        await mount(meta);
      }
    }

    // DOM 顺序对齐清单顺序（网格模式按清单顺序排卡片；自由布局下位置由 layout 决定）。
    (manifest || []).forEach(function (meta) {
      const el = cards.get(meta.id);
      if (el && el.parentNode === api.grid) {
        api.grid.appendChild(el);
      }
    });

    return entries.size;
  }

  window.PluginHost = {
    configure: function (options) {
      api = options || {};
      if (api.cards) cards = api.cards;
      window.PluginHost.cards = cards;
    },
    cards: cards,
    mount: mount,
    unmount: unmount,
    sync: sync,
    updateSettings: updateSettings,
    setPaused: setPaused,
    setInputMode: setInputMode,
    setVisible: setVisible,
    setAppearance: setAppearance,
    count: function () {
      return entries.size;
    },
    instances: function () {
      return Array.from(entries.values())
        .filter(function (entry) {
          return !!entry.def;
        })
        .map(function (entry) {
          return { id: entry.id, def: entry.def, ctx: entry.ctx, el: entry.el };
        });
    },
  };
})();
