// 月历插件（内置）：当前月日历，今日高亮，跨月自动翻页。
// 注意：插件脚本要自包含——用 IIFE 包起来，避免顶层 let/const 与其他插件重名冲突。
(function () {
let timer = null;
let lastKey = "";

const WEEKDAYS = ["日", "一", "二", "三", "四", "五", "六"];

function render(el) {
  const now = new Date();
  const year = now.getFullYear();
  const month = now.getMonth();
  const days = new Date(year, month + 1, 0).getDate();
  const offset = new Date(year, month, 1).getDay();

  let cells = "";
  for (let i = 0; i < offset; i++) {
    cells += '<div class="cell blank"></div>';
  }
  for (let day = 1; day <= days; day++) {
    const today = day === now.getDate();
    cells += '<div class="cell' + (today ? " today" : "") + '">' + day + "</div>";
  }

  el.innerHTML = [
    '<div class="cal-head">',
    '<span class="cal-title">' + year + " 年 " + (month + 1) + " 月</span>",
    '<span class="cal-today">' + (now.getMonth() + 1) + "/" + now.getDate() + " " + WEEKDAYS[now.getDay()] + "</span>",
    "</div>",
    '<div class="cal-week">' + WEEKDAYS.map(function (w) { return "<span>" + w + "</span>"; }).join("") + "</div>",
    '<div class="cal-grid">' + cells + "</div>",
  ].join("");
}

function tick(el) {
  const now = new Date();
  const key = now.getFullYear() + "-" + now.getMonth() + "-" + now.getDate();
  if (key === lastKey) {
    return;
  }

  lastKey = key;
  render(el);
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = '<div class="calendar"></div>';
    this.el = ctx.root.querySelector(".calendar");
  },

  start: function () {
    tick(this.el);
    timer = setInterval(function () { tick(this.el); }, 60000);
  },

  onVisibilityChanged: function (visible) {
    if (visible) {
      tick(this.el);
      if (!timer) {
        timer = setInterval(function () { tick(this.el); }, 60000);
      }
    } else if (timer) {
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
