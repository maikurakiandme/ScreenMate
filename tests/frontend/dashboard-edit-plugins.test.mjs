// 编辑模式卡片移除（右上角叉号）与「添加插件」面板回归测试。
// 直接加载真实的 layout-engine.js + plugin-host.js + dashboard.js，验证：
// 1. 编辑模式下每张插件卡片右上角有 .sm-card-remove（壁纸层没有），点击触发 plugins.setEnabled(false) 且不触发拖拽；
// 2. 工具条「添加插件」打开 .sm-add-plugin-popover，调用 plugins.listAvailable 并渲染可添加插件；
// 3. 点「添加」调用 plugins.setEnabled(true)，pluginsChanged 后新卡片自动落位、可编辑并选中；
// 4. 点面板外 / Esc / 退出编辑模式均能干净关闭面板并清理移除按钮。
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const layoutEngineSrc = fs.readFileSync(path.join(root, "src/frontend/js/layout-engine.js"), "utf8");
const pluginHostSrc = fs.readFileSync(path.join(root, "src/frontend/js/plugin-host.js"), "utf8");
const dashboardSrc = fs.readFileSync(path.join(root, "src/frontend/js/dashboard.js"), "utf8");
const cardTintSrc = fs.readFileSync(path.join(root, "src/frontend/js/card-tint.js"), "utf8");

const sleep = (ms = 0) => new Promise((resolve) => setTimeout(resolve, ms));

