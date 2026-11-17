// 仪表盘：插件加载与生命周期调度（v1 固定 4 列网格，决议见 docs/design/01-v1-architecture.md）。
// TODO(实现阶段): 插件清单与资源路径由宿主（ScreenMate.Plugins）经 WebMessage 注入；
//                此处仅搭起网格与生命周期骨架。
(function () {
  "use strict";

  const grid = document.getElementById("grid");
  const instances = [];

  // 宿主注入插件清单：[{ id, entry, style, size }]
  const manifest = window.__screenmate_plugins__ || [];

  function loadPlugin(meta) {
    const root = document.createElement("section");
    root.className = "plugin";
    root.id = "plugin-" + meta.id;
    root.style.gridColumn = "span " + Math.min((meta.size && meta.size.w) || 2, 4);
    grid.appendChild(root);

    if (meta.style) {
      const link = document.createElement("link");
      link.rel = "stylesheet";
      link.href = meta.base + meta.style;
      document.head.appendChild(link);
    }

    const script = document.createElement("script");
    script.src = meta.base + meta.entry;
    script.onload = function () {
      const def = window.ScreenMate.plugins[window.ScreenMate.plugins.length - 1];
      if (!def) return;
      const ctx = {
        root: root,
        settings: meta.settings || {},
        size: meta.size || { w: 2, h: 1 },
        bridge: window.ScreenMate.bridge,
      };
      if (def.init) def.init(ctx);
      if (def.start) def.start();
      instances.push({ def: def, ctx: ctx });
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

  manifest.forEach(loadPlugin);
})();
