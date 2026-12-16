// 插件宿主（R8 隔离版，docs/research/11 §6.2）：
// - 每张卡片的内容区是一个**独立源的 iframe**（https://p-<label>-<hash>.screenmate.local/__sm/frame.html）
//   → 插件脚本在独立 origin 里运行，读不到宿主页面 DOM / 全局对象 / 别的插件存储；
// - 页面（本文件）只做：建卡片外壳、摆 iframe、把宿主状态（尺寸 / 设置 / 输入模式 / 可见性 /
//   外观 / 动画预算）中继给 iframe、把 iframe 上报的 ready / error / 光源 / 动画状态转给页面其余模块；
// - 桥调用（ctx.bridge）由 iframe 直接发给宿主（CoreWebView2Frame.WebMessageReceived），
//   宿主按消息来源 host 反查真实 pluginId —— 本文件不参与身份判定；
// - 增量 mount / unmount / update / sync（宿主推 pluginsChanged 后只改差异，不整页重载）。
(function () {
  "use strict";

  const BASE_APPEARANCE = {
    performanceTier: "balanced",
    reducedMotion: false,
    highContrast: false,
    colorScheme: "dark",
  };

  const entries = new Map(); // pluginId -> entry
  const frameWindows = new Map(); // iframe.contentWindow -> entry（校验消息来源用）
  let cards = new Map(); // pluginId -> card element（configure 时换成 dashboard 共享的那个 Map）
  let api = null;

  let inputMode = "locked";
  let visible = true;
  let pausedByHost = false;
  let appearance = Object.assign({}, BASE_APPEARANCE);
  let themeVars = {};
  let layoutMode = "grid"; // "grid"（卡片高度跟内容自然高度）| "free"（布局给定高度，iframe 撑满）

  const LOAD_TIMEOUT_MS = 15000;

  function sendToFrame(entry, type, payload) {
    const frame = entry.frame;
    if (!frame || !frame.contentWindow) return;
    try {
      const msg = Object.assign({ sm: true, type: type }, payload || {});
      frame.contentWindow.postMessage(msg, entry.origin);
    } catch (err) {
      // iframe 已销毁（卸载 / 重挂中）：忽略
    }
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

  function showState(entry, text, isError) {
    if (!entry.stateEl) {
      const node = document.createElement("div");
      node.className = "plugin-state";
      node.setAttribute("role", "status");
      entry.body.appendChild(node);
      entry.stateEl = node;
    }
    entry.stateEl.className = "plugin-state" + (isError ? " error" : "");
    entry.stateEl.textContent = text;
  }

  function clearState(entry) {
    if (entry.stateEl) {
      if (entry.stateEl.parentNode) entry.stateEl.parentNode.removeChild(entry.stateEl);
      entry.stateEl = null;
    }
  }

  function applyFrameHeight(entry) {
    if (!entry.frame) return;
    if (layoutMode === "grid" && entry.contentHeight > 0) {
      entry.frame.style.height = entry.contentHeight + "px";
    } else {
      entry.frame.style.height = "";
    }
  }

  function sendState(entry) {
    sendToFrame(entry, "sm.state", {
      plugin: { id: entry.id, name: entry.meta.name || entry.id, version: entry.meta.version || "" },
      settings: entry.meta.settings || {},
      theme: entry.meta.theme || null,
      size: entry.size,
      appearance: appearance,
      inputMode: inputMode,
      visible: visible,
      themeVars: themeVars,
    });
  }

  function postSize(entry) {
    if (entry.size.w <= 0 || entry.size.h <= 0) return;
    sendToFrame(entry, "sm.size", { size: { w: entry.size.w, h: entry.size.h } });
  }

  function sizeOf(el) {
    const rect = el.getBoundingClientRect();
    return { w: Math.round(rect.width), h: Math.round(rect.height) };
  }

  function queueSizeCheck(entry) {
    const size = sizeOf(entry.body);
    if (size.w <= 0 || size.h <= 0) return;
    if (entry.size.w === size.w && entry.size.h === size.h) return;
    entry.size = size;
    if (entry.state === "ready") postSize(entry);
  }

  // ---- 从 iframe 收到的消息（事件来源 = 该插件的孤立源 iframe）-----------------------

  function entryForSource(source) {
    if (!source) return null;
    return frameWindows.get(source) || null;
  }

  window.addEventListener("message", function (event) {
    const data = event.data;
    if (!data || data.sm !== true) return;

    const entry = entryForSource(event.source);
    if (!entry) return;

    // 只认这个 iframe 的隔离源（防 navigate 后被别的源冒名）。
    if (event.origin !== entry.origin) return;

    switch (data.type) {
      case "boot":
        sendState(entry);
        break;

      case "ready":
        entry.state = "ready";
        clearState(entry);
        clearTimeout(entry.loadTimer);
        queueSizeCheck(entry);
        break;

      case "error":
        entry.state = "error";
        clearTimeout(entry.loadTimer);
        window.__smPluginErrors = window.__smPluginErrors || [];
        window.__smPluginErrors.push(entry.id + "：" + String(data.message || "未知错误"));
        console.error("插件加载失败：" + entry.id, data.message);
        showState(entry, "插件加载失败：" + entry.id, true);
        break;

      case "light.set":
        if (window.ScreenEffects) {
          window.ScreenEffects.lightSet(entry.id, entry.el, data.options || {});
        }
        break;

      case "light.clear":
        if (window.ScreenEffects) window.ScreenEffects.lightClear(entry.id);
        break;

      case "content.height":
        entry.contentHeight = Math.max(0, Math.round(Number(data.height) || 0));
        applyFrameHeight(entry);
        break;

      case "anim.state":
        entry.animating = !!data.animating;
        if (entry.animating && !entry.animAllowed) {
          sendToFrame(entry, "sm.animBudget", { allowed: false });
        }
        break;

      default:
        break;
    }
  });

  // ---- 挂载 / 卸载 / 更新 ---------------------------------------------------------

  function mount(meta) {
    if (entries.has(meta.id)) {
      unmount(meta.id);
    }

    const parts = createCard(meta);
    const card = parts.card;
    const body = parts.body;

    const entry = {
      id: meta.id,
      meta: meta,
      el: card,
      body: body,
      frame: null,
      origin: meta.host ? "https://" + meta.host : "",
      state: "loading",
      stateEl: null,
      contentHeight: 0,
      size: { w: 0, h: 0 },
      animating: false,
      animAllowed: true,
      sentAnimAllowed: true,
      loadTimer: null,
      observer: null,
    };

    api.grid.appendChild(card);
    entries.set(meta.id, entry);
    cards.set(meta.id, card);
    if (api.onCardAdded) api.onCardAdded(card, meta.id);

    if (!entry.origin) {
      entry.state = "error";
      showState(entry, "插件加载失败：" + meta.id, true);
      return entry;
    }

    showState(entry, "加载中…", false);

    const frame = document.createElement("iframe");
    frame.className = "plugin-frame";
    frame.setAttribute("title", meta.name || meta.id);
    frame.setAttribute("frameborder", "0");
    frame.name = "sm-" + meta.id;
    frame.src = entry.origin + "/__sm/frame.html";
    body.appendChild(frame);
    entry.frame = frame;
    if (frame.contentWindow) {
      frameWindows.set(frame.contentWindow, entry);
    }

    entry.loadTimer = setTimeout(function () {
      if (entries.get(meta.id) !== entry) return;
      if (entry.state === "loading") {
        entry.state = "error";
        window.__smPluginErrors = window.__smPluginErrors || [];
        window.__smPluginErrors.push(meta.id + "：加载超时");
        showState(entry, "插件加载超时：" + meta.id, true);
      }
    }, LOAD_TIMEOUT_MS);

    const observer = new ResizeObserver(function () {
      queueSizeCheck(entry);
    });
    observer.observe(body);
    entry.observer = observer;

    return entry;
  }

  function unmount(id) {
    const entry = entries.get(id);
    if (!entry) return;

    entries.delete(id);
    cards.delete(id);
    if (entry.loadTimer) clearTimeout(entry.loadTimer);
    if (entry.observer) {
      entry.observer.disconnect();
      entry.observer = null;
    }
    if (entry.frame && entry.frame.contentWindow) {
      frameWindows.delete(entry.frame.contentWindow);
    }

    if (window.ScreenEffects) window.ScreenEffects.lightClear(id);
    if (entry.el.parentNode) entry.el.parentNode.removeChild(entry.el);
    if (api && api.onCardRemoved) api.onCardRemoved(id);
  }

  function update(meta) {
    const entry = entries.get(meta.id);
    if (!entry) return false;

    // 入口 / 样式 / 主机 / 版本变了 → 重挂（iframe 重载最稳）。
    if (
      entry.meta.version !== meta.version ||
      entry.meta.entry !== meta.entry ||
      entry.meta.style !== meta.style ||
      entry.meta.host !== meta.host
    ) {
      unmount(meta.id);
      return false;
    }

    const before = JSON.stringify(entry.meta.settings || {});
    const after = JSON.stringify(meta.settings || {});
    const themeChanged = JSON.stringify(entry.meta.theme || null) !== JSON.stringify(meta.theme || null);
    entry.meta = meta;
    entry.el.style.gridColumn = "span " + Math.min((meta.size && meta.size.w) || 2, 4);
    entry.el.setAttribute("aria-label", meta.name || meta.id);

    const head = entry.el.querySelector(".plugin-head");
    if (head) {
      const icon = head.querySelector(".plugin-icon");
      const title = head.querySelector(".plugin-title");
      if (icon) icon.textContent = meta.iconGlyph || meta.icon || (meta.name || meta.id || "?").slice(0, 1);
      if (title) title.textContent = meta.name || meta.id;
    }

    if (before !== after) {
      entry.meta.settings = meta.settings || {};
      sendToFrame(entry, "sm.settings", { settings: entry.meta.settings });
    }

    if (themeChanged) {
      sendState(entry);
    }

    return true;
  }

  /// 页面热更新某个插件的设置（来自宿主 settingsChanged 事件）。
  function updateSettings(id, settings) {
    const entry = entries.get(id);
    if (!entry) return;
    entry.meta.settings = settings || {};
    sendToFrame(entry, "sm.settings", { settings: entry.meta.settings });
  }

  // ---- 宿主状态推送（输入模式 / 可见性 / 外观 / 主题变量 / 动画预算）----------------

  function setInputMode(mode) {
    const next = mode === "unlocked" ? "unlocked" : "locked";
    if (next === inputMode) return;
    inputMode = next;
    entries.forEach(function (entry) {
      sendToFrame(entry, "sm.inputMode", { mode: inputMode });
    });
  }

  function setVisible(value) {
    const next = !!value;
    if (next === visible) return;
    visible = next;
    entries.forEach(function (entry) {
      sendToFrame(entry, "sm.visible", { visible: visible });
    });
  }

  /// 兼容旧调用：宿主页面被遮挡时暂停插件托管定时器（与可见性同一语义）。
  function setPaused(value) {
    const next = !!value;
    if (next === pausedByHost) return;
    pausedByHost = next;
    entries.forEach(function (entry) {
      sendToFrame(entry, "sm.paused", { paused: pausedByHost });
    });
  }

  function setAppearance(patch) {
    if (!patch) return;
    appearance = Object.assign({}, appearance, patch);
    entries.forEach(function (entry) {
      sendToFrame(entry, "sm.appearance", { appearance: appearance });
    });
  }

  /// 宿主主题的强调色覆盖（页面 documentElement 上的 CSS 变量）：中继到 iframe（同源 token 默认值外的覆盖）。
  function setThemeVars(vars) {
    themeVars = vars && typeof vars === "object" ? Object.assign({}, vars) : {};
    entries.forEach(function (entry) {
      sendToFrame(entry, "sm.themeVars", { themeVars: themeVars });
    });
  }

  /// 布局模式（网格 = iframe 高度跟自然内容高度；自由布局 = iframe 撑满卡片）。
  function setLayoutMode(mode) {
    const next = mode === "free" ? "free" : "grid";
    if (next === layoutMode) return;
    layoutMode = next;
    entries.forEach(function (entry) {
      applyFrameHeight(entry);
    });
  }

  /// 动画预算（effects.js 调用）：允许 / 暂停某个插件 iframe 内的动画。
  function setAnimAllowed(id, allowed) {
    const entry = entries.get(id);
    if (!entry) return;
    const next = !!allowed;
    if (entry.sentAnimAllowed === next) return;
    entry.sentAnimAllowed = next;
    entry.animAllowed = next;
    sendToFrame(entry, "sm.animBudget", { allowed: next });
  }

  function isAnimating(id) {
    const entry = entries.get(id);
    return !!(entry && entry.animating);
  }

  // ---- 与宿主清单同步 -------------------------------------------------------------

  let syncChain = Promise.resolve();

  function sync(manifest) {
    syncChain = syncChain
      .then(function () {
        return syncOnce(manifest);
      })
      .catch(function (err) {
        console.error("插件同步失败", err);
        return entries.size;
      });
    return syncChain;
  }

  function syncOnce(manifest) {
    const wanted = new Map();
    (manifest || []).forEach(function (meta) {
      if (meta && meta.id) wanted.set(meta.id, meta);
    });

    Array.from(entries.keys()).forEach(function (id) {
      if (!wanted.has(id)) unmount(id);
    });

    (manifest || []).forEach(function (meta) {
      if (!meta || !meta.id) return;
      if (entries.has(meta.id)) {
        if (!update(meta)) {
          mount(meta);
        }
      } else {
        mount(meta);
      }
    });

    // DOM 顺序对齐清单顺序（网格模式按清单顺序排卡片；自由布局下位置由 layout 决定）。
    // 注意：只有顺序真的不对时才移动节点——移动 iframe 会让它重新加载（会掐断正在进行的加载）。
    const desired = (manifest || [])
      .map(function (meta) {
        return cards.get(meta && meta.id);
      })
      .filter(Boolean);
    const current = Array.prototype.slice.call(api.grid.children);
    const sameOrder = desired.length === current.length && desired.every(function (el, i) {
      return el === current[i];
    });
    if (!sameOrder) {
      desired.forEach(function (el) {
        api.grid.appendChild(el);
      });
    }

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
    setThemeVars: setThemeVars,
    setLayoutMode: setLayoutMode,
    setAnimAllowed: setAnimAllowed,
    isAnimating: isAnimating,
    contentHeightOf: function (id) {
      const entry = entries.get(id);
      return entry ? entry.contentHeight || 0 : 0;
    },
    count: function () {
      return entries.size;
    },
    readyCount: function () {
      let n = 0;
      entries.forEach(function (entry) {
        if (entry.state === "ready") n++;
      });
      return n;
    },
    instances: function () {
      return Array.from(entries.values()).map(function (entry) {
        return { id: entry.id, el: entry.el, frame: entry.frame, state: entry.state };
      });
    },
  };
})();