function createFakeDom() {
  const docListeners = new Map();
  const winListeners = new Map();

  function createElement(tag) {
    const el = {
      tagName: String(tag).toUpperCase(),
      id: "",
      _className: "",
      _textContent: "",
      textContent: "",
      title: "",
      type: "",
      value: "",
      disabled: false,
      isContentEditable: false,
      dataset: {},
      attrs: new Map(),
      style: {
        _props: {},
        setProperty(k, v) {
          this._props[k] = String(v);
        },
        removeProperty(k) {
          delete this._props[k];
        },
        getPropertyValue(k) {
          return this._props[k] || "";
        },
      },
      children: [],
      parentNode: null,
      _listeners: new Map(),
      _rect: { left: 0, top: 0, width: 0, height: 0 },
      scrollHeight: 0,
      clientHeight: 0,
      contentWindow: tag === "iframe" ? {} : null,
      classList: {
        _set: new Set(),
        add(...names) {
          names.forEach((n) => this._set.add(n));
          el._className = Array.from(this._set).join(" ");
        },
        remove(...names) {
          names.forEach((n) => this._set.delete(n));
          el._className = Array.from(this._set).join(" ");
        },
        toggle(name, force) {
          const on = force === undefined ? !this._set.has(name) : !!force;
          if (on) this._set.add(name);
          else this._set.delete(name);
          el._className = Array.from(this._set).join(" ");
          return on;
        },
        contains(name) {
          return this._set.has(name);
        },
      },
      setAttribute(k, v) {
        el.attrs.set(k, String(v));
        if (k === "id") el.id = String(v);
        if (k === "class") {
          el.classList._set = new Set(String(v).split(/\s+/).filter(Boolean));
          el._className = String(v);
        }
      },
      getAttribute(k) {
        return el.attrs.has(k) ? el.attrs.get(k) : null;
      },
      appendChild(child) {
        if (child.parentNode) child.parentNode.removeChild(child);
        child.parentNode = el;
        el.children.push(child);
        return child;
      },
      insertBefore(child, ref) {
        if (child.parentNode) child.parentNode.removeChild(child);
        child.parentNode = el;
        const idx = el.children.indexOf(ref);
        if (idx < 0) el.children.push(child);
        else el.children.splice(idx, 0, child);
        return child;
      },
      removeChild(child) {
        const idx = el.children.indexOf(child);
        if (idx >= 0) {
          el.children.splice(idx, 1);
          child.parentNode = null;
        }
        return child;
      },
      remove() {
        if (el.parentNode) el.parentNode.removeChild(el);
      },
      contains(target) {
        let cur = target;
        while (cur) {
          if (cur === el) return true;
          cur = cur.parentNode;
        }
        return false;
      },
      closest(selector) {
        let cur = el;
        while (cur) {
          if (matchesSelector(cur, selector)) return cur;
          cur = cur.parentNode;
        }
        return null;
      },
      querySelector(selector) {
        return el.querySelectorAll(selector)[0] || null;
      },
      querySelectorAll(selector) {
        const out = [];
        const walk = (node) => {
          for (const child of node.children) {
            if (matchesSelector(child, selector)) out.push(child);
            walk(child);
          }
        };
        walk(el);
        return out;
      },
      addEventListener(type, fn) {
        if (!el._listeners.has(type)) el._listeners.set(type, []);
        el._listeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const list = el._listeners.get(type);
        if (!list) return;
        const idx = list.indexOf(fn);
        if (idx >= 0) list.splice(idx, 1);
      },
      dispatch(type, init = {}) {
        const event = {
          type,
          target: init.target || el,
          clientX: init.clientX || 0,
          clientY: init.clientY || 0,
          pointerId: init.pointerId || 1,
          ctrlKey: !!init.ctrlKey,
          shiftKey: !!init.shiftKey,
          altKey: !!init.altKey,
      key: init.key || "",
          cancelable: true,
          defaultPrevented: false,
          propagationStopped: false,
          preventDefault() {
            this.defaultPrevented = true;
          },
          stopPropagation() {
            this.propagationStopped = true;
          },
        };
        let cur = el;
        while (cur && !event.propagationStopped) {
          const list = (cur._listeners.get(type) || []).slice();
          for (const fn of list) fn(event);
          cur = cur.parentNode;
        }
        return event;
      },
      setPointerCapture() {},
      getBoundingClientRect() {
        if (el.style.left && el.style.top && el.style.width && el.style.height) {
          return {
            left: parseFloat(el.style.left) || 0,
            top: parseFloat(el.style.top) || 0,
            width: parseFloat(el.style.width) || 0,
            height: parseFloat(el.style.height) || 0,
          };
        }
        return Object.assign({}, el._rect);
      },
    };
    // innerHTML 赋值 = 清空子节点（真实 DOM 的近似；测试里只用于「重画列表」）。
    Object.defineProperty(el, "innerHTML", {
      get() {
        return el._innerHTML || "";
      },
      set(v) {
        el._innerHTML = String(v);
        for (const child of el.children.slice()) {
          el.removeChild(child);
        }
      },
      configurable: true,
      enumerable: true,
    });

    // className 与 classList 保持同步（真实 DOM 的行为）。
    Object.defineProperty(el, "className", {
      get() {
        return el._className;
      },
      set(v) {
        el._className = String(v);
        el.classList._set = new Set(String(v).split(/\s+/).filter(Boolean));
      },
      configurable: true,
      enumerable: true,
    });

    return el;
  }

  function matchesSelector(el, selector) {
    if (!el || !el.tagName) return false;
    const parts = selector.trim().split(/\s+/);
    if (parts.length > 1) {
      // 后代选择器：只支持「祖先 标签.类」这一种形态（够用即可）。
      const last = parts[parts.length - 1];
      const ancestor = parts[parts.length - 2];
      let cur = el.parentNode;
      while (cur) {
        if (matchesSelector(cur, ancestor)) {
          return matchesSelector(el, last);
        }
        cur = cur.parentNode;
      }
      return false;
    }
    if (selector.startsWith("#")) return el.id === selector.slice(1);
    if (selector.startsWith(".")) return el.classList.contains(selector.slice(1));
    if (selector.includes(".")) {
      const [tag, cls] = selector.split(".");
      return el.tagName === tag.toUpperCase() && el.classList.contains(cls);
    }
    return el.tagName === selector.toUpperCase();
  }

  const html = createElement("html");
  const body = createElement("body");
  html.appendChild(body);

  const stage = createElement("div");
  stage.id = "stage";
  const wallpaper = createElement("div");
  wallpaper.id = "wallpaper-layer";
  wallpaper._rect = { left: 0, top: 0, width: 1920, height: 1080 };
  const grid = createElement("main");
  grid.id = "grid";
  const effects = createElement("canvas");
  effects.id = "effects-layer";
  stage.appendChild(wallpaper);
  stage.appendChild(grid);
  stage.appendChild(effects);
  body.appendChild(stage);

  const byId = {
    stage,
    "wallpaper-layer": wallpaper,
    grid,
    "effects-layer": effects,
  };

  function findById(id) {
    let found = null;
    const walk = (node) => {
      if (found) return;
      for (const child of node.children) {
        if (child.id === id) {
          found = child;
          return;
        }
        walk(child);
      }
    };
    walk(body);
    return found;
  }

  const document = {
    body,
    documentElement: html,
    getElementById: (id) => byId[id] || findById(id),
    createElement,
    querySelector: (sel) => body.querySelector(sel),
    querySelectorAll: (sel) => body.querySelectorAll(sel),
    addEventListener(type, fn) {
      if (!docListeners.has(type)) docListeners.set(type, []);
      docListeners.get(type).push(fn);
    },
    removeEventListener(type, fn) {
      const list = docListeners.get(type);
      if (!list) return;
      const idx = list.indexOf(fn);
      if (idx >= 0) list.splice(idx, 1);
    },
    dispatch(type, event) {
      const list = (docListeners.get(type) || []).slice();
      for (const fn of list) fn(event);
    },
  };

  return {
    document,
    grid,
    wallpaper,
    addWindowListener(type, fn) {
      if (!winListeners.has(type)) winListeners.set(type, []);
      winListeners.get(type).push(fn);
    },
    dispatchWindow(type, event) {
      const list = (winListeners.get(type) || []).slice();
      for (const fn of list) fn(event);
    },
  };
}

