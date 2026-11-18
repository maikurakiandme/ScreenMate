// 插件模板：复制这个文件夹 → 改 manifest.json 里的 id / name → 在 ScreenMate 设置里「从目录安装…」。
// 三个要点：
//   1) 整个脚本用 IIFE 包起来（所有插件共用同一个全局作用域，顶层重名会让插件静默失效）；
//   2) 定时器要在 onVisibilityChanged(false) 时停掉，别让副屏看不见时还在空转；
//   3) 设置项写在 manifest.json 的 settings 里，用户在 ScreenMate 设置界面改。
(function () {
let timer = null;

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
    timer = setInterval(function () { render(this.ctx, this.el); }, 60000);
  },

  onSettingsChanged: function (settings) {
    this.ctx.settings = settings;
    render(this.ctx, this.el);
  },

  onVisibilityChanged: function (visible) {
    if (visible && !timer) {
      timer = setInterval(function () { render(this.ctx, this.el); }, 60000);
    } else if (!visible && timer) {
      clearInterval(timer);
      timer = null;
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
