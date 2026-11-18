// 仪表盘：插件加载与生命周期调度（v1 固定 4 列网格，决议见 docs/design/01-v1-architecture.md）。
// 插件清单由宿主（ScreenMate.App/Hosting/DashboardHost）经 WebMessage 在文档创建时注入。
(function () {
  "use strict";

  const grid = document.getElementById("grid");
  const instances = [];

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

  function loadPlugin(meta) {
    const root = document.createElement("section");
    root.className = "plugin";
    root.id = "plugin-" + meta.id;
    root.style.gridColumn = "span " + Math.min((meta.size && meta.size.w) || 2, 4);
    grid.appendChild(root);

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
    };
    script.onerror = function () {
      root.textContent = "插件加载失败：" + meta.id;
    };
    document.body.appendChild(script);
  }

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
  const wallpaper = document.getElementById("wallpaper-layer");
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

  fetch(MANIFEST_URL)
    .then(function (r) { return r.json(); })
    .then(function (manifest) {
      manifest.forEach(loadPlugin);
    })
    .catch(function (err) {
      console.error("插件清单加载失败", err);
    });
})();