function bootDashboard(options = {}) {
  const dom = createFakeDom();
  const bridgeCalls = [];
  const eventHandlers = new Map();
  const backdropCalls = [];
  let paletteListener = null;
  const cardBackdrop = {
    setPaletteListener(fn) {
      paletteListener = fn;
    },
    apply(url) {
      backdropCalls.push({ type: "apply", url });
    },
    reapply() {
      backdropCalls.push({ type: "reapply" });
    },
    clear() {
      backdropCalls.push({ type: "clear" });
    },
  };

  const catalog = {
    clock: { id: "clock", name: "时钟", host: "p-clock.screenmate.local", size: { w: 2, h: 1 }, minSize: { w: 120, h: 80 } },
    weather: { id: "weather", name: "天气", host: "p-weather.screenmate.local", size: { w: 2, h: 2 }, minSize: { w: 120, h: 80 } },
    calendar: { id: "calendar", name: "月历", description: "当前月份与今天高亮", iconGlyph: "E787", host: "p-calendar.screenmate.local", size: { w: 2, h: 2 }, minSize: { w: 160, h: 160 } },
  };
  const enabledIds = options.enabledPlugins || ["clock", "weather"];
  const enabledPlugins = enabledIds.map((id) => catalog[id]);
  const disabledPlugins = Object.keys(catalog)
    .filter((id) => !enabledIds.includes(id))
    .map((id) => catalog[id]);

  const fetchImpl = async (url) => {
    if (url.includes("layout.json")) {
      return { ok: true, json: async () => options.layout || { mode: "grid", items: [] } };
    }
    if (url.includes("plugins.json")) {
      return { ok: true, json: async () => enabledPlugins.slice() };
    }
    if (url.includes("theme.json") && options.theme) {
      return { ok: true, json: async () => options.theme };
    }
    return { ok: false, json: async () => null };
  };

  const bridge = {
    call(method, params) {
      bridgeCalls.push({ method, params });
      if (method === "plugins.listAvailable") {
        return Promise.resolve(disabledPlugins.slice());
      }
      if (method === "plugins.setEnabled") {
        const idx = disabledPlugins.findIndex((p) => p.id === params.pluginId);
        if (params.enabled && idx >= 0) {
          const [plugin] = disabledPlugins.splice(idx, 1);
          enabledPlugins.push(plugin);
          return Promise.resolve({ ok: true, changed: true });
        }
        const eIdx = enabledPlugins.findIndex((p) => p.id === params.pluginId);
        if (!params.enabled && eIdx >= 0) {
          const [plugin] = enabledPlugins.splice(eIdx, 1);
          disabledPlugins.push(plugin);
          return Promise.resolve({ ok: true, changed: true });
        }
        return Promise.resolve({ ok: true, changed: false });
      }
      return Promise.resolve(true);
    },
  };

  const liveTimers = new Set();

  const sandbox = {
    console: { error: (...a) => console.error(...a), warn() {}, log() {} },
    URLSearchParams,
    WeakSet,
    Map,
    Set,
    Array,
    Object,
    Number,
    String,
    Math,
    Date,
    Promise,
    JSON,
    parseInt,
    parseFloat,
    isFinite,
    setTimeout(fn, ms) {
      const handle = setTimeout(fn, ms);
      liveTimers.add(handle);
      return handle;
    },
    clearTimeout(handle) {
      liveTimers.delete(handle);
      clearTimeout(handle);
    },
    fetch: fetchImpl,
    ResizeObserver: class {
      observe() {}
      disconnect() {}
    },
    // 假 Image：设 src 后异步触发 onload（dashboard.js 壁纸交叉淡化的预加载用）。
    Image: class {
      constructor() {
        this.onload = null;
        this.onerror = null;
        this._src = "";
      }
      get src() {
        return this._src;
      }
      set src(v) {
        this._src = String(v);
        setTimeout(() => {
          if (this.onload) this.onload();
        }, 0);
      }
    },
    matchMedia: () => ({ matches: false, addEventListener() {}, addListener() {} }),
    innerWidth: 1920,
    innerHeight: 1080,
    location: { search: "?columns=4" },
    document: dom.document,
    ScreenMate: {
      on(type, fn) {
        if (!eventHandlers.has(type)) eventHandlers.set(type, []);
        eventHandlers.get(type).push(fn);
      },
      bridge,
    },
    ScreenEffects: {
      configure() {},
      refresh() {},
      lightClear() {},
      currentTier: () => "balanced",
    },
    CardBackdrop: cardBackdrop,
    addEventListener: dom.addWindowListener,
    removeEventListener() {},
  };
  sandbox.window = sandbox;

  vm.createContext(sandbox);
  vm.runInContext(layoutEngineSrc, sandbox, { filename: "layout-engine.js" });
  vm.runInContext(cardTintSrc, sandbox, { filename: "card-tint.js" });
  vm.runInContext(pluginHostSrc, sandbox, { filename: "plugin-host.js" });
  vm.runInContext(dashboardSrc, sandbox, { filename: "dashboard.js" });

  function emit(type, payload) {
    for (const fn of eventHandlers.get(type) || []) {
      fn(payload);
    }
  }

  function dispose() {
    for (const handle of liveTimers) {
      clearTimeout(handle);
    }
    liveTimers.clear();
  }

  function emitPalette(palette) {
    if (paletteListener) paletteListener(palette);
  }

  return {
    dom,
    sandbox,
    rootStyle: dom.document.documentElement.style,
    cardStyle: dom.grid.style,
    bridgeCalls,
    backdropCalls,
    emit,
    emitPalette,
    enabledPlugins,
    disabledPlugins,
    dispose,
  };
}

