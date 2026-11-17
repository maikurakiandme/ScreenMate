// 系统监控插件（内置示例，数据来自宿主数据桥 system.stats）。
// 注意：插件脚本要自包含——用 IIFE 包起来，避免顶层 let/const 与其他插件重名冲突。
(function () {
let timer = null;

function intervalOf(ctx) {
  const raw = ctx.settings && ctx.settings.intervalSeconds;
  const seconds = typeof raw === "number" ? raw : parseInt(raw, 10);
  return Math.min(Math.max(isNaN(seconds) ? 2 : seconds, 1), 60) * 1000;
}

function render(ctx, els, stats) {
  els.cpuValue.textContent = stats.cpuPercent + "%";
  els.cpuBar.style.width = Math.min(100, stats.cpuPercent) + "%";

  const usedRatio = stats.memoryTotalMb > 0 ? stats.memoryUsedMb / stats.memoryTotalMb : 0;
  els.memValue.textContent = Math.round(stats.memoryUsedMb) + " / " + Math.round(stats.memoryTotalMb) + " MB";
  els.memBar.style.width = Math.min(100, usedRatio * 100) + "%";
}

async function tick(ctx, els) {
  try {
    const stats = await ctx.bridge.call("system.stats");
    render(ctx, els, stats);
  } catch (err) {
    els.cpuValue.textContent = "不可用";
  }
}

function startTimer(ctx, els) {
  if (timer) return;
  tick(ctx, els);
  timer = setInterval(function () { tick(ctx, els); }, intervalOf(ctx));
}

function stopTimer() {
  if (timer) {
    clearInterval(timer);
    timer = null;
  }
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = [
      '<div class="sysmon">',
      '<div class="row"><span class="label">CPU</span><span class="value cpu-value">--</span></div>',
      '<div class="bar"><div class="fill cpu-fill"></div></div>',
      '<div class="row"><span class="label">内存</span><span class="value mem-value">--</span></div>',
      '<div class="bar"><div class="fill mem-fill"></div></div>',
      '</div>',
    ].join("");

    this.els = {
      cpuValue: ctx.root.querySelector(".cpu-value"),
      cpuBar: ctx.root.querySelector(".cpu-fill"),
      memValue: ctx.root.querySelector(".mem-value"),
      memBar: ctx.root.querySelector(".mem-fill"),
    };
  },

  start: function () {
    startTimer(this.ctx, this.els);
  },

  onSettingsChanged: function (settings) {
    this.ctx.settings = settings;
    stopTimer();
    startTimer(this.ctx, this.els);
  },

  onVisibilityChanged: function (visible) {
    if (visible) {
      startTimer(this.ctx, this.els);
    } else {
      stopTimer();
    }
  },

  dispose: function () {
    stopTimer();
  },
});
})();
