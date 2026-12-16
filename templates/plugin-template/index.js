// 插件模板（规范见 docs/design/42-plugin-standard.md）。
// 要点：
//   1) 生命周期：init(ctx) 建 DOM → start() 起定时器 → dispose() 清理；
//   2) 定时器用托管版 ctx.setInterval（页面被遮挡时宿主自动暂停、恢复后不补跑）；
//   3) 状态挂在注册对象上（重挂 = 全新实例）；设置里的文字转义后再拼 HTML；
//   4) 颜色只用 style.css 里的设计 token（不写颜色字面量）。
(function () {
  function escapeHtml(text) {
    return String(text == null ? "" : text)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function render(ctx, el) {
    const settings = ctx.settings || {};
    const text = (settings.text || "你好，ScreenMate").toString();
    el.innerHTML = '<div class="my-plugin-line">' + escapeHtml(text) + "</div>";
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML = '<div class="my-plugin"></div>';
      this.el = ctx.root.querySelector(".my-plugin");
    },

    start: function () {
      render(this.ctx, this.el);
      this.timer = this.ctx.setInterval(function () {
        render(this.ctx, this.el);
      }.bind(this), 60000);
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
