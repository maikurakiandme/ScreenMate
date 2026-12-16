// 台灯插件（内置示例，docs/research/10 §4 / 规范 docs/design/42）：
// 用 ctx.light 注册自己的氛围光源 —— 开灯后宿主画光场并照亮附近卡片。
// 颜色单一来源 = manifest 的 theme.providers（暖光 / 中性光 / 冷光），JS 里不写颜色字面量。
// 插件只能改自己的光源，不能碰别的卡片。
(function () {
  const COLOR_KEYS = { "暖光": "warm", "中性光": "neutral", "冷光": "cool" };
  const INTENSITY = { "柔和": 0.55, "标准": 0.9, "明亮": 1.3 };
  const RADIUS = { "近": 260, "中": 420, "远": 640 };

  function isOn(value) {
    return value === true || value === "true";
  }

  function colorOf(ctx, label) {
    const providers = (ctx.theme && ctx.theme.providers) || {};
    const hit = providers[COLOR_KEYS[label] || "warm"];
    // 没拿到 manifest 主题时退回宿主 token（不写死颜色）。
    return (hit && hit.accent) || "var(--text-primary)";
  }

  function render(ctx, el) {
    const settings = ctx.settings || {};
    const on = isOn(settings.enabled);
    const color = colorOf(ctx, settings.color);
    const intensity = INTENSITY[settings.brightness] || INTENSITY["标准"];
    const radius = RADIUS[settings.range] || RADIUS["中"];

    el.classList.toggle("lamp-on", on);
    el.setAttribute("aria-label", on ? "台灯已开灯" : "台灯已关灯");

    const orb = el.querySelector(".lamp-orb");
    const glow = el.querySelector(".lamp-glow");
    if (orb) {
      orb.style.background = on ? color : "transparent";
      orb.style.boxShadow = on ? "0 0 16px " + color : "none";
    }
    if (glow) {
      glow.style.background = on
        ? "radial-gradient(circle at 50% 50%, " + color + " 0%, transparent 70%)"
        : "none";
      glow.style.opacity = on ? Math.min(0.85, 0.35 + intensity * 0.35).toFixed(2) : "0";
    }

    const label = el.querySelector(".lamp-state");
    if (label) label.textContent = on ? "已开灯" : "已关灯";

    if (on) {
      ctx.light.set({ color: color, intensity: intensity, radius: radius, falloff: 2.2 });
    } else {
      ctx.light.clear();
    }
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML = [
        '<div class="lamp">',
        '<div class="lamp-glow" aria-hidden="true"></div>',
        '<div class="lamp-orb" aria-hidden="true"></div>',
        '<div class="lamp-state">已关灯</div>',
        "</div>",
      ].join("");
      this.el = ctx.root.querySelector(".lamp");
    },

    start: function () {
      render(this.ctx, this.el);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      render(this.ctx, this.el);
    },

    // 主题（manifest 的 theme 变化，理论上只随版本重挂）：重新渲染一次更稳。
    onAppearanceChanged: function () {
      if (this.el) render(this.ctx, this.el);
    },

    dispose: function () {
      this.ctx.light.clear();
    },
  });
})();
