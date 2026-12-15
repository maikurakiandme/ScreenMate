// 插件模板：复制这个文件夹 → 改 manifest.json 里的 id / name → 在 ScreenMate 设置里「导入插件…」。
// 三个要点：
//   1) 脚本由宿主包在独立作用域里执行（样式也只在自己的 Shadow DOM 里生效），顶层声明不会污染别人；
//   2) 定时器用托管版 ctx.setInterval：页面被遮挡时宿主自动暂停（docs/research/10）；
//   3) 设置项写在 manifest.json 的 settings 里，用户在 ScreenMate 设置界面改。
(function () {
function render(ctx, el) {
  const settings = ctx.settings || {};
  const text = (settings.text || "你好，ScreenMate").toString();
  el.textContent = text;
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = '<div class="my-plugin"></div>';
    this.el = ctx.root.querySelector(".my-plugin");
  },

  start: function () {
    render(this.ctx, this.el);
    this.timer = this.ctx.setInterval(function () { render(this.ctx, this.el); }.bind(this), 60000);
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
