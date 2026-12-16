// 倒数日插件（内置）：事件名 + 日期在宿主设置里配置，副屏只显示剩余天数。
// 规范：设置里的文字是不可信输入 → 一律转义后再拼 HTML。
(function () {
  function escapeHtml(text) {
    return String(text == null ? "" : text)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function parseDate(text) {
    if (!text) {
      return null;
    }

    const match = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(String(text).trim());
    if (!match) {
      return null;
    }

    const year = parseInt(match[1], 10);
    const month = parseInt(match[2], 10);
    const day = parseInt(match[3], 10);
    const date = new Date(year, month - 1, day);
    if (isNaN(date.getTime()) || date.getMonth() !== month - 1 || date.getDate() !== day) {
      return null;
    }

    return date;
  }

  function daysBetween(target) {
    const now = new Date();
    const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
    return Math.round((target.getTime() - today.getTime()) / 86400000);
  }

  function render(ctx, el) {
    const settings = ctx.settings || {};
    const title = escapeHtml((settings.title || "倒数日").toString().trim() || "倒数日");
    const target = parseDate(settings.date);

    if (!target) {
      el.innerHTML = [
        '<div class="cd-title">' + title + "</div>",
        '<div class="cd-days muted">在设置里填日期（YYYY-MM-DD）</div>',
      ].join("");
      return;
    }

    const days = daysBetween(target);
    let hint;
    if (days === 0) {
      hint = "就是今天";
    } else if (days === 1) {
      hint = "明天";
    } else if (days > 1) {
      hint = "还有 " + days + " 天";
    } else {
      hint = "已过 " + Math.abs(days) + " 天";
    }

    el.innerHTML = [
      '<div class="cd-title">' + title + "</div>",
      '<div class="cd-days">' + (days > 0 ? days : 0) + '<span class="cd-unit">天</span></div>',
      '<div class="cd-hint">' + hint + "</div>",
    ].join("");
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML = '<div class="countdown"></div>';
      this.el = ctx.root.querySelector(".countdown");
    },

    start: function () {
      render(this.ctx, this.el);
      this.timer = this.ctx.setInterval(function () {
        render(this.ctx, this.el);
      }.bind(this), 3600000);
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
