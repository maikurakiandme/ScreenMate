// 月历插件（内置 v2）：桌面纸质月历风格。
//
// 设计：一张装订的月历页 —— 左侧（宽卡）/ 顶部（窄卡）大号今日日期，右侧 / 下方是固定 6 行的
// 整月网格（含相邻月灰字，月份切换时网格不跳）；今日用强调色圆点 + 加粗 + aria-current 三重标记。
//
// 合规（docs/design/42）：
// - 颜色唯一来源 = manifest theme.providers + tokens.css；JS 源码里没有颜色字面量；
// - 日期比较一律用本地年月日（不用 toISOString()，避免 UTC 在清晨 / 跨时区时差一天）；
// - 定时器只用托管版 ctx.setInterval；状态挂在实例上（重挂不会沿用旧日期 key）；
// - 跨天 / 跨月才重建网格，每 30 秒的检查不做无谓重排。
(function () {
  "use strict";

  var WEEKDAYS = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];
  var WEEK_LABELS = ["日", "一", "二", "三", "四", "五", "六"];
  var CHECK_MS = 30000;
  // 行数：按当月实际周数取 5 或 6 行（至少 5 行保持版面饱满，不渲染无意义的整行次月日期；
  // 6 行只出现在需要 6 周的月份，比如 2026-05 / 2026-08）。

  // provider id → 注入到根节点的 CSS 变量（值来自 manifest 的 theme.providers）。
  var THEME_VARS = {
    "paper": "--cal-paper",
    "paper-edge": "--cal-paper-edge",
    "paper-shade": "--cal-paper-shade",
    "ink": "--cal-ink",
    "ink-muted": "--cal-ink-muted",
    "accent": "--cal-accent",
    "on-accent": "--cal-on-accent",
    "metal": "--cal-metal",
    "metal-hi": "--cal-metal-hi",
  };

  function applyTheme(el, theme) {
    if (!el) return;
    var providers = (theme && theme.providers) || {};
    Object.keys(THEME_VARS).forEach(function (id) {
      var varName = THEME_VARS[id];
      var hit = providers[id];
      if (hit && typeof hit.accent === "string" && hit.accent) {
        el.style.setProperty(varName, hit.accent);
      } else if (el.style.removeProperty) {
        el.style.removeProperty(varName);
      }
    });
  }

  /// 本地日期 key（YYYY-M-D）：只用来判断「今天变了没有」。
  function dayKey(date) {
    return date.getFullYear() + "-" + (date.getMonth() + 1) + "-" + date.getDate();
  }

  function sameDay(a, b) {
    return (
      a.getFullYear() === b.getFullYear() &&
      a.getMonth() === b.getMonth() &&
      a.getDate() === b.getDate()
    );
  }

  /// 每周起始日：设置值 "一" = 周一开始；其它（含缺省）按星期日开始。
  function weekStartIndex(settings) {
    return settings && settings.weekStart === "一" ? 1 : 0;
  }

  /// 生成当月网格数据（含前后相邻月补位，本地日期构造自动处理跨年 / 闰年 / 月末）。
  /// 行数 = max(5, ceil((偏移 + 当月天数) / 7)) → 5 行或 6 行。
  function buildMonth(now, startIndex) {
    var year = now.getFullYear();
    var month = now.getMonth();
    var first = new Date(year, month, 1);
    var offset = (first.getDay() - startIndex + 7) % 7;
    var daysInMonth = new Date(year, month + 1, 0).getDate();
    var rows = Math.max(5, Math.ceil((offset + daysInMonth) / 7));
    var count = rows * 7;
    var cells = [];
    for (var i = 0; i < count; i++) {
      var date = new Date(year, month, 1 - offset + i);
      cells.push({
        date: date,
        day: date.getDate(),
        out: date.getMonth() !== month,
        today: sameDay(date, now),
      });
    }
    return { year: year, month: month, rows: rows, cells: cells };
  }

  function weekHeaderMarkup(startIndex) {
    var labels = [];
    for (var i = 0; i < 7; i++) {
      labels.push("<span>" + WEEK_LABELS[(startIndex + i) % 7] + "</span>");
    }
    return labels.join("");
  }

  function gridMarkup(monthData) {
    var html = [];
    for (var i = 0; i < monthData.cells.length; i++) {
      var c = monthData.cells[i];
      var cls = "cal-cell" + (c.out ? " is-out" : "") + (c.today ? " is-today" : "");
      var label = c.date.getMonth() + 1 + "月" + c.day + "日";
      html.push(
        '<span class="' + cls + '" role="gridcell"' +
          (c.today ? ' aria-current="date"' : "") +
          ' aria-label="' + label + '">' +
          '<span class="cal-num">' + c.day + "</span>" +
          "</span>"
      );
    }
    return html.join("");
  }

  function setText(node, text) {
    if (node && node.textContent !== text) node.textContent = text;
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.lastKey = "";
      this.lastWeekStart = -1;
      ctx.root.innerHTML = [
        '<div class="calendar" role="group" aria-label="月历">',
        '<div class="cal-sheet">',
        '<div class="cal-rings" aria-hidden="true"><span class="cal-ring"></span><span class="cal-ring"></span></div>',
        '<div class="cal-inner">',
        '<div class="cal-hero" aria-hidden="true">',
        '<span class="cal-hero-month"></span>',
        '<span class="cal-hero-num"></span>',
        '<span class="cal-hero-week"></span>',
        '<span class="cal-hero-year"></span>',
        "</div>",
        '<div class="cal-main">',
        '<div class="cal-week" aria-hidden="true"></div>',
        '<div class="cal-grid" role="grid"></div>',
        "</div>",
        "</div>",
        "</div>",
        "</div>",
      ].join("");

      this.el = ctx.root.querySelector(".calendar");
      this.els = {
        sheet: ctx.root.querySelector(".cal-sheet"),
        heroNum: ctx.root.querySelector(".cal-hero-num"),
        heroMonth: ctx.root.querySelector(".cal-hero-month"),
        heroWeek: ctx.root.querySelector(".cal-hero-week"),
        heroYear: ctx.root.querySelector(".cal-hero-year"),
        week: ctx.root.querySelector(".cal-week"),
        grid: ctx.root.querySelector(".cal-grid"),
      };
      applyTheme(this.el, ctx.theme);
      this.syncAppearance(ctx.appearance);
    },

    start: function () {
      applyTheme(this.el, this.ctx.theme);
      this.render(true);
      this.timer = this.ctx.setInterval(function () {
        this.tick();
      }.bind(this), CHECK_MS);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      this.render(true);
    },

    onAppearanceChanged: function (appearance) {
      this.syncAppearance(appearance);
      applyTheme(this.el, this.ctx.theme);
    },

    onVisibilityChanged: function (visible) {
      if (visible) this.tick();
    },

    syncAppearance: function (appearance) {
      var highContrast = !!(appearance && appearance.highContrast);
      if (this.el) this.el.classList.toggle("is-hc", highContrast);
    },

    /// 每 30 秒检查一次：日期没变就什么都不做。
    tick: function () {
      if (!this.el) return;
      var now = new Date();
      if (dayKey(now) === this.lastKey) return;
      this.render(false);
    },

    render: function (force) {
      if (!this.el) return;
      var now = new Date();
      var settings = this.ctx.settings || {};
      var startIndex = weekStartIndex(settings);
      var key = dayKey(now);

      if (!force && key === this.lastKey && startIndex === this.lastWeekStart) return;
      this.lastKey = key;
      this.lastWeekStart = startIndex;

      if (this.els.week) this.els.week.innerHTML = weekHeaderMarkup(startIndex);

      var data = buildMonth(now, startIndex);
      if (this.els.grid) {
        this.els.grid.innerHTML = gridMarkup(data);
        if (this.els.grid.setAttribute) {
          this.els.grid.setAttribute("aria-label", data.year + "年" + (data.month + 1) + "月");
        }
      }

      setText(this.els.heroNum, String(now.getDate()));
      setText(this.els.heroMonth, now.getMonth() + 1 + "月");
      setText(this.els.heroWeek, WEEKDAYS[now.getDay()]);
      setText(this.els.heroYear, now.getFullYear() + "年");

      if (this.el.setAttribute) {
        this.el.setAttribute(
          "aria-label",
          now.getFullYear() + "年" + (now.getMonth() + 1) + "月" + now.getDate() + "日 " + WEEKDAYS[now.getDay()]
        );
      }
    },

    dispose: function () {
      if (this.timer) {
        this.ctx.clearInterval(this.timer);
        this.timer = null;
      }
    },
  });
})();
