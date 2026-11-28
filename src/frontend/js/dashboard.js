// 仪表盘：插件加载与生命周期调度 + 副屏布局（拖拽/缩放/保存）。
//
// 布局模型（docs/design/13-cursor-boundary-and-layout.md）：
// - 默认是固定网格（列数由宿主以 URL 参数传入）；
// - 用户在副屏上拖拽过之后进入「自由布局」：每张卡片的位置尺寸按比例（0..1）记录，
//   存到 settings.json，页面从 web-data/layout.json 读回。
(function () {
  "use strict";

  const grid = document.getElementById("grid");
  const wallpaperEl = document.getElementById("wallpaper-layer");
  const instances = [];
  const cards = new Map(); // pluginId -> 卡片元素

  // 壁纸层也参与布局（默认铺满副屏；自由布局下可拖动/缩放）。
  const WALLPAPER_ID = "wallpaper";

  let layout = { mode: "grid", items: [] };
  let editMode = false;
  let layoutBar = null;
  // 编辑模式可能在页面加载完成前就已开启（宿主先发了事件），这里记下来等插件齐了再量位置。
  let pendingMeasure = false;
  let expectedPlugins = 0;
  let loadedPlugins = 0;

  // Alt+点击在 Chromium 里等于「下载链接」。副屏上必须按住 Alt 才能操作，
  // 用户很容易误触下载，所以这里在捕获阶段拦掉（阻止默认行为 + 阻止冒泡）。
  // 网页壁纸是独立文档，拦不到 → 靠 iframe 的 sandbox（不带 allow-downloads）屏蔽。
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

  // 列数由宿主以 URL 参数传入（?columns=4）
  const params = new URLSearchParams(window.location.search);
  const columns = parseInt(params.get("columns") || "4", 10);
  document.documentElement.style.setProperty("--columns", String(columns));

  // 插件清单由宿主写到 web-data/plugins.json，页面自己拉取（启用/禁用变化后重写即可）。
  const MANIFEST_URL = "https://screenmate.data.local/plugins.json";
  const LAYOUT_URL = "https://screenmate.data.local/layout.json";

  function loadPlugin(meta) {
    const root = document.createElement("section");
    root.className = "plugin";
    root.id = "plugin-" + meta.id;
    root.style.gridColumn = "span " + Math.min((meta.size && meta.size.w) || 2, 4);
    grid.appendChild(root);
    cards.set(meta.id, root);

    if (meta.style) {
      const link = document.createElement("link");
      link.rel = "stylesheet";
      link.href = meta.style;
      document.head.appendChild(link);
    }

    const script = document.createElement("script");
    script.src = meta.entry;
    script.onload = function () {
      const def = window.ScreenMate.plugins.find(function (p) { return p.__script === script; });
      loadedPlugins++;
      if (!def) return;
      const ctx = {
        root: root,
        settings: meta.settings || {},
        size: meta.size || { w: 2, h: 1 },
        bridge: window.ScreenMate.bridge.scoped(meta.id),
      };
      if (def.init) def.init(ctx);
      if (def.start) def.start();
      instances.push({ id: meta.id, def: def, ctx: ctx });
      applyCardLayout(meta.id);
      if (editMode) makeEditable(root);
      maybeFinishMeasure();
    };
    script.onerror = function () {
      loadedPlugins++;
      root.textContent = "插件加载失败：" + meta.id;
      maybeFinishMeasure();
    };
    document.body.appendChild(script);
  }

  // ---- 布局（拖拽 / 缩放 / 保存）------------------------------------------------

  // 卡片最小尺寸（CSS 像素）。
  const MIN_CARD_WIDTH = 80;
  const MIN_CARD_HEIGHT = 60;

  function surfaceWidth() {
    return window.innerWidth || 1;
  }

  function surfaceHeight() {
    return window.innerHeight || 1;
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
    layoutElements().forEach(function (_el, id) {
      applyCardLayout(id);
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

  function clampPosition(left, top, width, height) {
    return {
      left: Math.min(Math.max(0, left), Math.max(0, surfaceWidth() - width)),
      top: Math.min(Math.max(0, top), Math.max(0, surfaceHeight() - height)),
    };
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

  /// 统一的拖拽 / 缩放实现。
  /// mode: "move" | "resize"
  function beginDrag(el, event, mode) {
    const startX = event.clientX;
    const startY = event.clientY;
    const rect = el.getBoundingClientRect();
    const originLeft = rect.left;
    const originTop = rect.top;
    const originWidth = rect.width;
    const originHeight = rect.height;

    const overlay = createDragOverlay();
    const badge = mode === "resize" ? createSizeBadge(el) : null;
    let width = originWidth;
    let height = originHeight;

    const onMove = function (ev) {
      const dx = ev.clientX - startX;
      const dy = ev.clientY - startY;

      if (mode === "resize") {
        width = Math.min(
          Math.max(MIN_CARD_WIDTH, originWidth + dx),
          Math.max(MIN_CARD_WIDTH, surfaceWidth() - originLeft)
        );
        height = Math.min(
          Math.max(MIN_CARD_HEIGHT, originHeight + dy),
          Math.max(MIN_CARD_HEIGHT, surfaceHeight() - originTop)
        );
        el.style.width = width + "px";
        el.style.height = height + "px";
        updateSizeBadge(badge, el, width, height);
      } else {
        const pos = clampPosition(
          originLeft + dx,
          originTop + dy,
          el.offsetWidth,
          el.offsetHeight
        );
        el.style.left = pos.left + "px";
        el.style.top = pos.top + "px";
      }

      if (ev.cancelable) {
        ev.preventDefault();
      }
    };

    const onUp = function () {
      overlay.removeEventListener("pointermove", onMove);
      overlay.removeEventListener("pointerup", onUp);
      overlay.removeEventListener("pointercancel", onUp);
      if (overlay.parentNode) {
        overlay.parentNode.removeChild(overlay);
      }
      if (badge && badge.parentNode) {
        badge.parentNode.removeChild(badge);
      }
      el.style.zIndex = "";
      document.body.classList.remove("sm-dragging");
    };

    overlay.addEventListener("pointermove", onMove);
    overlay.addEventListener("pointerup", onUp);
    overlay.addEventListener("pointercancel", onUp);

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
    el.appendChild(badge);
    return badge;
  }

  function updateSizeBadge(badge, el, width, height) {
    if (!badge) return;
    badge.textContent = Math.round(width) + " × " + Math.round(height);
  }

  /// 让一张卡片可拖动 + 可缩放（编辑模式）。
  function makeEditable(el) {
    if (el.classList.contains("sm-editable")) return;
    el.classList.add("sm-editable");

    const handle = document.createElement("div");
    handle.className = "sm-resize";
    handle.title = "拖动可调整大小";
    el.appendChild(handle);

    el.addEventListener(
      "pointerdown",
      function (e) {
        if (!editMode) return;
        // 缩放手柄走自己的逻辑。
        if (e.target === handle) return;
        e.preventDefault();
        e.stopPropagation();
        beginDrag(el, e, "move");
      },
      true
    );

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
  }

  function makeNotEditable(el) {
    el.classList.remove("sm-editable");
    const handle = el.querySelector(".sm-resize");
    if (handle) handle.remove();
  }

  function buildLayoutBar() {
    if (layoutBar) return;

    layoutBar = document.createElement("div");
    layoutBar.className = "sm-layout-bar";

    const buttons = [
      { act: "save", text: "保存布局" },
      { act: "cancel", text: "取消" },
      { act: "reset", text: "重置为网格" },
    ];

    buttons.forEach(function (item) {
      const button = document.createElement("button");
      button.type = "button";
      button.textContent = item.text;
      button.addEventListener("click", function () {
        if (item.act === "save") saveLayout();
        else if (item.act === "cancel") window.ScreenMate.bridge.call("layout.cancel", {});
        else window.ScreenMate.bridge.call("layout.reset", {});
      });
      layoutBar.appendChild(button);
    });

    const hint = document.createElement("span");
    hint.className = "sm-layout-hint";
    hint.textContent = "拖动卡片移动，右下角手柄调整大小";
    layoutBar.appendChild(hint);

    document.body.appendChild(layoutBar);
  }

  function removeLayoutBar() {
    if (layoutBar && layoutBar.parentNode) layoutBar.parentNode.removeChild(layoutBar);
    layoutBar = null;
  }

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
    window.ScreenMate.bridge.call("layout.save", { items: items });
  }

  function enterEditMode() {
    if (editMode) return;
    editMode = true;
    document.body.classList.add("sm-editing");

    // 没有自由布局时，先把当前网格的实测矩形当作初始布局（所见即所得）。
    // 插件还没加载完就先记着，等齐了再量（否则量到的是半成品网格）。
    if (layout.mode !== "free" || !layout.items.length) {
      layout.mode = "free";
      if (loadedPlugins >= expectedPlugins && expectedPlugins > 0) {
        layout.items = measureCards();
        applyLayout();
      } else {
        pendingMeasure = true;
      }
    } else {
      applyLayout();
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
    removeLayoutBar();

    // 回到宿主保存的那份布局（保存 / 取消 / 重置之后由宿主重写 layout.json）。
    loadLayoutData();
  }

  window.ScreenMate.on("layoutEditMode", function (payload) {
    const enabled = !!(payload && payload.enabled);
    if (enabled) enterEditMode();
    else exitEditMode();
  });

  // 副屏分辨率/缩放变化后按比例重新落位。
  window.addEventListener("resize", function () {
    if (!editMode) applyLayout();
  });

  // 输入模式变化（过界手势）转发给插件
  window.ScreenMate.on("inputModeChanged", function (mode) {
    instances.forEach(function (inst) {
      if (inst.def.onInputModeChanged) inst.def.onInputModeChanged(mode);
    });
  });

  // 可见性变化（壁纸/内容切换遮挡）转发给插件，配合后台降频策略
  window.ScreenMate.on("visibilityChanged", function (visible) {
    instances.forEach(function (inst) {
      if (inst.def.onVisibilityChanged) inst.def.onVisibilityChanged(visible);
    });
  });

  // 壁纸层（图片/视频/网页，宿主推事件）。网页壁纸 = 页内 <iframe>（见 docs/design/06-web-wallpaper.md）。
  const wallpaper = wallpaperEl;
  let wallpaperVideo = null;
  let wallpaperFrame = null;
  let inputUnlocked = false;

  function clearWallpaperVideo() {
    if (!wallpaperVideo) return;
    wallpaperVideo.pause();
    wallpaperVideo.remove();
    wallpaperVideo = null;
  }

  function clearWallpaperFrame() {
    if (!wallpaperFrame) return;
    wallpaperFrame.remove();
    wallpaperFrame = null;
  }

  // 锁定态壁纸纯展示（不吃指针），解锁后可与网页交互；插件卡片始终在上层可点。
  window.ScreenMate.on("inputModeChanged", function (mode) {
    inputUnlocked = mode === "unlocked";
    if (wallpaperFrame) {
      wallpaperFrame.style.pointerEvents = inputUnlocked ? "auto" : "none";
    }
  });

  window.ScreenMate.on("wallpaperChanged", function (payload) {
    if (!payload || !payload.url) return;
    clearWallpaperVideo();
    clearWallpaperFrame();

    if (payload.kind === "web") {
      // 网页壁纸：整页 <iframe> 背景层。站点禁止嵌入时会显示空白（浏览器标准行为，见 docs/design/06）。
      wallpaper.style.backgroundImage = "";
      const frame = document.createElement("iframe");
      frame.src = payload.url;
      frame.allow = "autoplay; fullscreen; encrypted-media";
      // sandbox 不带 allow-downloads：屏蔽 Alt+点击触发的下载（Chromium 会把 Alt+点击当下载）。
      // allow-scripts + allow-same-origin：壁纸页里的脚本仍可运行，且本地壁纸（与页面同源）不被降级成独立源。
      frame.setAttribute("sandbox", "allow-scripts allow-same-origin allow-popups");
      frame.style.border = "0";
      frame.style.pointerEvents = inputUnlocked ? "auto" : "none";
      wallpaper.appendChild(frame);
      wallpaperFrame = frame;
      return;
    }

    if (payload.kind === "video") {
      // 视频壁纸：页内 <video> 背景层（系统硬解，选型见 docs/research/04-video-decode-pipeline.md）
      wallpaper.style.backgroundImage = "";
      const video = document.createElement("video");
      video.src = payload.url;
      video.loop = true;
      video.muted = true;
      video.autoplay = true;
      video.playsInline = true;
      video.preload = "auto";
      video.style.objectFit = payload.fit === "contain" ? "contain" : "cover";
      video.addEventListener("canplay", function () {
        const p = video.play();
        if (p && p.catch) p.catch(function () { /* 自动播放被拒时忽略 */ });
      });
      wallpaper.appendChild(video);
      wallpaperVideo = video;
      return;
    }

    wallpaper.style.backgroundImage = 'url("' + payload.url + '")';
    wallpaper.style.backgroundSize = payload.fit === "contain" ? "contain" : "cover";
  });
  window.ScreenMate.on("wallpaperCleared", function () {
    clearWallpaperVideo();
    clearWallpaperFrame();
    wallpaper.style.backgroundImage = "";
  });

  // 设置变更：宿主推 { pluginId, settings }，只通知对应插件
  window.ScreenMate.on("settingsChanged", function (payload) {
    if (!payload) return;
    instances.forEach(function (inst) {
      if (payload.pluginId && payload.pluginId !== inst.id) return;
      inst.ctx.settings = payload.settings || inst.ctx.settings;
      if (inst.def.onSettingsChanged) inst.def.onSettingsChanged(inst.ctx.settings);
    });
  });

  // 先把布局读回来，再加载插件（卡片创建时才能直接按布局落位）。
  loadLayoutData()
    .then(function () {
      return fetch(MANIFEST_URL).then(function (r) { return r.json(); });
    })
    .then(function (manifest) {
      expectedPlugins = manifest.length;
      manifest.forEach(loadPlugin);
    })
    .catch(function (err) {
      console.error("插件清单加载失败", err);
    });
})();
