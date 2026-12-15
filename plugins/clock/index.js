// 时钟插件（内置示例，契约见 docs/design/02-plugin-api-v1.md）
// 注意：插件脚本要自包含——用 IIFE 包起来，避免顶层 let/const 与其他插件重名冲突。
(function () {
function render(ctx, el) {
  el.textContent = new Date().toLocaleTimeString([], {
    hour12: !(ctx.settings && ctx.settings.format24h),
  });
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = '<div class="clock"></div>';
    this.el = ctx.root.querySelector(".clock");
  },

  start: function () {
    render(this.ctx, this.el);
    // 托管定时器：宿主统一调度，页面被遮挡时自动暂停（docs/research/10）。
    this.timer = this.ctx.setInterval(function () { render(this.ctx, this.el); }.bind(this), 1000);
  },

  onSettingsChanged: function (settings) {
    this.ctx.settings = settings;
    render(this.ctx, this.el);
  },

  dispose: function () {
    if (this.timer) {
      this.ctx.clearInterval(this.timer);
      this.timer = null;
    }
  },
});
})();
