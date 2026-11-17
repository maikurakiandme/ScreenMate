// 时钟插件（内置示例，契约见 docs/design/02-plugin-api-v1.md）
// 注意：插件脚本要自包含——用 IIFE 包起来，避免顶层 let/const 与其他插件重名冲突。
(function () {
let timer = null;

function render(ctx, el) {
  el.textContent = new Date().toLocaleTimeString([], {
    hour12: !(ctx.settings && ctx.settings.format24h),
  });
}

function startTimer(ctx, el) {
  render(ctx, el);
  timer = setInterval(function () { render(ctx, el); }, 1000);
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = '<div class="clock"></div>';
    this.el = ctx.root.querySelector(".clock");
  },

  start: function () {
    startTimer(this.ctx, this.el);
  },

  onSettingsChanged: function (settings) {
    this.ctx.settings = settings;
    render(this.ctx, this.el);
  },

  onVisibilityChanged: function (visible) {
    if (!visible && timer) {
      clearInterval(timer);
      timer = null;
    } else if (visible && !timer) {
      startTimer(this.ctx, this.el);
    }
  },

  dispose: function () {
    if (timer) {
      clearInterval(timer);
      timer = null;
    }
  },
});
})();
