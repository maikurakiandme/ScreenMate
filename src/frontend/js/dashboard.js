// 仪表盘：插件加载与生命周期调度 + 副屏布局（拖拽/缩放/保存）+ 编辑器（网格/吸附/对齐/撤销）。
//
// 布局模型（docs/design/13-cursor-boundary-and-layout.md）：
// - 默认是固定网格（列数由宿主以 URL 参数传入）；
// - 用户在副屏上拖拽过之后进入「自由布局」：每张卡片的位置尺寸按比例（0..1）记录，
//   存到 settings.json，页面从 web-data/layout.json 读回。
//
// 编辑器（docs/design/23-layout-editor-grid-snap.md）：
// - 网格底纹 + 四类吸附（网格线/卡片边缘中心/屏幕边缘中心/等距）+ 智能参考线；
// - 多选（Ctrl/Shift+点击）+ 对齐/分布 + 撤销/重做 + 方向键微调/数值面板；
// - 吸附与对齐的纯算法在 js/layout-engine.js（有单测），本文件只做 DOM 胶水。
(function () {
  "use strict";

  const grid = document.getElementById("grid");
  const wallpaperEl = document.getElementById("wallpaper-layer");
  const engine = window.LayoutEngine;
  const cards = new Map(); // pluginId -> 卡片元素（与 PluginHost 共享同一个 Map）

  // 壁纸层也参与布局（默认铺满副屏；自由布局下可拖动/缩放）。
  const WALLPAPER_ID = "wallpaper";

  let layout = { mode: "grid", items: [] };
  let editMode = false;
  let layoutBar = null;
  // 编辑模式可能在页面加载完成前就已开启（宿主先发了事件），这里记下来等插件齐了再量位置。
  let pendingMeasure = false;
  let expectedPlugins = 0;
  let loadedPlugins = 0;
  // 首次拿到清单前不算「新增卡片」（首次加载时所有插件都是新的，不能当成用户刚添加的）。
  let manifestLoaded = false;

  // ---- 编辑器状态 ------------------------------------------------------------
  // 吸附/网格偏好（宿主随 layoutEditMode 事件下发，工具条改动经 layout.prefs 回传持久化）。
  let prefs = { gridVisible: true, snapEnabled: true, density: "normal" };
  const selection = new Set(); // 选中的插件 id（壁纸层不参与多选）
  // 已接过拖拽线的元素：监听器只挂一次（见 makeEditable 的说明）。
  const editableWired = new WeakSet();
  let undoStack = null;
  let gridOverlay = null;
  let guideLayer = null;
  let numericPanel = null;
  let alignGroup = null;
  let undoButton = null;
  let redoButton = null;
  let addPluginButton = null;
  let addPluginPopover = null;
  let addPluginList = null;
  let addPluginRequestSeq = 0;
  const removingIds = new Set(); // 正在禁用中的插件 id（防连点）
  const addingIds = new Set(); // 正在启用中的插件 id（防连点）

  // Alt+点击在 Chromium 里等于「下载链接」。副屏上必须按住 Alt 才能操作，
  // 用户很容易误触下载，所以这里在捕获阶段拦掉（阻止默认行为 + 阻止冒泡）。
  // 只管得到宿主文档：插件内容在各自的独立源 iframe 里（R8 隔离，见 docs/design/42），
  // 跳源文档的事件拦不到，插件自己的链接行为由它负责。
  document.addEventListener(
    "click",
    function (e) {
      if (e.altKey) {
        e.preventDefault();
        e.stopPropagation();
      }
    },
    true
  );

  // 列数由宿主以 URL 参数传入（?columns=4；**0 = 自动**，按卡片数量与窗口尺寸算，
  // 算法在 js/layout-engine.js 的 autoColumns（有单测））。
  const params = new URLSearchParams(window.location.search);
  let columnsParam = parseInt(params.get("columns") || "4", 10);
  let lastCardCount = 0;
  const minSizeById = new Map(); // pluginId -> { w, h }（manifest 声明的自由布局最小尺寸，CSS px）

  // 运行时（docs/research/10）：插件挂载 / 托管定时器 / 光效 / 动画预算。
  // onCardAdded 可能早于 enterEditMode（插件先挂好、编辑模式后开）——两条路径都接上。
  window.PluginHost.configure({
    grid: grid,
    cards: cards,
    onCardAdded: function (card) {
      if (editMode) makeEditable(card);
    },
    onCardRemoved: function (id) {
      selection.delete(id);
      refreshSelectionUI();
    },
  });
  window.ScreenEffects.configure({
    canvas: document.getElementById("effects-layer"),
    cards: cards,
    tier: "balanced",
  });

  // 外观快照推给插件（规范 docs/design/42）：性能档位 / 减少动效 / 高对比度 / 配色。
  // ctx.appearance 只读快照；变化时宿主调 onAppearanceChanged 并推给新挂载的插件。
  const reduceMotionQuery = window.matchMedia ? window.matchMedia("(prefers-reduced-motion: reduce)") : null;
  const highContrastQuery = window.matchMedia ? window.matchMedia("(forced-colors: active)") : null;

  /// 当前皮肤 id（宿主 theme.json / theme 事件写到根元素的 data-skin；未知值按标准皮肤）。
  function currentSkin() {
    return document.documentElement.getAttribute("data-skin") === "cockpit" ? "cockpit" : "standard";
  }

  function pushAppearance() {
    window.PluginHost.setAppearance({
      performanceTier: window.ScreenEffects.currentTier ? window.ScreenEffects.currentTier() : "balanced",
      reducedMotion: !!(reduceMotionQuery && reduceMotionQuery.matches),
      highContrast: !!(highContrastQuery && highContrastQuery.matches),
      colorScheme: document.documentElement.getAttribute("data-theme") || "dark",
      skin: currentSkin(),
    });
  }

  function watchMediaQuery(query, handler) {
    if (!query) return;
    if (query.addEventListener) query.addEventListener("change", handler);
    else if (query.addListener) query.addListener(handler);
  }

  watchMediaQuery(reduceMotionQuery, pushAppearance);
  watchMediaQuery(highContrastQuery, pushAppearance);
  pushAppearance();

  function applyGridColumns(cardCount) {
    lastCardCount = cardCount || lastCardCount;
    if (columnsParam > 0) {
      document.documentElement.style.setProperty("--columns", String(columnsParam));
      return;
    }

    // 自动：卡片数量没定下来之前不动（CSS 自己的默认值兤底）。
    if (lastCardCount <= 0) return;
    const cols = engine.autoColumns(lastCardCount, window.innerWidth, window.innerHeight);
    document.documentElement.style.setProperty("--columns", String(cols));
  }

  applyGridColumns(0);

  // 插件清单由宿主写到 web-data/plugins.json，页面自己拉取（启用/禁用变化后重写即可）。
  const MANIFEST_URL = "https://screenmate.data.local/plugins.json";
  const LAYOUT_URL = "https://screenmate.data.local/layout.json";

  // ---- 宿主主题（强调色 + 卡片外观 / 智能底色）--------------------------------
  // 仪表盘的强调色**跟随系统**（Windows「个性化 → 颜色」），但 WebView2 读不到注册表，
  // 所以由宿主写入 web-data/theme.json 并在变化时推事件（docs/design/38 §4.2）。
  // 深浅色不推：副屏恒定深色玻璃层（要压在任意壁纸上都能看清，docs/design/38 §4.1）。
  // 智能卡片底色（docs/design/45）：壁纸取色在页面侧（canvas 读像素）；主色派生的 CSS 变量
  // 与强调色一起中继进插件 iframe（setThemeVars）。
  const THEME_URL = "https://screenmate.data.local/theme.json";
  let hostTheme = null;
  let accentThemeVars = {};
  let cardThemeVars = {};
  let wallpaperPalette = null;
  let lastCardBackdropKey = null;
  const SMART_CARD_VARS = [
    "--card-tint",
    "--glass-fill",
    "--glass-stroke",
    "--glass-stroke-hover",
    "--glass-highlight",
    "--text-primary",
    "--text-secondary",
    "--text-tertiary",
    "--glass-text-shadow",
    "--data-cpu",
    "--data-mem",
    "--data-gpu",
    "--data-hot",
    "--warning",
    "--danger",
    "--success",
    "--info",
    "--surface-overlay",
  ];

  // 语义色 / 文字 token 的基准值来自 tokens.css（只读一次，避免读到上一轮运行时改写值）。
  const BASE_SEMANTIC_COLORS = (function () {
    const out = {};
    if (typeof getComputedStyle !== "function") return out;
    const style = getComputedStyle(document.documentElement);
    if (!style || typeof style.getPropertyValue !== "function") return out;
    ["--data-cpu", "--data-mem", "--data-gpu", "--data-hot", "--warning", "--danger", "--success", "--info"]
      .forEach(function (name) {
        const value = (style.getPropertyValue(name) || "").trim();
        if (value) out[name] = value;
      });
    return out;
  })();

  const BASE_TEXT_COLORS = (function () {
    const out = {};
    if (typeof getComputedStyle !== "function") return out;
    const style = getComputedStyle(document.documentElement);
    if (!style || typeof style.getPropertyValue !== "function") return out;
    ["--text-primary", "--text-secondary", "--text-tertiary"]
      .forEach(function (name) {
        const value = (style.getPropertyValue(name) || "").trim();
        if (value) out[name] = value;
      });
    return out;
  })();

  function pushThemeVars() {
    if (!window.PluginHost || !window.PluginHost.setThemeVars) return;
    window.PluginHost.setThemeVars(Object.assign({}, accentThemeVars, cardThemeVars));
  }

  function cardOpacityOf(card) {
    const numeric = Number(card && card.opacity);
    if (isFinite(numeric) && card.opacity !== null && card.opacity !== undefined && card.opacity !== "") {
      return Math.max(0, Math.min(100, Math.round(numeric)));
    }
    if (window.CardTint && card && card.fill) {
      const parsed = window.CardTint.alphaPercentOf(card.fill);
      if (typeof parsed === "number") return parsed;
    }
    return 90;
  }

  /// 卡片外观（不透明度 / 模糊 / 外框线 / 智能底色）落到 CSS 变量 + 中继进 iframe。
  function applyCardLook() {
    const theme = hostTheme;
    if (!theme || !theme.card) return;
    const card = theme.card;
    const root = document.documentElement;
    // 卡片变量写在 #grid（所有卡片都是它的后代），不写根节点：
    // 否则亮壁纸 + 低不透明度的深色字会继承到编辑工具条 / 弹层等固定深色界面（docs/design/45 §三）。
    const cardRoot = grid || root;
    const opacity = cardOpacityOf(card);
    const blur = Math.max(0, Math.min(60, Number(card.blur) || 0));
    root.style.setProperty("--glass-blur", blur + "px");
    document.body.classList.toggle("sm-no-blur", blur <= 0);
    document.body.classList.toggle("sm-no-card-border", card.border === false);

    // 驾驶舱全息皮肤没有卡片底：文字极性按壁纸本身的平均亮度判（不再按「玻璃填充压在壁纸上」判），
    // 亮壁纸 → 深色墨水，暗壁纸 → 浅色墨水；这样全透明面板在亮 / 暗壁纸上都读得清。
    const skinCockpit = document.documentElement.getAttribute("data-skin") === "cockpit";
    const smart = !skinCockpit && card.smart === true && !!window.CardTint;

    SMART_CARD_VARS.forEach(function (name) {
      cardRoot.style.removeProperty(name);
    });

    const vars = {};
    function putVars(source) {
      Object.keys(source || {}).forEach(function (name) {
        cardRoot.style.setProperty(name, source[name]);
        vars[name] = source[name];
      });
    }

    let lightText = true;
    if (smart && wallpaperPalette) {
      const derived = window.CardTint.buildSmartTheme(wallpaperPalette, {
        opacityPercent: opacity,
        defaultFill: card.fill,
        semanticColors: BASE_SEMANTIC_COLORS,
      });
      lightText = derived.lightText;
      putVars(derived.vars);
    } else {
      if (typeof card.fill === "string" && card.fill) {
        cardRoot.style.setProperty("--glass-fill", card.fill);
        vars["--glass-fill"] = card.fill;
      }
      // 关闭智能底色：填充保持默认，但默认文字 token 在实际合成背景上不达标时也要适配
      // （例如 0% 透明 + 亮壁纸 → 浅色字改用深色字），并保留低不透明度文字阴影。
      if (wallpaperPalette && window.CardTint && window.CardTint.buildNeutralCardTheme) {
        const neutral = window.CardTint.buildNeutralCardTheme(wallpaperPalette, {
          opacityPercent: skinCockpit ? 0 : opacity,
          defaultFill: card.fill,
          baseColors: BASE_TEXT_COLORS,
          semanticColors: BASE_SEMANTIC_COLORS,
        });
        lightText = neutral.lightText;
        putVars(neutral.vars);
      }
      let shadow;
      if (skinCockpit) {
        document.body.classList.toggle("sm-ink-dark", !lightText);
        // 全透明面板的紧贴轮廓暗影 / 亮影（三层：1px 紧晕 + 4px + 16px 柔晕；随壁纸极性切换）。
        shadow = lightText
          ? "0 0 var(--stroke-width-thin) color-mix(in srgb, var(--surface-base) 98%, transparent), " +
            "0 0 var(--space-4) color-mix(in srgb, var(--surface-base) 92%, transparent), " +
            "0 0 var(--space-16) color-mix(in srgb, var(--surface-base) 82%, transparent)"
          : "0 0 var(--stroke-width-thin) color-mix(in srgb, var(--text-on-brand) 98%, transparent), " +
            "0 0 var(--space-4) color-mix(in srgb, var(--text-on-brand) 90%, transparent), " +
            "0 0 var(--space-16) color-mix(in srgb, var(--text-on-brand) 70%, transparent)";
      } else {
        document.body.classList.remove("sm-ink-dark");
        shadow = window.CardTint ? window.CardTint.neutralTextShadow(opacity, lightText) : null;
      }
      if (shadow) {
        cardRoot.style.setProperty("--glass-text-shadow", shadow);
        vars["--glass-text-shadow"] = shadow;
      }
    }
    cardThemeVars = vars;
    pushThemeVars();

    // 模糊半径变了才重烤壁纸（换强调色之类的 theme 事件不重复烘焙；取色始终要做）。
    const backdropKey = String(blur);
    if (window.CardBackdrop && window.CardBackdrop.reapply && lastCardBackdropKey !== backdropKey) {
      window.CardBackdrop.reapply();
    }
    lastCardBackdropKey = backdropKey;
  }

  if (window.CardBackdrop && window.CardBackdrop.setPaletteListener) {
    window.CardBackdrop.setPaletteListener(function (palette) {
      wallpaperPalette = palette || null;
      applyCardLook();
    });
  }

  function applyHostTheme(theme) {
    if (!theme || !theme.accent) return;
    hostTheme = theme;
    const accent = theme.accent;
    const root = document.documentElement;
    root.style.setProperty("--accent-base", accent.base);
    root.style.setProperty("--accent-hover", accent.hover);
    root.style.setProperty("--accent-pressed", accent.pressed);
    root.style.setProperty("--accent-subtle", accent.subtle);
    root.style.setProperty("--on-accent", accent.onAccent);

    // 强调色**文字 / 参考线**：与填充分开；玻璃层上用宿主算好的「对纯白壁纸也 ≥4.5:1」那一档。
    if (accent.foreground) root.style.setProperty("--accent-foreground", accent.foreground);
    if (accent.foregroundOnGlass) root.style.setProperty("--accent-foreground-on-glass", accent.foregroundOnGlass);

    // 插件 iframe 是独立文档（R8）：把主题覆盖的 CSS 变量中继过去（tokens.css 默认值之外的覆盖）。
    const accentVars = { "--accent-base": accent.base };
    if (accent.hover) accentVars["--accent-hover"] = accent.hover;
    if (accent.pressed) accentVars["--accent-pressed"] = accent.pressed;
    if (accent.subtle) accentVars["--accent-subtle"] = accent.subtle;
    if (accent.onAccent) accentVars["--on-accent"] = accent.onAccent;
    if (accent.foreground) accentVars["--accent-foreground"] = accent.foreground;
    if (accent.foregroundOnGlass) accentVars["--accent-foreground-on-glass"] = accent.foregroundOnGlass;
    accentThemeVars = accentVars;

    root.setAttribute("data-theme", theme.variant || "dark");
    // 皮肤（docs/design/48）：宿主页用 html[data-skin] 切卡片外壳；插件 iframe 由 appearance.skin 中继。
    root.setAttribute("data-skin", theme.skin === "cockpit" ? "cockpit" : "standard");
    pushAppearance();

    // 副屏卡片全局外观（宿主设置：不透明度 / 模糊程度 / 外框线 / 智能底色，docs/design/40 §2.5）。
    if (theme.card) {
      applyCardLook();
    } else {
      // 旧版载荷：玻璃模糊开关（关掉时退化成半透明纯色）。
      pushThemeVars();
      if (typeof theme.glassBlur === "boolean") {
        document.body.classList.toggle("sm-no-blur", !theme.glassBlur);
        if (window.CardBackdrop && window.CardBackdrop.reapply) {
          window.CardBackdrop.reapply();
        }
      }
    }
  }

  fetch(THEME_URL)
    .then(function (r) { return r.ok ? r.json() : null; })
    .then(applyHostTheme)
    .catch(function () { /* 没有主题文件 = 用 tokens.css 里的默认值 */ });

  window.ScreenMate.on("theme", applyHostTheme);

  // ---- 插件挂载（SDK v2 运行时在 plugin-host.js）---------------------------------
  // 插件清单由宿主写到 web-data/plugins.json；变化时宿主推 pluginsChanged 事件，
  // 这里重新拉清单后由 PluginHost.sync 做增量 mount / unmount / update（不整页重载）。

  function applyManifest(manifest) {
    const list = Array.isArray(manifest) ? manifest : [];
    const prevIds = new Set(cards.keys());
    minSizeById.clear();
    list.forEach(function (meta) {
      if (meta && meta.id && meta.minSize) {
        minSizeById.set(meta.id, {
          w: Math.max(0, Number(meta.minSize.w) || 0),
          h: Math.max(0, Number(meta.minSize.h) || 0),
        });
      }
    });
    expectedPlugins = list.length;
    applyGridColumns(list.length);
    return window.PluginHost.sync(list).then(function () {
      loadedPlugins = expectedPlugins;
      const addedIds = [];
      if (editMode && manifestLoaded) {
        // 新出现在清单里的插件 = 用户刚启用的 → 在自由布局里给它找个不重叠的位置。
        //
        // 注意：**不**因为「清单里少了一个 id」就删它的布局条目 ——
        // 清单缺席也可能是加载失败 / 刷新竞态（插件源异常），
        // 删了就等于悄悄丢掉用户摆好的位置。布局条目什么时候该清？
        // → 保存布局时按实际渲染出来的卡片收（DOM 快照），
        //   或者用户明确禁用成功后再清（见 removePluginCard）。
        list.forEach(function (meta) {
          if (!meta || !meta.id || prevIds.has(meta.id)) return;
          addedIds.push(meta.id);
          placeAddedCard(meta);
        });
      }
      applyLayout();
      maybeFinishMeasure();
      manifestLoaded = true;
      if (addedIds.length > 0) {
        selection.clear();
        addedIds.forEach(function (id) {
          selection.add(id);
        });
        refreshSelectionUI();
        commitUndo(null);
      }
      if (window.ScreenEffects) window.ScreenEffects.refresh();
      if (addPluginPopover) {
        refreshAddPluginPopover();
      }
    });
  }

  /// 编辑模式下新启用的插件卡片：在自由布局里给它一个不遮挡现有卡片的初始位置并接上编辑态。
  function placeAddedCard(meta) {
    const id = meta.id;
    const el = cards.get(id);
    if (!el) return;
    makeEditable(el);

    if (layout.mode !== "free") return;
    if (layoutItemFor(id)) return;

    const existingRects = [];
    cards.forEach(function (cardEl, cardId) {
      if (cardId === id) return;
      const r = rectOf(cardEl);
      if (r.w > 0 && r.h > 0) existingRects.push(r);
    });

    const cols = columnsParam > 0
      ? columnsParam
      : engine.autoColumns(Math.max(1, cards.size), surfaceWidth(), surfaceHeight());
    const spanW = Math.max(1, Math.min((meta.size && meta.size.w) || 2, cols));
    const spanH = Math.max(1, Math.min((meta.size && meta.size.h) || 2, 4));
    const declared = minSizeById.get(id);
    const minW = engine.resizeFloor(declared ? declared.w : 0, 0, MIN_CARD_WIDTH);
    const minH = engine.resizeFloor(declared ? declared.h : 0, 0, MIN_CARD_HEIGHT);

    const placed = engine.placeNewCard(existingRects, {
      width: surfaceWidth(),
      height: surfaceHeight(),
      // 初始尺寸：宽按跨度/列数（上限 45%），高按跨度折算（每行约 18%，上限 40%）。
      desiredW: Math.round(surfaceWidth * Math.min(spanW / cols, 0.45)),
      desiredH: Math.round(surfaceHeight * Math.min(spanH * 0.18, 0.4)),
      minW: minW,
      minH: minH,
      margin: 24,
      gap: 16,
    });

    const w = Math.min(placed.w / surfaceWidth(), 1);
    const h = Math.min(placed.h / surfaceHeight(), 1);
    layout.items.push({
      id: id,
      x: Math.min(Math.max(0, placed.x / surfaceWidth()), 1 - w),
      y: Math.min(Math.max(0, placed.y / surfaceHeight()), 1 - h),
      w: w,
      h: h,
    });
    applyCardLayout(id);
  }

  function refreshPlugins() {
    return fetch(MANIFEST_URL, { cache: "no-store" })
      .then(function (r) {
        return r.json();
      })
      .then(applyManifest)
      .catch(function (err) {
        console.error("插件清单加载失败", err);
      });
  }

  // ---- 布局基础（拖拽 / 缩放 / 保存）------------------------------------------

  // 卡片最小尺寸（CSS 像素）。
  const MIN_CARD_WIDTH = 80;
  const MIN_CARD_HEIGHT = 60;

  // 位移阈值（CSS 像素）：区分「点击」与「拖动」。
  // 修饰键手势必须分流：Ctrl/Shift+点击 = 改选择；Ctrl/Shift+拖动 = 移动（不吸附）。
  // 没有这个阈值，点选瞬间卡片会跟手，多选永远做不了。
  const DRAG_THRESHOLD = 3;

  function surfaceWidth() {
    return window.innerWidth || 1;
  }

  function surfaceHeight() {
    return window.innerHeight || 1;
  }

  /// 卡片内容的最小高度（渲染后量一次）：头 + 内容自然高度 + 内边距 + 描边。
  ///
  /// 只给**没在 manifest 声明 minSize** 的插件兜底（声明了就以声明为准，
  /// 见 engine.resizeFloor —— 内容自适应的插件靠声明解锁更小档位）；
  /// 拖拽缩放 / 数值输入 / 等高共用同一套下限。
  /// 量法：临时把卡片高度设为 auto（并取消网格 stretch），内容按自然高度排版，
  /// 读回整张卡片的高度再恢复样式。
  /// 2026-12-16 真机修：旧实现累加子元素 offsetHeight —— 但 `.sm-content > *` /
  /// `.plugin-body > *` 是 `flex: 1 1 auto`，卡片被拉高时它们跟着被拉高 → 量出的
  /// 「内容高度」≈ 当前高度 → 最小高度随时间只涨不跌 → 缩放只能拖大、拖不回去。
  /// 同一任务内就恢复样式，不触发绘制；ResizeObserver 只观察渲染步的最终尺寸，
  /// 看不到这个中间值。
  /// 2026-12-17：拖拽中**逐帧取值**（手势开始时冻结会让下限停在旧尺寸/旧变体上）；
  /// 贵路径（插件还没上报高度，要临时改样式量）按宽度缓存，拖拽里宽度不变就不重量。
  const contentMinCache = { el: null, width: -1, value: 0 };
  function contentMinHeight(el) {
    if (!el || !el.classList || !el.classList.contains("plugin")) {
      return MIN_CARD_HEIGHT;
    }
    if (!el.querySelector(".plugin-body")) {
      return MIN_CARD_HEIGHT;
    }

    // R8 隔离后插件内容在 iframe 里（页面量不到 DOM）：用插件 SDK 上报的自然内容高度 + 卡片外壳高度。
    const host = window.PluginHost;
    const id = idForEl(el);
    const iframeHeight = id && host && host.contentHeightOf ? host.contentHeightOf(id) : 0;
    if (iframeHeight > 0) {
      const head = el.querySelector(".plugin-head");
      let headHeight = 0;
      if (head) {
        const rect = head.getBoundingClientRect();
        headHeight = rect.height + (parseFloat(window.getComputedStyle(head).marginBottom) || 0);
      }
      const cs = window.getComputedStyle(el);
      const chrome = (parseFloat(cs.paddingTop) || 0) + (parseFloat(cs.paddingBottom) || 0)
        + (parseFloat(cs.borderTopWidth) || 0) + (parseFloat(cs.borderBottomWidth) || 0);
      return Math.max(MIN_CARD_HEIGHT, Math.ceil(iframeHeight + headHeight + chrome));
    }

    const prevHeight = el.style.height;
    const prevAlignSelf = el.style.alignSelf;
    const width = el.getBoundingClientRect().width;
    if (contentMinCache.el === el && contentMinCache.width === width) {
      return contentMinCache.value;
    }
    el.style.height = "auto";
    el.style.alignSelf = "start";
    const natural = el.getBoundingClientRect().height;
    el.style.height = prevHeight;
    el.style.alignSelf = prevAlignSelf;

    const value = Math.max(MIN_CARD_HEIGHT, Math.ceil(natural));
    contentMinCache.el = el;
    contentMinCache.width = width;
    contentMinCache.value = value;
    return value;
  }

  /// 「内容装不下」角标（编辑模式）：卡片比内容矮时唯一的信号本来只有滚动条，
  /// 用户看不出是「卡片太小」—— 加个角标点明原因与解法（拖大卡片 /「重置为网格」）。
  /// 调用点在所有改几何的路径上（applyLayout / applySnapshot / refreshNumeric / resize）。
  function updateOverflowHints() {
    cards.forEach(function (el) {
      const body = el.querySelector(".plugin-body");
      const overflowing = !!editMode && !!body && body.scrollHeight > body.clientHeight + 1;
      const hint = el.querySelector(".sm-overflow-hint");
      if (!overflowing) {
        if (hint) hint.remove();
        return;
      }
      if (!hint) {
        const created = document.createElement("div");
        created.className = "sm-overflow-hint";
        created.textContent = "内容装不下";
        created.title = "卡片比内容矮：拖大这张卡片，或点工具条「重置为网格」按插件声明尺寸重排";
        el.appendChild(created);
      }
    });
  }

  /// 吸附求解的画布参数（密度档位决定网格线；网格隐藏时网格线不参与吸附）。
  /// 缩放下限走 engine.resizeFloor（纯逻辑有单测）：manifest 声明了 minSize 就以声明为准，
  /// 没声明才用「内容自然高度」兜底 —— 两轴同一套策略。
  /// minHeight：调用方预先量好的内容高度下限（省重复量；null 就现量）。
  function snapOptions(noSnap, el, minHeight) {
    const declared = el ? minSizeById.get(idForEl(el)) : null;
    return {
      width: surfaceWidth(),
      height: surfaceHeight(),
      minWidth: engine.resizeFloor(declared ? declared.w : 0, 0, MIN_CARD_WIDTH),
      minHeight: el
        ? engine.resizeFloor(
            declared ? declared.h : 0,
            minHeight == null ? contentMinHeight(el) : minHeight,
            MIN_CARD_HEIGHT
          )
        : MIN_CARD_HEIGHT,
      snapEnabled: prefs.snapEnabled && !noSnap,
    };
  }

  function gridSpec(noSnap) {
    return prefs.snapEnabled && prefs.gridVisible && !noSnap
      ? (engine.DENSITY_PRESETS[prefs.density] || engine.DENSITY_PRESETS.normal)
      : null;
  }

  function layoutItemFor(id) {
    for (let i = 0; i < layout.items.length; i++) {
      if (layout.items[i].id === id) return layout.items[i];
    }
    return null;
  }

  /// 所有可布局的元素（插件卡片 + 壁纸层）。
  function layoutElements() {
    const map = new Map();
    cards.forEach(function (el, id) {
      map.set(id, el);
    });
    if (wallpaperEl) {
      map.set(WALLPAPER_ID, wallpaperEl);
    }
    return map;
  }

  function idForEl(el) {
    let found = null;
    layoutElements().forEach(function (candidate, id) {
      if (candidate === el) found = id;
    });
    return found;
  }

  function rectOf(el) {
    const r = el.getBoundingClientRect();
    return { x: r.left, y: r.top, w: r.width, h: r.height };
  }

  function applyRect(el, rect) {
    el.style.left = rect.x + "px";
    el.style.top = rect.y + "px";
    el.style.width = rect.w + "px";
    el.style.height = rect.h + "px";
  }

  /// 把某张卡片按布局定位（自由布局下用；网格模式下清掉内联定位）。
  function applyCardLayout(id) {
    const el = id === WALLPAPER_ID ? wallpaperEl : cards.get(id);
    if (!el) return;

    const item = layout.mode === "free" ? layoutItemFor(id) : null;
    if (!item) {
      el.style.left = "";
      el.style.top = "";
      el.style.width = "";
      el.style.height = "";
      return;
    }

    el.style.left = item.x * surfaceWidth() + "px";
    el.style.top = item.y * surfaceHeight() + "px";
    el.style.width = item.w * surfaceWidth() + "px";
    el.style.height = item.h * surfaceHeight() + "px";
  }

  function applyLayout() {
    const free = layout.mode === "free" && layout.items.length > 0;
    grid.classList.toggle("free", free);
    if (window.PluginHost && window.PluginHost.setLayoutMode) {
      window.PluginHost.setLayoutMode(free ? "free" : "grid");
    }
    // 先按已有条目落位：ensureFreeLayoutEntries 要量「已落位」卡片的矩形找空位；
    // 顺序反了（先补位后落位）量到的是卡片还没定位时的临时位置 → 新卡片叠到别人身上、
    // 被后面的卡片盖住看不见（2026-12-19 真机：重启后重新启用的插件一直不显示）。
    layoutElements().forEach(function (_el, id) {
      applyCardLayout(id);
    });
    ensureFreeLayoutEntries();
    updateOverflowHints();
    if (window.ScreenEffects) window.ScreenEffects.refresh();
  }

  /// 自由布局里没有布局条目的元素（新启用的插件卡片、壁纸）→ 自动补一个不重叠的位置。
  /// 否则它在自由布局里没有 left/top（绝对定位）→ 全叠在画布左上角。
  function ensureFreeLayoutEntries() {
    // 只在“真的在用自由布局”时补（mode=free 但 items 为空 → 实际走的是网格流）。
    if (layout.mode !== "free" || !Array.isArray(layout.items) || !layout.items.length) return;

    const missing = [];
    layoutElements().forEach(function (_el, id) {
      // 壁纸不补：它靠 CSS 的 inset:0 铺满，给它写 left/top/width/height 反而会把它缩小。
      if (id === WALLPAPER_ID) return;
      if (!layoutItemFor(id)) missing.push(id);
    });
    if (missing.length === 0) return;

    const existingRects = [];
    layoutElements().forEach(function (el, id) {
      // 壁纸不参与避让：它铺满整屏，算进去等于「处处都重叠」→ 新卡片永远落在左上角。
      if (id === WALLPAPER_ID) return;
      if (missing.indexOf(id) >= 0) return;
      const r = rectOf(el);
      if (r.w > 0 && r.h > 0) existingRects.push(r);
    });

    missing.forEach(function (id) {
      const declared = minSizeById.get(id);
      const placed = engine.placeNewCard(existingRects, {
        width: surfaceWidth(),
        height: surfaceHeight(),
        desiredW: Math.round(surfaceWidth * 0.2),
        desiredH: Math.round(surfaceHeight * 0.2),
        minW: engine.resizeFloor(declared ? declared.w : 0, 0, MIN_CARD_WIDTH),
        minH: engine.resizeFloor(declared ? declared.h : 0, 0, MIN_CARD_HEIGHT),
        margin: 24,
        gap: 16,
      });
      const w = Math.min(placed.w / surfaceWidth(), 1);
      const h = Math.min(placed.h / surfaceHeight(), 1);
      layout.items.push({
        id: id,
        x: Math.min(Math.max(0, placed.x / surfaceWidth()), 1 - w),
        y: Math.min(Math.max(0, placed.y / surfaceHeight()), 1 - h),
        w: w,
        h: h,
      });
      applyCardLayout(id);
      existingRects.push(placed);
    });
  }

  /// 量出当前网格里每张卡片（与壁纸）的实际矩形，转成比例（进编辑模式时的初始布局）。
  function measureCards() {
    const items = [];
    layoutElements().forEach(function (el, id) {
      const rect = el.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return;
      const w = Math.min(rect.width / surfaceWidth(), 1);
      const h = Math.min(rect.height / surfaceHeight(), 1);
      items.push({
        id: id,
        x: Math.min(Math.max(0, rect.left / surfaceWidth()), 1 - w),
        y: Math.min(Math.max(0, rect.top / surfaceHeight()), 1 - h),
        w: w,
        h: h,
      });
    });
    return items;
  }

  function loadLayoutData() {
    return fetch(LAYOUT_URL)
      .then(function (r) {
        return r.ok ? r.json() : null;
      })
      .then(function (data) {
        if (data && data.mode) {
          layout = { mode: data.mode, items: data.items || [] };
        }
        applyLayout();
      })
      .catch(function () {
        // 没有布局文件 = 用默认网格，不影响使用。
      });
  }

  /// 拖拽 / 缩放过程中的临时遮罩。
  ///
  /// 为什么需要它：卡片里可能有网页插件（iframe）、视频等**独立文档**，
  /// 指针移进去以后事件就归了那个文档，页面收不到 pointermove → 拖拽“卡住”。
  /// 遮罩盖在整块副屏上，事件全落到它身上，拖拽就不会断；
  /// 顺带也解决了「指针移出窗口后松手」的情况。
  function createDragOverlay() {
    const overlay = document.createElement("div");
    overlay.className = "sm-drag-overlay";
    document.body.appendChild(overlay);
    return overlay;
  }

  // ---- 选择模型（多选）--------------------------------------------------------

  /// 拖拽组：移动 = 选中组（含被点的那张）；壁纸 / 未进多选时只拖自己。
  function dragGroup(el) {
    const id = idForEl(el);
    if (!id || id === WALLPAPER_ID || selection.size < 2 || !selection.has(id)) return [el];
    return selectedEls();
  }

  function selectedEls() {
    const out = [];
    selection.forEach(function (id) {
      const el = cards.get(id);
      if (el) out.push(el);
    });
    return out;
  }

  /// pointerdown 时更新选择：普通点击 = 单选；Ctrl = 加/减选；Shift = 加选。
  /// 点在**已选中**的卡片上且无修饰键 = 保持选择组（整组拖动）——这是多选拖拽的前提。
  /// 壁纸层不参与多选（它是画布背景，拖它时清空多选）。
  function updateSelectionOnPointerDown(el, e) {
    const id = idForEl(el);
    if (!id || id === WALLPAPER_ID) {
      selection.clear();
      refreshSelectionUI();
      return;
    }
    if (e.ctrlKey || e.shiftKey) {
      if (e.ctrlKey && selection.has(id)) selection.delete(id);
      else selection.add(id);
    } else if (!selection.has(id)) {
      selection.clear();
      selection.add(id);
    }
    refreshSelectionUI();
  }

  function refreshSelectionUI() {
    cards.forEach(function (el, id) {
      el.classList.toggle("sm-selected", selection.has(id));
    });
    if (alignGroup) alignGroup.style.display = selection.size >= 2 ? "" : "none";
    refreshNumeric();
    refreshUndoButtons();
  }

  // ---- 网格底纹与参考线 --------------------------------------------------------

  function ensureGridOverlay() {
    if (!gridOverlay) {
      gridOverlay = document.createElement("div");
      gridOverlay.className = "sm-grid-overlay";
      // 压在壁纸上、垫在卡片下（z 序见 dashboard.css）。
      grid.parentNode.insertBefore(gridOverlay, grid);
    }
    const preset = engine.DENSITY_PRESETS[prefs.density] || engine.DENSITY_PRESETS.normal;
    gridOverlay.style.setProperty("--grid-cols", String(preset.columns));
    gridOverlay.style.setProperty("--grid-rows", String(preset.rows));
    gridOverlay.style.display = prefs.gridVisible ? "" : "none";
  }

  function removeGridOverlay() {
    if (gridOverlay && gridOverlay.parentNode) gridOverlay.parentNode.removeChild(gridOverlay);
    gridOverlay = null;
  }

  function ensureGuideLayer() {
    if (!guideLayer) {
      guideLayer = document.createElement("div");
      guideLayer.className = "sm-guides";
      document.body.appendChild(guideLayer);
    }
    guideLayer.innerHTML = "";
    return guideLayer;
  }

  function removeGuideLayer() {
    if (guideLayer && guideLayer.parentNode) guideLayer.parentNode.removeChild(guideLayer);
    guideLayer = null;
  }

  function clearGuides() {
    if (guideLayer) guideLayer.innerHTML = "";
  }

  /// 命中反馈：线吸附画贯穿参考线（object/screen 实线、grid 虚线）；等距吸附画间距带 + 标签。
  function renderGuides(res) {
    const layer = ensureGuideLayer();
    if (!res) return;

    [["x", res.x], ["y", res.y]].forEach(function (pair) {
      const axis = pair[0];
      const info = pair[1];
      if (!info) return;

      if (info.kind === "spacing") {
        // 两段等距高亮带 + 「80 = 80」标签（按吸附后的位置画）。
        const gap = info.targetGap;
        const bands = axis === "x"
          ? [
              { left: res.rect.x - gap, top: res.rect.y, width: gap, height: res.rect.h },
              { left: res.rect.x + res.rect.w, top: res.rect.y, width: gap, height: res.rect.h },
            ]
          : [
              { left: res.rect.x, top: res.rect.y - gap, width: res.rect.w, height: gap },
              { left: res.rect.x, top: res.rect.y + res.rect.h, width: res.rect.w, height: gap },
            ];
        bands.forEach(function (b) {
          const band = document.createElement("div");
          band.className = "sm-spacing-band";
          band.style.left = b.left + "px";
          band.style.top = b.top + "px";
          band.style.width = b.width + "px";
          band.style.height = b.height + "px";
          layer.appendChild(band);
        });
        const label = document.createElement("div");
        label.className = "sm-spacing-label";
        const g = Math.round(gap);
        label.textContent = g + " = " + g;
        label.style.left = (res.rect.x + res.rect.w / 2) + "px";
        label.style.top = (res.rect.y + res.rect.h / 2) + "px";
        layer.appendChild(label);
        return;
      }

      const line = document.createElement("div");
      line.className = "sm-guide-line " + (axis === "x" ? "sm-guide-v" : "sm-guide-h") +
        (info.source === "grid" ? " sm-guide-grid" : "");
      if (axis === "x") line.style.left = info.guide + "px";
      else line.style.top = info.guide + "px";
      layer.appendChild(line);
    });
  }

  /// 命中来源的文案（尺寸徽章后缀）。
  function snapNote(res) {
    const parts = [];
    [res.x, res.y].forEach(function (info) {
      if (!info) return;
      if (info.kind === "spacing") parts.push("等距");
      else if (info.source === "object") parts.push("贴齐卡片");
      else if (info.source === "screen") parts.push("贴齐屏幕");
      else parts.push("贴齐网格");
    });
    return parts.length ? " · " + parts.join(" · ") : "";
  }

  // ---- 拖拽 / 缩放（吸附接线）-------------------------------------------------

  /// 统一的拖拽 / 缩放实现。
  /// mode: "move" | "resize"；onClickOnly：手势确认为「点击」（无位移）时才执行，
  /// 用来把修饰键点击的选择增减推迟到确认不是拖动之后（否则点选瞬间卡片跟手）。
  function beginDrag(el, event, mode, onClickOnly) {
    const group = mode === "move" ? dragGroup(el) : [el];
    const startRects = group.map(function (member) {
      return { el: member, rect: rectOf(member) };
    });
    const startBox = engine.bbox(startRects.map(function (item) { return item.rect; }));

    // 吸附候选：其它布局元素的锚点 + 屏幕 + 网格线。
    // 其它元素的矩形在手势开始时收集一次；候选线每帧重建（Shift 状态可中途变，见 onMove）。
    const otherRects = [];
    layoutElements().forEach(function (member, id) {
      if (group.indexOf(member) >= 0) return;
      const r = rectOf(member);
      if (r.w > 0 && r.h > 0) otherRects.push(r);
    });

    const startX = event.clientX;
    const startY = event.clientY;
    const overlay = createDragOverlay();
    const badge = mode === "resize" ? createSizeBadge(el) : null;
    let dragging = false;
    let changed = false;

    const onMove = function (ev) {
      const dx = ev.clientX - startX;
      const dy = ev.clientY - startY;
      // 位移不足阈值 = 点击手势：不拖（否则点选瞬间卡片跟手，多选做不了）。
      if (!dragging && Math.abs(dx) < DRAG_THRESHOLD && Math.abs(dy) < DRAG_THRESHOLD) return;
      dragging = true;
      // Shift 按住 = 临时禁用吸附（拖动过程中实时判定，松开就恢复）。
      const noSnap = ev.shiftKey;
      // 下限逐帧取（宽度会变、降级阶梯会换变体，冻结在手势开始值会让卡片拖不动）。
      const options = snapOptions(noSnap, mode === "resize" ? el : null, null);
      const candidates = engine.collectCandidates(otherRects, {
        width: options.width,
        height: options.height,
        grid: gridSpec(noSnap),
      });
      let res;

      if (mode === "resize") {
        const origin = startRects[0].rect;
        res = engine.placeResize(
          { x: origin.x, y: origin.y, w: origin.w + dx, h: origin.h + dy },
          otherRects,
          candidates,
          options
        );
        // 被「内容最小高度」撑高后可能顶出屏幕底边 → 再夹一次位置（左上不动是常态，
        // 只有装不下时才整体上移）。
        const fitted = engine.constrainMove(res.rect, options);
        applyRect(el, fitted);
        updateSizeBadge(badge, fitted.w, fitted.h, snapNote(res));
      } else {
        res = engine.placeMove(
          { x: startBox.x + dx, y: startBox.y + dy, w: startBox.w, h: startBox.h },
          otherRects,
          candidates,
          options
        );
        const offX = res.rect.x - startBox.x;
        const offY = res.rect.y - startBox.y;
        startRects.forEach(function (item) {
          applyRect(item.el, {
            x: item.rect.x + offX,
            y: item.rect.y + offY,
            w: item.rect.w,
            h: item.rect.h,
          });
        });
      }

      changed = changed || Math.abs(res.rect.x - startBox.x) > 0.5 ||
        Math.abs(res.rect.y - startBox.y) > 0.5 ||
        Math.abs(res.rect.w - startBox.w) > 0.5 ||
        Math.abs(res.rect.h - startBox.h) > 0.5;
      renderGuides(res);

      if (ev.cancelable) {
        ev.preventDefault();
      }
    };

    // 手势收尾必须**幂等 + 多路触发**：只靠遮罩自己的 pointerup 不够稳
    // （指针捕获失败 / 在窗口外松手 / 进了 iframe → pointerup 丢失 → 遮罩泄漏，卡片悬停跟手）。
    // 兜底：window 捕获段的 pointerup/pointercancel、窗口失焦、指针捕获丢失，全都能收尾。
    let finished = false;
    const onUp = function () {
      if (finished) return;
      finished = true;
      overlay.removeEventListener("pointermove", onMove);
      overlay.removeEventListener("pointerup", onUp);
      overlay.removeEventListener("pointercancel", onUp);
      overlay.removeEventListener("lostpointercapture", onUp);
      window.removeEventListener("pointerup", onUp, true);
      window.removeEventListener("pointercancel", onUp, true);
      window.removeEventListener("blur", onUp);
      if (overlay.parentNode) {
        overlay.parentNode.removeChild(overlay);
      }
      if (badge && badge.parentNode) {
        badge.parentNode.removeChild(badge);
      }
      clearGuides();
      el.style.zIndex = "";
      document.body.classList.remove("sm-dragging");
      if (!dragging) {
        // 没位移 = 点击：只处理选择（修饰键点击的增减选推迟到这里，拖动时永不触发）。
        if (onClickOnly) onClickOnly();
      } else if (changed) {
        commitUndo(null);
      }
      refreshNumeric();
    };

    overlay.addEventListener("pointermove", onMove);
    overlay.addEventListener("pointerup", onUp);
    overlay.addEventListener("pointercancel", onUp);
    overlay.addEventListener("lostpointercapture", onUp);
    window.addEventListener("pointerup", onUp, true);
    window.addEventListener("pointercancel", onUp, true);
    window.addEventListener("blur", onUp);

    // 把后续事件全部交给遮罩（即使指针跑出窗口或进了 iframe）。
    try {
      overlay.setPointerCapture(event.pointerId);
    } catch (err) {
      // 合成事件 / 某些环境不支持指针捕获：忽略，事件仍然会在遮罩上触发。
    }

    document.body.classList.add("sm-dragging");
    el.style.zIndex = "1000";
    event.preventDefault();
    event.stopPropagation();
  }

  /// 缩放时显示当前尺寸（调大小有了数字反馈，不再是盲调）。
  function createSizeBadge(el) {
    const badge = document.createElement("div");
    badge.className = "sm-size-badge";
    badge.setAttribute("aria-hidden", "true");
    el.appendChild(badge);
    return badge;
  }

  function updateSizeBadge(badge, width, height, note) {
    if (!badge) return;
    badge.textContent = Math.round(width) + " × " + Math.round(height) + (note || "");
  }

  /// 让一张卡片可拖动 + 可缩放（编辑模式）。
  ///
  /// 监听器**只挂一次**（`editableWired`）：进出编辑模式只切类/重建手柄，不重复 addEventListener。
  /// 真机事故（2026-11-29）：旧实现在每次进入编辑模式都 addEventListener → 重进后一次按下触发两次
  /// beginDrag → 两个遮罩抢指针捕获，pointerup 只收掉一个，漏掉的把卡片永久粘在鼠标上（悬停即跟手）。
  function makeEditable(el) {
    if (!editableWired.has(el)) {
      editableWired.add(el);
      wireEditable(el);
    }
    if (!el.querySelector(".sm-resize")) {
      el.appendChild(createResizeHandle(el));
    }
    if (el !== wallpaperEl && el.classList && el.classList.contains("plugin")) {
      if (!el.querySelector(".sm-card-remove")) {
        el.appendChild(createRemoveButton(el));
      }
    }
    el.classList.add("sm-editable");
  }

  /// 一次性的拖拽接线（卡片本体：移动 + 选择分流）。手柄是重建的，对比用类名而非元素引用。
  function wireEditable(el) {
    el.addEventListener(
      "pointerdown",
      function (e) {
        if (!editMode) return;
        // 缩放手柄与右上角移除按钮走自己的逻辑，不触发拖拽/选择。
        if (e.target.closest && (e.target.closest(".sm-resize") || e.target.closest(".sm-card-remove"))) {
          return;
        }
        e.preventDefault();
        e.stopPropagation();
        if (e.ctrlKey || e.shiftKey) {
          // 修饰键手势先分流：点击 = 增/减选；拖动 = 移动（Shift 同时禁吸附）。
          beginDrag(el, e, "move", function () {
            updateSelectionOnPointerDown(el, e);
          });
          return;
        }
        updateSelectionOnPointerDown(el, e);
        beginDrag(el, e, "move");
      },
      true
    );
  }

  function createRemoveButton(el) {
    const id = idForEl(el);
    const name = (el.getAttribute("aria-label") || id || "插件").trim();
    const button = document.createElement("button");
    button.type = "button";
    button.className = "sm-card-remove";
    button.title = "移除「" + name + "」（取消启用）";
    button.setAttribute("aria-label", "移除「" + name + "」");

    const icon = document.createElement("span");
    icon.className = "sm-icon";
    icon.setAttribute("aria-hidden", "true");
    // Segoe Fluent Icons ChromeClose（E711，已在 tools/design/icon-glyphs.json 渲染验证）。
    icon.textContent = "\uE711";
    button.appendChild(icon);

    button.addEventListener("pointerdown", function (e) {
      // 只阻断冒泡（不让卡片开始拖拽），**不** preventDefault —— 否则某些引擎会连 click 一起吞掉。
      e.stopPropagation();
    });
    button.addEventListener("click", function (e) {
      e.preventDefault();
      e.stopPropagation();
      if (id) removePluginCard(id);
    });
    return button;
  }

  function removePluginCard(id) {
    if (!id || removingIds.has(id)) return;
    removingIds.add(id);
    window.ScreenMate.bridge
      .call("plugins.setEnabled", { pluginId: id, enabled: false })
      .then(function () {
        // 明确禁用成功 → 这个插件的位置不再保留（以后再加回来重新找空位）。
        // 注意：只在「禁用确实成功」时才删 —— 清单里少一个 id 也可能是加载失败 / 刷新竞态，
        // 那时候删了就等于悄悄弄丢用户摆好的位置。
        if (layout && Array.isArray(layout.items)) {
          layout.items = layout.items.filter(function (item) {
            return item.id !== id;
          });
        }
      })
      .catch(function (err) {
        console.error("移除插件失败：" + id, err);
      })
      .finally(function () {
        removingIds.delete(id);
      });
  }

  function createResizeHandle(el) {
    const handle = document.createElement("div");
    handle.className = "sm-resize";
    handle.title = "拖动可调整大小";
    handle.addEventListener(
      "pointerdown",
      function (e) {
        if (!editMode) return;
        e.preventDefault();
        e.stopPropagation();
        beginDrag(el, e, "resize");
      },
      true
    );
    return handle;
  }

  function makeNotEditable(el) {
    el.classList.remove("sm-editable");
    el.classList.remove("sm-selected");
    const handle = el.querySelector(".sm-resize");
    if (handle) handle.remove();
    const removeBtn = el.querySelector(".sm-card-remove");
    if (removeBtn) removeBtn.remove();
    const hint = el.querySelector(".sm-overflow-hint");
    if (hint) hint.remove();
  }

  // ---- 撤销 / 重做 ------------------------------------------------------------

  /// 当前全部布局元素的像素矩形快照。
  function snapshot() {
    const items = [];
    layoutElements().forEach(function (el, id) {
      const r = rectOf(el);
      items.push({ id: id, x: r.x, y: r.y, w: r.w, h: r.h });
    });
    return items;
  }

  function applySnapshot(items) {
    items.forEach(function (item) {
      const el = item.id === WALLPAPER_ID ? wallpaperEl : cards.get(item.id);
      if (el) applyRect(el, item);
    });
    updateOverflowHints();
  }

  function resetUndo() {
    if (!undoStack) undoStack = new engine.UndoStack();
    undoStack.init(snapshot());
    refreshUndoButtons();
  }

  /// coalesceKey：连续微调（"nudge"）在 500ms 内合并成一步撤销。
  function commitUndo(coalesceKey) {
    if (!undoStack) return;
    undoStack.commit(snapshot(), coalesceKey || null, Date.now());
    refreshUndoButtons();
  }

  function undo() {
    if (!undoStack) return;
    const state = undoStack.undo();
    if (!state) return;
    applySnapshot(state);
    refreshSelectionUI();
  }

  function redo() {
    if (!undoStack) return;
    const state = undoStack.redo();
    if (!state) return;
    applySnapshot(state);
    refreshSelectionUI();
  }

  function refreshUndoButtons() {
    if (undoButton) undoButton.disabled = !(undoStack && undoStack.canUndo());
    if (redoButton) redoButton.disabled = !(undoStack && undoStack.canRedo());
  }

  // ---- 微调与数值面板 ----------------------------------------------------------

  /// 方向键微调：整组一起动（包围盒 clamp，组内相对位置不变）。
  function nudgeSelection(dx, dy) {
    const els = selectedEls();
    if (!els.length) return;
    const rects = els.map(rectOf);
    const box = engine.bbox(rects);
    const moved = engine.constrainMove(
      { x: box.x + dx, y: box.y + dy, w: box.w, h: box.h },
      snapOptions()
    );
    const offX = moved.x - box.x;
    const offY = moved.y - box.y;
    els.forEach(function (el, i) {
      applyRect(el, { x: rects[i].x + offX, y: rects[i].y + offY, w: rects[i].w, h: rects[i].h });
    });
    commitUndo("nudge");
    refreshNumeric();
  }

  function buildNumericPanel(parent) {
    numericPanel = document.createElement("div");
    numericPanel.className = "sm-numeric";
    numericPanel.style.display = "none";
    [["x", "X"], ["y", "Y"], ["w", "宽"], ["h", "高"]].forEach(function (pair) {
      const label = document.createElement("label");
      label.textContent = pair[1];
      const input = document.createElement("input");
      input.type = "number";
      input.step = "1";
      input.dataset.axis = pair[0];
      input.setAttribute("aria-label", ({ x: "X 位置", y: "Y 位置", w: "宽度", h: "高度" })[pair[0]] + "（像素）");
      input.addEventListener("keydown", function (e) {
        if (e.key === "Enter") {
          applyNumeric();
          e.preventDefault();
        }
        // 数值输入时不触发全局快捷键（微调/撤销）。
        e.stopPropagation();
      });
      input.addEventListener("blur", applyNumeric);
      label.appendChild(input);
      numericPanel.appendChild(label);
    });
    parent.appendChild(numericPanel);
  }

  function refreshNumeric() {
    updateOverflowHints();
    if (!numericPanel) return;
    const els = selectedEls();
    const wallpaperSelected = selection.size === 1 && selection.has(WALLPAPER_ID);
    if (els.length !== 1 || wallpaperSelected) {
      numericPanel.style.display = "none";
      return;
    }
    const r = rectOf(els[0]);
    numericPanel.style.display = "";
    numericPanel.querySelectorAll("input").forEach(function (input) {
      const axis = input.dataset.axis;
      input.value = Math.round(axis === "x" ? r.x : axis === "y" ? r.y : axis === "w" ? r.w : r.h);
    });
  }

  function applyNumeric() {
    if (!numericPanel || numericPanel.style.display === "none") return;
    const els = selectedEls();
    if (els.length !== 1) return;
    const values = {};
    let invalid = false;
    numericPanel.querySelectorAll("input").forEach(function (input) {
      values[input.dataset.axis] = parseFloat(input.value);
      if (!isFinite(values[input.dataset.axis])) invalid = true; // 非法输入 → 整体放弃
    });
    if (invalid) return;

    const before = rectOf(els[0]);
    const raw = {
      x: values.x,
      y: values.y,
      w: values.w,
      h: values.h,
    };
    const options = snapOptions(false, els[0]);
    // 先按缩放下限（manifest minSize，见 engine.resizeFloor）/ 画布夹尺寸（左上不动），再夹位置。
    const sized = engine.constrainResize(raw, options);
    const placed = engine.constrainMove(sized, options);
    if (Math.abs(placed.x - before.x) < 0.5 && Math.abs(placed.y - before.y) < 0.5 &&
        Math.abs(placed.w - before.w) < 0.5 && Math.abs(placed.h - before.h) < 0.5) {
      refreshNumeric();
      return;
    }
    applyRect(els[0], placed);
    commitUndo(null);
    refreshNumeric();
  }

  // ---- 对齐 / 分布 -------------------------------------------------------------

  function runAlign(mode) {
    const els = selectedEls();
    if (els.length < 2) return;
    const rects = els.map(rectOf);
    const next = engine.alignRects(rects, mode);
    els.forEach(function (el, i) { applyRect(el, next[i]); });
    commitUndo(null);
    refreshNumeric();
  }

  function runMatchSize(axis) {
    const els = selectedEls();
    if (els.length < 2) return;
    const rects = els.map(rectOf);
    // key object = 最后选中的那张（Set 保序）。
    const next = engine.matchSize(rects, rects.length - 1, axis);
    els.forEach(function (el, i) {
      // 每张卡片按**自己的缩放下限**夹（等高不能把别的卡片压到它的下限以下）。
      const options = snapOptions(false, el);
      applyRect(el, engine.constrainMove(engine.constrainResize(next[i], options), options));
    });
    commitUndo(null);
    refreshNumeric();
  }

  function runDistribute(axis) {
    const els = selectedEls();
    if (els.length < 3) return;
    const rects = els.map(rectOf);
    const next = engine.distributeRects(rects, axis);
    els.forEach(function (el, i) { applyRect(el, next[i]); });
    commitUndo(null);
    refreshNumeric();
  }

  /// 自动整理（docs/design/23 §4.7）：统一外边距 / 卡片间距、对齐行列；浮层不动。
  /// 纯算法在 layout-engine.js 的 tidyLayout（有单测）；这里只做 DOM 胶水。
  function runAutoTidy() {
    const entries = [];
    cards.forEach(function (el, id) {
      if (!el) return;
      const r = rectOf(el);
      if (r.w <= 0 || r.h <= 0) return;
      entries.push({ id: id, el: el, rect: r });
    });
    if (entries.length < 2) return;

    const next = engine.tidyLayout(
      entries.map(function (entry) { return entry.rect; }),
      { width: surfaceWidth(), height: surfaceHeight() }
    );

    let changed = false;
    entries.forEach(function (entry, i) {
      const r = next[i];
      if (!r) return;
      const cur = entry.rect;
      if (
        Math.abs(r.x - cur.x) > 0.5 || Math.abs(r.y - cur.y) > 0.5 ||
        Math.abs(r.w - cur.w) > 0.5 || Math.abs(r.h - cur.h) > 0.5
      ) {
        applyRect(entry.el, r);
        changed = true;
      }
    });
    if (!changed) return;

    commitUndo(null);
    refreshNumeric();
    if (window.ScreenEffects) window.ScreenEffects.refresh();
  }

  // ---- 工具条 ----------------------------------------------------------------

  function makeButton(text, title, onClick, glyph) {
    const button = document.createElement("button");
    button.type = "button";

    if (glyph) {
      // 图标按钮：字形 + 可访问名（aria-label）；字形本身对读屏隐藏（docs/design/40 §4 / §9）。
      const icon = document.createElement("span");
      icon.className = "sm-icon";
      icon.setAttribute("aria-hidden", "true");
      icon.textContent = glyph;
      button.appendChild(icon);
      button.classList.add("sm-icon-button");
      button.setAttribute("aria-label", title || text);
    } else {
      button.textContent = text;
    }

    if (title) button.title = title;
    button.addEventListener("click", onClick);
    return button;
  }

  function makeToggleButton(text, title, getOn, toggle) {
    const button = makeButton(text, title, function () {
      toggle();
      const on = getOn();
      button.classList.toggle("sm-on", on);
      button.setAttribute("aria-pressed", String(on));
      pushPrefs();
    });
    const on = getOn();
    button.classList.toggle("sm-on", on);
    button.setAttribute("aria-pressed", String(on));
    return button;
  }

  function buildLayoutBar() {
    if (layoutBar) return;

    layoutBar = document.createElement("div");
    layoutBar.className = "sm-layout-bar";
    layoutBar.setAttribute("role", "toolbar");
    layoutBar.setAttribute("aria-label", "布局编辑工具条");

    // 行 1：网格 / 吸附 / 密度 | 对齐分布（多选时出现） | 撤销重做 | 保存取消重置
    const row = document.createElement("div");
    row.className = "sm-bar-row";

    row.appendChild(makeToggleButton("网格", "显示/隐藏网格底纹（网格线吸附随显隐一起开关）",
      function () { return prefs.gridVisible; },
      function () {
        prefs.gridVisible = !prefs.gridVisible;
        ensureGridOverlay();
      }));

    row.appendChild(makeToggleButton("吸附", "开启/关闭全部吸附（拖动时按住 Shift 临时关闭）",
      function () { return prefs.snapEnabled; },
      function () { prefs.snapEnabled = !prefs.snapEnabled; }));

    const densityBox = document.createElement("div");
    densityBox.className = "sm-density";
    densityBox.setAttribute("role", "group");
    densityBox.setAttribute("aria-label", "网格密度");
    [["coarse", "稀"], ["normal", "标"], ["fine", "密"]].forEach(function (pair) {
      const button = makeButton(pair[1], "网格密度：" + pair[0], function () {
        prefs.density = pair[0];
        ensureGridOverlay();
        densityBox.querySelectorAll("button").forEach(function (b) {
          const isOn = b === button;
          b.classList.toggle("sm-on", isOn);
          b.setAttribute("aria-pressed", String(isOn));
        });
        pushPrefs();
      });
      button.classList.toggle("sm-on", prefs.density === pair[0]);
      button.setAttribute("aria-pressed", String(prefs.density === pair[0]));
      densityBox.appendChild(button);
    });
    row.appendChild(densityBox);

    row.appendChild(document.createElement("span")).className = "sm-bar-sep";

    alignGroup = document.createElement("div");
    alignGroup.className = "sm-align-group";
    alignGroup.setAttribute("role", "group");
    alignGroup.setAttribute("aria-label", "对齐与分布");
    // 文字按钮（不用符号字符当图标 —— 宿主 chrome 只用 Segoe Fluent Icons 字形或文字）。
    [
      ["左对齐", "左对齐", function () { runAlign("left"); }],
      ["水平居中", "水平居中对齐", function () { runAlign("centerX"); }],
      ["右对齐", "右对齐", function () { runAlign("right"); }],
      ["等宽", "等宽（同最后选中者）", function () { runMatchSize("x"); }],
      ["顶对齐", "上对齐", function () { runAlign("top"); }],
      ["垂直居中", "垂直居中对齐", function () { runAlign("centerY"); }],
      ["底对齐", "下对齐", function () { runAlign("bottom"); }],
      ["等高", "等高（同最后选中者）", function () { runMatchSize("y"); }],
      ["水平等距", "水平等距分布（≥3 张）", function () { runDistribute("x"); }],
      ["垂直等距", "垂直等距分布（≥3 张）", function () { runDistribute("y"); }],
    ].forEach(function (item) {
      alignGroup.appendChild(makeButton(item[0], item[1], item[2]));
    });
    alignGroup.style.display = "none";
    row.appendChild(alignGroup);

    row.appendChild(document.createElement("span")).className = "sm-bar-sep";

    // 撤销 / 重做用已渲染验证的 Segoe Fluent Icons 字形（E7A7 / E7A6）+ aria-label。
    undoButton = makeButton("撤销", "撤销（Ctrl+Z）", undo, "\uE7A7");
    redoButton = makeButton("重做", "重做（Ctrl+Shift+Z）", redo, "\uE7A6");
    row.appendChild(undoButton);
    row.appendChild(redoButton);

    row.appendChild(document.createElement("span")).className = "sm-bar-sep";
    row.appendChild(makeButton("自动整理", "自动整理：统一外边距与卡片间距，对齐行列（可撤销）", function () {
      runAutoTidy();
    }));

    const spacer = document.createElement("span");
    spacer.className = "sm-bar-spacer";
    row.appendChild(spacer);

    addPluginButton = makeButton("添加插件", "选择已安装但未启用的插件添加到副屏", function () {
      if (addPluginPopover) closeAddPluginPopover();
      else openAddPluginPopover();
    });
    addPluginButton.setAttribute("aria-haspopup", "dialog");
    addPluginButton.setAttribute("aria-expanded", "false");
    row.appendChild(addPluginButton);

    row.appendChild(makeButton("保存布局", "", function () { saveLayout(); }));
    row.appendChild(makeButton("取消", "", function () {
      window.ScreenMate.bridge.call("layout.cancel", {}).catch(function () {});
    }));
    row.appendChild(makeButton("重置为网格", "", function () {
      window.ScreenMate.bridge.call("layout.reset", {}).catch(function () {});
    }));
    layoutBar.appendChild(row);

    // 行 2：提示 + 数值面板（单选时出现）
    const foot = document.createElement("div");
    foot.className = "sm-bar-row sm-bar-foot";
    const hint = document.createElement("span");
    hint.className = "sm-layout-hint";
    hint.textContent = "拖动卡片移动，右下角手柄调整大小，右上角叉号移除；Ctrl/Shift+点击多选，方向键微调，Shift+拖动不吸附";
    foot.appendChild(hint);
    buildNumericPanel(foot);
    layoutBar.appendChild(foot);

    document.body.appendChild(layoutBar);
  }

  function openAddPluginPopover() {
    if (!layoutBar || addPluginPopover) return;

    addPluginPopover = document.createElement("div");
    addPluginPopover.className = "sm-add-plugin-popover";
    addPluginPopover.setAttribute("role", "dialog");
    addPluginPopover.setAttribute("aria-label", "添加插件");

    const head = document.createElement("div");
    head.className = "sm-add-plugin-head";
    const title = document.createElement("span");
    title.className = "sm-add-plugin-title";
    title.textContent = "添加插件";
    head.appendChild(title);

    const closeBtn = document.createElement("button");
    closeBtn.type = "button";
    closeBtn.className = "sm-add-plugin-close";
    closeBtn.title = "关闭";
    closeBtn.setAttribute("aria-label", "关闭添加插件面板");
    const closeIcon = document.createElement("span");
    closeIcon.className = "sm-icon";
    closeIcon.setAttribute("aria-hidden", "true");
    closeIcon.textContent = "\uE711";
    closeBtn.appendChild(closeIcon);
    closeBtn.addEventListener("click", function () {
      closeAddPluginPopover();
    });
    head.appendChild(closeBtn);
    addPluginPopover.appendChild(head);

    addPluginList = document.createElement("div");
    addPluginList.className = "sm-add-plugin-list";
    addPluginPopover.appendChild(addPluginList);

    const foot = document.createElement("div");
    foot.className = "sm-add-plugin-foot";
    const footHint = document.createElement("span");
    footHint.className = "sm-add-plugin-foot-hint";
    footHint.textContent = "添加后立即启用，设置 → 插件同步更新";
    foot.appendChild(footHint);
    const doneBtn = document.createElement("button");
    doneBtn.type = "button";
    doneBtn.textContent = "完成";
    doneBtn.addEventListener("click", function () {
      closeAddPluginPopover();
    });
    foot.appendChild(doneBtn);
    addPluginPopover.appendChild(foot);

    layoutBar.appendChild(addPluginPopover);
    if (addPluginButton) {
      addPluginButton.classList.add("sm-on");
      addPluginButton.setAttribute("aria-expanded", "true");
    }

    document.addEventListener("pointerdown", onOutsideAddPluginPointerDown, true);
    refreshAddPluginPopover();
  }

  function closeAddPluginPopover() {
    addPluginRequestSeq++;
    if (addPluginPopover && addPluginPopover.parentNode) {
      addPluginPopover.parentNode.removeChild(addPluginPopover);
    }
    addPluginPopover = null;
    addPluginList = null;
    if (addPluginButton) {
      addPluginButton.classList.remove("sm-on");
      addPluginButton.setAttribute("aria-expanded", "false");
    }
    document.removeEventListener("pointerdown", onOutsideAddPluginPointerDown, true);
  }

  function onOutsideAddPluginPointerDown(e) {
    if (!addPluginPopover) return;
    if (addPluginPopover.contains(e.target)) return;
    if (addPluginButton && addPluginButton.contains(e.target)) return;
    closeAddPluginPopover();
  }

  function renderAddPluginMessage(text) {
    if (!addPluginList) return;
    addPluginList.innerHTML = "";
    const msg = document.createElement("div");
    msg.className = "sm-add-plugin-empty";
    msg.textContent = text;
    addPluginList.appendChild(msg);
  }

  function refreshAddPluginPopover() {
    if (!addPluginPopover || !addPluginList) return;
    const seq = ++addPluginRequestSeq;
    renderAddPluginMessage("正在加载…");

    window.ScreenMate.bridge
      .call("plugins.listAvailable", {})
      .then(function (items) {
        if (seq !== addPluginRequestSeq || !addPluginList) return;
        const list = Array.isArray(items) ? items : [];
        addPluginList.innerHTML = "";

        if (list.length === 0) {
          const empty = document.createElement("div");
          empty.className = "sm-add-plugin-empty";
          const title = document.createElement("div");
          title.className = "sm-add-plugin-empty-title";
          title.textContent = "没有可添加的插件";
          const desc = document.createElement("div");
          desc.className = "sm-add-plugin-empty-desc";
          desc.textContent = "所有已安装的插件都已显示在副屏上。想装新插件可以去「设置 → 插件」。";
          empty.appendChild(title);
          empty.appendChild(desc);
          addPluginList.appendChild(empty);
          return;
        }

        list.forEach(function (item) {
          if (!item || !item.id) return;
          addPluginList.appendChild(buildAddPluginRow(item));
        });
      })
      .catch(function (err) {
        if (seq !== addPluginRequestSeq || !addPluginList) return;
        console.error("加载可添加插件失败", err);
        renderAddPluginMessage("加载失败，请稍后重试。");
      });
  }

  function buildAddPluginRow(item) {
    const row = document.createElement("div");
    row.className = "sm-add-plugin-row";

    const badge = document.createElement("span");
    badge.className = "sm-add-plugin-badge";
    badge.setAttribute("aria-hidden", "true");
    if (item.iconGlyph) {
      const glyph = document.createElement("span");
      glyph.className = "sm-icon";
      glyph.textContent = String.fromCharCode(parseInt(item.iconGlyph, 16));
      badge.appendChild(glyph);
    } else {
      badge.textContent = item.icon || (item.name || item.id || "?").slice(0, 1);
    }
    row.appendChild(badge);

    const info = document.createElement("div");
    info.className = "sm-add-plugin-info";
    const name = document.createElement("span");
    name.className = "sm-add-plugin-name";
    name.textContent = item.name || item.id;
    info.appendChild(name);
    if (item.description) {
      const desc = document.createElement("span");
      desc.className = "sm-add-plugin-desc";
      desc.textContent = item.description;
      desc.title = item.description;
      info.appendChild(desc);
    }
    row.appendChild(info);

    const addBtn = document.createElement("button");
    addBtn.type = "button";
    addBtn.textContent = "添加";
    addBtn.disabled = addingIds.has(item.id);
    addBtn.setAttribute("aria-label", "添加「" + (item.name || item.id) + "」");
    addBtn.addEventListener("click", function () {
      addPluginCard(item.id, addBtn);
    });
    row.appendChild(addBtn);
    return row;
  }

  function addPluginCard(id, button) {
    if (!id || addingIds.has(id)) return;
    addingIds.add(id);
    if (button) button.disabled = true;

    window.ScreenMate.bridge
      .call("plugins.setEnabled", { pluginId: id, enabled: true })
      .then(function () {
        if (addPluginPopover) refreshAddPluginPopover();
      })
      .catch(function (err) {
        console.error("添加插件失败：" + id, err);
        if (button) button.disabled = false;
      })
      .finally(function () {
        addingIds.delete(id);
      });
  }

  function removeLayoutBar() {
    closeAddPluginPopover();
    if (layoutBar && layoutBar.parentNode) layoutBar.parentNode.removeChild(layoutBar);
    layoutBar = null;
    alignGroup = null;
    numericPanel = null;
    undoButton = null;
    redoButton = null;
    addPluginButton = null;
  }

  /// 工具条改动回传宿主持久化（编辑辅助偏好，不进布局数据）。
  function pushPrefs() {
    window.ScreenMate.bridge
      .call("layout.prefs", {
        gridVisible: prefs.gridVisible,
        snapEnabled: prefs.snapEnabled,
        density: prefs.density,
      })
      .catch(function () {
        // 宿主桥不可用（纯前端预览）：忽略，偏好仅本次会话生效。
      });
  }

  // ---- 保存 / 进出编辑模式 -----------------------------------------------------

  function collectLayoutItems() {
    const items = [];
    layoutElements().forEach(function (el, id) {
      const rect = el.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return;
      const w = Math.min(rect.width / surfaceWidth(), 1);
      const h = Math.min(rect.height / surfaceHeight(), 1);
      items.push({
        id: id,
        x: Math.min(Math.max(0, rect.left / surfaceWidth()), 1 - w),
        y: Math.min(Math.max(0, rect.top / surfaceHeight()), 1 - h),
        w: w,
        h: h,
      });
    });
    return items;
  }

  function saveLayout() {
    const items = collectLayoutItems();
    window.ScreenMate.bridge.call("layout.save", { items: items }).catch(function () {});
  }

  function applyPrefs(payload) {
    if (!payload) return;
    if (typeof payload.gridVisible === "boolean") prefs.gridVisible = payload.gridVisible;
    if (typeof payload.snapEnabled === "boolean") prefs.snapEnabled = payload.snapEnabled;
    if (payload.density && engine.DENSITY_PRESETS[payload.density]) prefs.density = payload.density;
  }

  function enterEditMode(payload) {
    if (editMode) return;
    editMode = true;
    applyPrefs(payload);
    document.body.classList.add("sm-editing");

    ensureGridOverlay();
    ensureGuideLayer();

    // 没有自由布局时，先把当前网格的实测矩形当作初始布局（所见即所得）。
    // 插件还没加载完就先记着，等齐了再量（否则量到的是半成品网格）。
    if (layout.mode !== "free" || !layout.items.length) {
      layout.mode = "free";
      if (loadedPlugins >= expectedPlugins && expectedPlugins > 0) {
        layout.items = measureCards();
        applyLayout();
        resetUndo();
      } else {
        pendingMeasure = true;
      }
    } else {
      applyLayout();
      resetUndo();
    }

    cards.forEach(function (el) {
      makeEditable(el);
    });
    if (wallpaperEl) {
      makeEditable(wallpaperEl);
    }
    buildLayoutBar();
  }

  // 插件全部加载完 && 在等量位置 → 量出网格矩形并切到自由布局。
  function maybeFinishMeasure() {
    if (!editMode || !pendingMeasure) return;
    if (expectedPlugins <= 0 || loadedPlugins < expectedPlugins) return;

    pendingMeasure = false;
    layout.items = measureCards();
    applyLayout();
    layoutElements().forEach(function (el) {
      makeEditable(el);
    });
    resetUndo();
  }

  function exitEditMode() {
    if (!editMode) return;
    editMode = false;
    document.body.classList.remove("sm-editing");

    cards.forEach(function (el) {
      makeNotEditable(el);
    });
    if (wallpaperEl) {
      makeNotEditable(wallpaperEl);
    }
    selection.clear();
    removeLayoutBar();
    removeGridOverlay();
    removeGuideLayer();
    undoStack = null;

    // 回到宿主保存的那份布局（保存 / 取消 / 重置之后由宿主重写 layout.json）。
    loadLayoutData();
  }

  window.ScreenMate.on("layoutEditMode", function (payload) {
    const enabled = !!(payload && payload.enabled);
    if (enabled) enterEditMode(payload);
    else exitEditMode();
  });

  // ---- 键盘：多选 / 微调 / 撤销 ------------------------------------------------

  function isTextInput(target) {
    if (!target) return false;
    const tag = target.tagName;
    return tag === "INPUT" || tag === "TEXTAREA" || target.isContentEditable;
  }

  window.addEventListener("keydown", function (e) {
    if (!editMode || isTextInput(e.target)) return;

    if ((e.ctrlKey || e.metaKey) && !e.altKey) {
      const key = e.key.toLowerCase();
      if (key === "z") {
        e.preventDefault();
        if (e.shiftKey) redo();
        else undo();
        return;
      }
      if (key === "y") {
        e.preventDefault();
        redo();
        return;
      }
      if (key === "a") {
        e.preventDefault();
        selection.clear();
        cards.forEach(function (_el, id) { selection.add(id); });
        refreshSelectionUI();
        return;
      }
    }

    if (e.key === "Escape") {
      if (addPluginPopover) {
        closeAddPluginPopover();
        return;
      }
      selection.clear();
      refreshSelectionUI();
      return;
    }

    const dirs = {
      ArrowLeft: [-1, 0],
      ArrowRight: [1, 0],
      ArrowUp: [0, -1],
      ArrowDown: [0, 1],
    };
    const dir = dirs[e.key];
    if (!dir) return;
    e.preventDefault();
    // Ctrl+方向键 = 一格网格；Shift = 10px；裸按 = 1px。
    let step = 1;
    if (e.ctrlKey) {
      const preset = engine.DENSITY_PRESETS[prefs.density] || engine.DENSITY_PRESETS.normal;
      step = dir[0] !== 0 ? surfaceWidth() / preset.columns : surfaceHeight() / preset.rows;
    } else if (e.shiftKey) {
      step = 10;
    }
    nudgeSelection(dir[0] * step, dir[1] * step);
  });

  // 副屏分辨率/缩放变化后按比例重新落位。
  window.addEventListener("resize", function () {
    if (!editMode) applyLayout();
    else updateOverflowHints();
    if (window.ScreenEffects) window.ScreenEffects.refresh();
  });

  // 输入模式变化（过界手势）转发给插件（PluginHost 记住状态，新挂载的插件会补发）
  window.ScreenMate.on("inputModeChanged", function (mode) {
    window.PluginHost.setInputMode(mode);
  });

  // 可见性变化：转发给插件 + 暂停托管定时器与动画预算（页面被遮挡时不白烧）。
  window.ScreenMate.on("visibilityChanged", function (visible) {
    window.PluginHost.setPaused(!visible);
    if (window.ScreenEffects) window.ScreenEffects.setPaused(!visible);
    window.PluginHost.setVisible(visible);
  });

  // 电源状态（宿主：电池 / 接通电源切换）：电池供电时动画预算减半。
  window.ScreenMate.on("powerState", function (payload) {
    if (payload && window.ScreenEffects) window.ScreenEffects.setBatteryMode(!!payload.onBattery);
  });

  // 运行时配置（宿主：页面就绪 / 设置保存后推）：列数 + 性能档位。
  window.ScreenMate.on("runtimeConfig", function (payload) {
    if (!payload) return;
    if (typeof payload.columns === "number") {
      columnsParam = payload.columns;
      applyGridColumns(lastCardCount);
    }
    if (payload.performanceTier && window.ScreenEffects) {
      window.ScreenEffects.setTier(payload.performanceTier);
      pushAppearance();
    }
  });

  // 插件清单变化（宿主：插件增删 / 排序 / 设置保存后推）：增量同步，不整页重载。
  window.ScreenMate.on("pluginsChanged", function () {
    refreshPlugins();
  });

  // 布局文件被宿主重写（场景切换 / 重置 / 设置保存）：重新读 layout.json。
  window.ScreenMate.on("layoutChanged", function () {
    if (editMode) return;
    loadLayoutData().then(function () {
      applyLayout();
    });
  });

  // 壁纸层（图片 / 文件夹轮播，宿主推事件）。
  // （视频与网页壁纸 2026-12-12 已删：那时还有页内 <video> / <iframe> 两套分支，见 docs/archive/06-web-wallpaper.md。）
  const wallpaper = wallpaperEl;

  // 壁纸交叉淡化：新图预加载完成后叠一层 .sm-wallpaper-fade 覆盖层淡入，
  // 淡完提交为底图并移除覆盖层（样式与时长 token 在 dashboard.css）。
  // 三条直切豁免：首次上图（没有旧图可淡）、系统「减少动态效果」、预加载失败。
  // 与 dashboard.css 的 --duration-ultra-slow 保持一致（改一处要同步另一处）。
  const WALLPAPER_FADE_MS = 500;
  let wallpaperCurrentUrl = "";
  let wallpaperFadePending = null; // { url, fit, overlay, timer }
  let wallpaperReqSeq = 0;         // 预加载竞态：onload 回来时序号过期就丢弃

  function wallpaperFadeSupported() {
    if (typeof Image === "undefined") return false;
    return !(window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
  }

  function commitWallpaper(url, fit) {
    wallpaperCurrentUrl = url;
    wallpaper.style.backgroundImage = 'url("' + url + '")';
    wallpaper.style.backgroundSize = fit === "contain" ? "contain" : "cover";
  }

  // 提交进行中的淡化（连续切换 / 清空壁纸时先收尾，不叠第二层覆盖）。
  function finishWallpaperFade() {
    const pending = wallpaperFadePending;
    wallpaperFadePending = null;
    if (!pending) return;
    clearTimeout(pending.timer);
    if (pending.overlay && pending.overlay.parentNode) pending.overlay.remove();
    commitWallpaper(pending.url, pending.fit);
  }

  window.ScreenMate.on("wallpaperChanged", function (payload) {
    if (!payload || !payload.url) return;
    if (payload.url === wallpaperCurrentUrl && !wallpaperFadePending) return;
    // 数据侧立即生效（取色作废 / 卡片外观 / 预烤模糊）——只有「画面换图」走淡化。
    // 旧壁纸的取色结果立即作废（新图加载完由 CardBackdrop 的调色板回调补上）。
    wallpaperPalette = null;
    applyCardLook();
    // 预烤模糊纹理（--card-backdrop）+ 智能底色取色：同一次加载里做完。
    if (window.CardBackdrop) window.CardBackdrop.apply(payload.url);

    finishWallpaperFade();
    const seq = ++wallpaperReqSeq;

    const fit = payload.fit === "contain" ? "contain" : "cover";
    if (!wallpaperCurrentUrl || !wallpaperFadeSupported()) {
      commitWallpaper(payload.url, fit);
      return;
    }

    // 预加载新图：失败就直切（壁纸不能因为淡化卡在上一个）。
    const img = new Image();
    img.onerror = function () {
      if (seq !== wallpaperReqSeq) return;
      commitWallpaper(payload.url, fit);
    };
    img.onload = function () {
      if (seq !== wallpaperReqSeq) return; // 预加载期间已被更新的切换取代
      const overlay = document.createElement("div");
      overlay.className = "sm-wallpaper-fade";
      overlay.style.backgroundImage = 'url("' + payload.url + '")';
      overlay.style.backgroundSize = fit;
      wallpaper.appendChild(overlay);
      void overlay.offsetWidth; // 强制回流，让 opacity 过渡从 0 起步
      overlay.style.opacity = "1";
      const pending = { url: payload.url, fit: fit, overlay: overlay, timer: 0 };
      wallpaperFadePending = pending;
      pending.timer = setTimeout(function () {
        if (wallpaperFadePending === pending) finishWallpaperFade();
      }, WALLPAPER_FADE_MS + 100);
    };
    img.src = payload.url;
  });
  window.ScreenMate.on("wallpaperCleared", function () {
    finishWallpaperFade();
    wallpaperReqSeq++;
    wallpaperCurrentUrl = "";
    wallpaper.style.backgroundImage = "";
    wallpaperPalette = null;
    applyCardLook();
    if (window.CardBackdrop) window.CardBackdrop.clear();
  });

  // 设置变更：宿主推 { pluginId, settings }，只通知对应插件
  window.ScreenMate.on("settingsChanged", function (payload) {
    if (!payload) return;
    if (payload.pluginId) {
      window.PluginHost.updateSettings(payload.pluginId, payload.settings || {});
    }
  });

  // 先把布局读回来，再加载插件（卡片创建时才能直接按布局落位）。
  // 压测（--perf-probe）现在用宿主临时生成的真实插件目录走同一条加载链路（iframe 隔离也一样）。
  loadLayoutData()
    .then(function () {
      return refreshPlugins();
    })
    .catch(function (err) {
      console.error("插件清单加载失败", err);
    });
})();
