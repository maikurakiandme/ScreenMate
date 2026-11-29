// 速记（示例插件）：演示「副屏上直接改内容 + 写回插件设置」。
//
// 看点：
//   · 副屏默认是「只看不动」的，要按住 Alt 解锁光标才能在卡片里输入；
//   · 保存走 settings.set（宿主代存），下次打开还在；
//   · 编辑框在失焦/保存后收起，别一直占着副屏。
(function () {
  let editing = false;

  function currentText(ctx) {
    const text = (ctx.settings || {}).text;
    return text ? text.toString() : "";
  }

  function render(ctx, el) {
    el.querySelector(".qn-text").textContent = currentText(ctx) || "（空）";
    el.querySelector(".qn-hint").style.display = editing ? "none" : "";
    el.querySelector(".qn-editor").style.display = editing ? "" : "none";
    el.querySelector(".qn-text").style.display = editing ? "none" : "";
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML =
        '<div class="quick-note">' +
        '  <div class="qn-text"></div>' +
        '  <div class="qn-hint">按住 Alt 点这里编辑</div>' +
        '  <div class="qn-editor">' +
        '    <input class="qn-input" type="text" maxlength="60" placeholder="写点什么…" />' +
        '    <button class="qn-save">保存</button>' +
        '  </div>' +
        '</div>';

      const el = ctx.root.querySelector(".quick-note");
      this.el = el;

      const input = el.querySelector(".qn-input");
      const save = async () => {
        const value = input.value.trim();
        await ctx.bridge.call("settings.set", { values: { text: value } });
        editing = false;
        render(ctx, el);
      };

      el.querySelector(".qn-text").addEventListener("click", async () => {
        editing = true;
        input.value = currentText(ctx);
        render(ctx, el);
        input.focus();
      });

      el.querySelector(".qn-save").addEventListener("click", save);
      input.addEventListener("keydown", (event) => {
        if (event.key === "Enter") {
          save();
        }
      });
    },

    start: function () {
      render(this.ctx, this.el);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      render(this.ctx, this.el);
    },

    dispose: function () {
      editing = false;
    },
  });
})();