test("编辑模式：卡片右上角有移除叉号（壁纸没有），点击禁用并移除卡片", async (t) => {
  const env = bootDashboard();
  t.after(() => env.dispose());
  await sleep(20);

  // 给初始两张卡片设置网格实测矩形
  const clockCard = env.dom.document.getElementById("plugin-clock");
  const weatherCard = env.dom.document.getElementById("plugin-weather");
  assert.ok(clockCard && weatherCard);
  clockCard._rect = { left: 24, top: 24, width: 400, height: 240 };
  weatherCard._rect = { left: 440, top: 24, width: 400, height: 320 };

  // 进入编辑模式
  env.emit("layoutEditMode", { enabled: true, prefs: { gridVisible: true, snapEnabled: true, density: "normal" } });

  // 每张插件卡片都有 .sm-card-remove，壁纸层没有
  const clockRemove = clockCard.querySelector(".sm-card-remove");
  const weatherRemove = weatherCard.querySelector(".sm-card-remove");
  assert.ok(clockRemove, "时钟卡片应有移除按钮");
  assert.ok(weatherRemove, "天气卡片应有移除按钮");
  assert.equal(clockRemove.querySelector(".sm-icon").textContent, "\uE711");
  assert.equal(clockCard.getAttribute("aria-label"), "时钟");
  assert.equal(env.dom.wallpaper.querySelector(".sm-card-remove"), null, "壁纸层不应有移除按钮");

  // 点击天气卡片的移除按钮：触发 plugins.setEnabled(false)，不触发拖拽遮罩
  weatherRemove.dispatch("pointerdown");
  weatherRemove.dispatch("click");
  assert.equal(env.dom.document.querySelector(".sm-drag-overlay"), null, "点击移除按钮不应起拖");
  const last = env.bridgeCalls.at(-1);
  assert.equal(last.method, "plugins.setEnabled");
  assert.equal(last.params.pluginId, "weather");
  assert.equal(last.params.enabled, false);

  // 宿主推送 pluginsChanged → 天气卡片被卸载，时钟卡片保留原位
  env.emit("pluginsChanged", {});
  await sleep(20);
  assert.equal(env.dom.document.getElementById("plugin-weather"), null);
  assert.ok(env.dom.document.getElementById("plugin-clock"));
  assert.equal(clockCard.style.left, "24px");
  assert.equal(clockCard.style.top, "24px");
});

