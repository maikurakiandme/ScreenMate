// 时钟插件（内置示例，规范见 docs/design/42-plugin-standard.md）。
// 状态全部挂在注册对象实例上（重挂 = 全新实例），定时器用宿主托管版。
(function () {
  function render(ctx, el) {
    el.textContent = new Date().toLocaleTimeString([], {
      hour12: !(ctx.settings && ctx.settings.format24h),
    });
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML = '<div class="clock" role="timer" aria-live="off"></div>';
      this.el = ctx.root.querySelector(".clock");
    },

    start: function () {
      render(this.ctx, this.el);
      this.timer = this.ctx.setInterval(function () {
        render(this.ctx, this.el);
      }.bind(this), 1000);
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
