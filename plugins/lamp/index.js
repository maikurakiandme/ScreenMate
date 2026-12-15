// 台灯插件（内置示例，docs/research/10 §4）：
// 用 ctx.light 注册自己的氛围光源 —— 开灯后宿主画光场并照亮附近卡片。
// 插件只能改自己的光源，不能碰别的卡片。
(function () {
const COLORS = { "暖光": "#ffb86b", "中性光": "#ffe8cf", "冷光": "#9fc9ff" };
const INTENSITY = { "柔和": 0.55, "标准": 0.9, "明亮": 1.3 };
const RADIUS = { "近": 260, "中": 420, "远": 640 };

function isOn(value) {
  return value === true || value === "true";
}

function render(ctx, el) {
  const settings = ctx.settings || {};
  const on = isOn(settings.enabled);
  const color = COLORS[settings.color] || COLORS["暖光"];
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

  dispose: function () {
    this.ctx.light.clear();
  },
});
})();