test("编辑模式：工具条「添加插件」打开面板、启用新卡片并自动落位选中", async (t) => {
  const env = bootDashboard();
  t.after(() => env.dispose());
  await sleep(20);

  const clockCard = env.dom.document.getElementById("plugin-clock");
  const weatherCard = env.dom.document.getElementById("plugin-weather");
  clockCard._rect = { left: 24, top: 24, width: 400, height: 240 };
  weatherCard._rect = { left: 440, top: 24, width: 400, height: 320 };

  env.emit("layoutEditMode", { enabled: true, prefs: { gridVisible: true, snapEnabled: true, density: "normal" } });

  // 找到工具条里的「添加插件」按钮并点击
  const bar = env.dom.document.querySelector(".sm-layout-bar");
  assert.ok(bar);
  const addBtn = bar.querySelectorAll("button").find((b) => b.textContent === "添加插件");
  assert.ok(addBtn, "工具条应有「添加插件」按钮");

  addBtn.dispatch("click");
  await sleep(10);

  const popover = env.dom.document.querySelector(".sm-add-plugin-popover");
  assert.ok(popover, "点击后应弹出添加插件面板");
  assert.equal(addBtn.getAttribute("aria-expanded"), "true");

  // 面板里列出禁用的「月历」
  const rows = popover.querySelectorAll(".sm-add-plugin-row");
  assert.equal(rows.length, 1);
  assert.equal(rows[0].querySelector(".sm-add-plugin-name").textContent, "月历");
  assert.equal(rows[0].querySelector(".sm-add-plugin-badge .sm-icon").textContent, String.fromCharCode(0xe787));

  // 点「添加」启用月历
  const confirmAddBtn = rows[0].querySelector("button");
  confirmAddBtn.dispatch("click");
  const lastAdd = env.bridgeCalls.at(-1);
  assert.equal(lastAdd.method, "plugins.setEnabled");
  assert.equal(lastAdd.params.pluginId, "calendar");
  assert.equal(lastAdd.params.enabled, true);

  // 宿主推送 pluginsChanged → 月历卡片挂载、自动落位（不与已有卡片重叠）、可编辑且被选中
  env.emit("pluginsChanged", {});
  await sleep(20);

  const calCard = env.dom.document.getElementById("plugin-calendar");
  assert.ok(calCard, "月历卡片应已挂载");
  assert.ok(calCard.classList.contains("sm-editable"));
  assert.ok(calCard.classList.contains("sm-selected"));
  assert.ok(calCard.querySelector(".sm-card-remove"), "新挂载卡片也应有移除按钮");
  assert.ok(calCard.style.left && calCard.style.top && calCard.style.width && calCard.style.height);

  // 面板刷新后显示空状态（所有插件都已启用）
  assert.equal(popover.querySelectorAll(".sm-add-plugin-row").length, 0);
  assert.ok(popover.querySelector(".sm-add-plugin-empty"));

  // 按 Esc 先关闭面板，再退出编辑模式清理所有移除按钮
  env.dom.dispatchWindow("keydown", { key: "Escape" });
  assert.equal(env.dom.document.querySelector(".sm-add-plugin-popover"), null);
  assert.equal(addBtn.getAttribute("aria-expanded"), "false");

  env.emit("layoutEditMode", { enabled: false });
  assert.equal(env.dom.document.querySelector(".sm-card-remove"), null);
});


