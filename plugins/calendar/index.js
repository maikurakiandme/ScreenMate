// 月历插件（内置）：当前月日历，今日高亮，跨月自动翻页。
// 规范：状态属于实例（重挂不沿用旧 DOM 的「上次渲染日」），定时器用宿主托管版。
(function () {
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

  /// 只有日期变了才重建 DOM（每分钟一次的定时器不做无谓的整块重排）。
  function tick(self) {
    const now = new Date();
    const key = now.getFullYear() + "-" + now.getMonth() + "-" + now.getDate();
    if (key === self.lastKey) {
      return;
    }

    self.lastKey = key;
    render(self.el);
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.lastKey = "";
      ctx.root.innerHTML = '<div class="calendar"></div>';
      this.el = ctx.root.querySelector(".calendar");
    },

    start: function () {
      tick(this);
      this.timer = this.ctx.setInterval(function () {
        tick(this);
      }.bind(this), 60000);
    },

    dispose: function () {
      if (this.timer) {
        this.ctx.clearInterval(this.timer);
        this.timer = null;
      }
    },
  });
})();