test("智能卡片底色：theme + 壁纸调色板写入根变量，关掉后回退默认与文字阴影", async (t) => {
  const accent = {
    base: "#0078D4",
    hover: "#1A88DC",
    pressed: "#006ABC",
    subtle: "#002848",
    onAccent: "#FFFFFF",
    foreground: "#2899F5",
    foregroundOnGlass: "#2899F5",
  };
  const theme = {
    variant: "dark",
    accent,
    card: { fill: "rgba(26, 26, 26, 0.9)", opacity: 90, blur: 30, border: true, smart: true },
  };
  const env = bootDashboard({ theme });
  t.after(() => env.dispose());
  await sleep(20);

  const cardStyle = env.cardStyle;
  assert.equal(cardStyle.getPropertyValue("--glass-fill"), "rgba(26, 26, 26, 0.9)");
  assert.equal(env.rootStyle.getPropertyValue("--text-primary"), "", "卡片变量不应写到根节点（避免污染工具条 / 弹层）");
  assert.ok(env.backdropCalls.some((c) => c.type === "reapply"), "theme 到达后应让 backdrop 按新模糊重烤");

  // 壁纸切换 → 取色调色板回调 → 智能底色变量落根
  env.emit("wallpaperChanged", { url: "https://screenmate.wall.local/a.jpg", fit: "cover" });
  assert.ok(env.backdropCalls.some((c) => c.type === "apply"));
  env.emitPalette({
    chromatic: true,
    primary: { h: 222, s: 0.85, v: 0.78 },
    secondary: { h: 240, s: 0.61, v: 0.78 },
    average: { r: 30, g: 80, b: 200 },
    averageLuminance: 0.1,
    pixelCount: 100,
  });
  assert.match(cardStyle.getPropertyValue("--card-tint"), /^linear-gradient\(135deg, /);
  assert.match(cardStyle.getPropertyValue("--text-primary"), /^#[0-9a-f]{6}$/);
  assert.equal(env.rootStyle.getPropertyValue("--text-primary"), "");
  const smartFill = cardStyle.getPropertyValue("--glass-fill");
  assert.match(smartFill, /^rgba\(\d+, \d+, \d+, 0\.9\)$/);
  assert.notEqual(smartFill, "rgba(26, 26, 26, 0.9)");

  // 关掉智能底色 + 把不透明度调到 0（模拟设置保存后的 theme 事件）：覆盖变量要清掉，改走默认填充 + 文字阴影
  env.emit("theme", {
    variant: "dark",
    accent,
    card: { fill: "rgba(26, 26, 26, 0)", opacity: 0, blur: 30, border: true, smart: false },
  });
  assert.equal(cardStyle.getPropertyValue("--card-tint"), "");
  assert.equal(cardStyle.getPropertyValue("--text-primary"), "");
  assert.equal(cardStyle.getPropertyValue("--glass-fill"), "rgba(26, 26, 26, 0)");
  assert.match(cardStyle.getPropertyValue("--glass-text-shadow"), /var\(--surface-overlay\)/);
});

// ---- 2026-12-19 真机事故回归：设置里启用排在中间的插件，保存后整屏卡片空白 ----
// 根因：清单同步时用 appendChild 重排卡片节点 → 移动 iframe 节点会让它重新加载 →
// 重排把早就就绪的卡片一起重挂，全部 iframe 变空白且再也加载不回来（只能重启）。
test("插件清单顺序变化（中间启用新插件）不移动已有卡片节点，改用 CSS order 排序", async (t) => {
  const env = bootDashboard();
  t.after(() => env.dispose());
  await sleep(20);

  const grid = env.dom.grid;
  const clock = env.dom.document.getElementById("plugin-clock");
  const weather = env.dom.document.getElementById("plugin-weather");
  assert.ok(clock && weather);
  assert.equal(clock.style.order, "0");
  assert.equal(weather.style.order, "1");

  // 启用月历，并把它插到清单中间：clock, calendar, weather（顺序真的变了）
  const [calendarMeta] = env.disabledPlugins.splice(0, 1);
  env.enabledPlugins.splice(1, 0, calendarMeta);

  const appended = [];
  const originalAppend = grid.appendChild.bind(grid);
  grid.appendChild = (child) => {
    appended.push(child.id);
    return originalAppend(child);
  };

  env.emit("pluginsChanged", {});
  await sleep(20);

  const calendar = env.dom.document.getElementById("plugin-calendar");
  assert.ok(calendar, "新启用的插件应挂载");
  // 只有新卡片被 append；已有卡片节点一个都不许动（动了 iframe 就会重新加载）
  assert.deepEqual(appended, ["plugin-calendar"]);
  assert.equal(clock.style.order, "0");
  assert.equal(calendar.style.order, "1");
  assert.equal(weather.style.order, "2");
});

// ---- 2026-12-19 真机事故回归：重启后重新启用的插件在自由布局里不显示 ----
// 根因：自动补位在「已有卡片还没按 layout 落位」时量矩形（量到的是临时位置），
// 而且把铺满整屏的壁纸层也当成避让障碍 → 新卡片永远落到左上角叠在别的卡片底下。
function rectFromStyle(el) {
  return {
    x: parseFloat(el.style.left),
    y: parseFloat(el.style.top),
    w: parseFloat(el.style.width),
    h: parseFloat(el.style.height),
  };
}

function rectsOverlap(a, b) {
  return a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
}

test("自由布局：重新启用的插件自动补位不与已有卡片重叠（不会被盖住看不见）", async (t) => {
  const layout = {
    mode: "free",
    items: [
      { id: "weather", x: 0.05, y: 0.05, w: 0.3, h: 0.6 },
      { id: "clock", x: 0.5, y: 0.1, w: 0.2, h: 0.3 },
      { id: "wallpaper", x: 0, y: 0, w: 1, h: 1 },
    ],
  };
  const env = bootDashboard({ enabledPlugins: ["clock", "weather", "calendar"], layout });
  t.after(() => env.dispose());
  await sleep(20);

  const calendar = env.dom.document.getElementById("plugin-calendar");
  const clock = env.dom.document.getElementById("plugin-clock");
  const weather = env.dom.document.getElementById("plugin-weather");
  assert.ok(calendar && clock && weather);

  const cal = rectFromStyle(calendar);
  assert.ok(cal.w > 0 && cal.h > 0, "新卡片应被赋予宽高");
  assert.ok(
    cal.x >= 0 && cal.y >= 0 && cal.x + cal.w <= 1920 && cal.y + cal.h <= 1080,
    `新卡片应落在屏幕可见范围内（实际 ${JSON.stringify(cal)}）`
  );
  assert.equal(rectsOverlap(cal, rectFromStyle(clock)), false, "不应叠在时钟上");
  assert.equal(rectsOverlap(cal, rectFromStyle(weather)), false, "不应叠在天气上");
});

// ---- 壁纸交叉淡化：轮播换图不再硬切（首图直切；淡化期间底图仍是旧图；连续切换不残留覆盖层）----
test("壁纸交叉淡化：首图直切，后续切换叠覆盖层淡入后提交，连续切换与清空不残留", async (t) => {
  const env = bootDashboard();
  t.after(() => env.dispose());
  await sleep(20);

  const wallpaper = env.dom.wallpaper;

  // 第一张壁纸：没有旧图可淡 → 直切，不叠覆盖层。
  env.emit("wallpaperChanged", { url: "https://screenmate.wall.local/a.jpg", fit: "cover" });
  assert.match(wallpaper.style.backgroundImage, /a\.jpg/);
  assert.equal(wallpaper.querySelector(".sm-wallpaper-fade"), null);

  // 第二张：预加载完成 → 叠覆盖层淡入；淡化期间底图仍是旧图，淡完提交并移除覆盖层。
  env.emit("wallpaperChanged", { url: "https://screenmate.wall.local/b.jpg", fit: "cover" });
  await sleep(30);
  const overlay = wallpaper.querySelector(".sm-wallpaper-fade");
  assert.ok(overlay, "第二张壁纸应先叠覆盖层淡入");
  assert.match(overlay.style.backgroundImage, /b\.jpg/);
  assert.match(wallpaper.style.backgroundImage, /a\.jpg/, "淡化期间底图应仍是旧壁纸");

  await sleep(700);
  assert.equal(wallpaper.querySelector(".sm-wallpaper-fade"), null, "淡完应移除覆盖层");
  assert.match(wallpaper.style.backgroundImage, /b\.jpg/);

  // 连续切换：c 正在淡入时 d 到达 → 先提交 c，再淡 d；最终不残留覆盖层。
  env.emit("wallpaperChanged", { url: "https://screenmate.wall.local/c.jpg", fit: "cover" });
  await sleep(30);
  env.emit("wallpaperChanged", { url: "https://screenmate.wall.local/d.jpg", fit: "cover" });
  assert.match(wallpaper.style.backgroundImage, /c\.jpg/, "新切换应先提交上一次的淡化");
  await sleep(30);
  const overlayD = wallpaper.querySelector(".sm-wallpaper-fade");
  assert.ok(overlayD && /d\.jpg/.test(overlayD.style.backgroundImage));
  await sleep(700);
  assert.equal(wallpaper.querySelectorAll(".sm-wallpaper-fade").length, 0, "不应残留覆盖层");
  assert.match(wallpaper.style.backgroundImage, /d\.jpg/);

  // 清空壁纸：覆盖层与底图都清干净。
  env.emit("wallpaperCleared", {});
  assert.equal(wallpaper.style.backgroundImage, "");
  assert.equal(wallpaper.querySelectorAll(".sm-wallpaper-fade").length, 0);
});
