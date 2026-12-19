// 系统监控插件（内置，数据来自宿主数据桥 system.stats）。
// 数据结构见 src/ScreenMate.Core/Monitoring/SystemSnapshot.cs；规范见 docs/design/42-plugin-standard.md。
// 状态全部挂在实例上（重挂 = 全新实例）；显卡厂商标识色来自 manifest 的 theme.providers。
//
// v2.0.0（2026-12-19）：环形仪表（CPU / 内存 / 每块 GPU）+ 最近 30 次采样趋势线。
// 数据语义不变：缺单个数值显示「—」；整项缺失（风扇）整行隐藏；温度来源标签照旧（ACPI = 机身温度）。
(function () {

var MAX_HISTORY = 30;

function settingOf(ctx, key, fallback) {
  var raw = ctx.settings ? ctx.settings[key] : undefined;
  if (raw === undefined || raw === null) return fallback;
  if (typeof raw === "boolean") return raw;
  if (typeof raw === "string") return raw === "true" ? true : raw === "false" ? false : fallback;
  return fallback;
}

function intervalSecondsOf(ctx) {
  var raw = ctx.settings && ctx.settings.intervalSeconds;
  var seconds = typeof raw === "number" ? raw : parseInt(raw, 10);
  return Math.min(Math.max(isNaN(seconds) ? 2 : seconds, 1), 60);
}

function escapeHtml(value) {
  return String(value == null ? "" : value)
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

// ---- 取值与格式化 ---------------------------------------------------------

function isNum(v) {
  return typeof v === "number" && !isNaN(v);
}

function clampPercent(v) {
  if (!isNum(v)) return null;
  return Math.min(100, Math.max(0, v));
}

// 没有数据一律显示「—」（不显示 0：0 与「没测到」是两回事）。
function text(v, suffix, digits) {
  if (!isNum(v)) return "—";
  var fixed = digits === undefined ? Math.round(v) : v.toFixed(digits);
  return fixed + (suffix || "");
}

function tempTone(c) {
  if (!isNum(c)) return "";
  if (c >= 85) return " sm-hot";
  if (c >= 70) return " sm-warm";
  return "";
}

function memoryText(usedMb, totalMb) {
  if (!isNum(totalMb) || totalMb <= 0) return "—";
  var toGb = function (mb) { return (mb / 1024).toFixed(1); };
  if (!isNum(usedMb)) return toGb(totalMb) + " GB";
  // 已用量小于 1 GB 时用 MB（“0.1 GB” 看不出真实占用）。
  if (usedMb < 1024) return Math.round(usedMb) + " MB / " + toGb(totalMb) + " GB";
  return toGb(usedMb) + " / " + toGb(totalMb) + " GB";
}

// 厂商标识色单一来源 = manifest 的 theme.providers（nvidia / amd / intel）；未知厂商回落 token。
function gpuAccent(theme, vendor) {
  var providers = (theme && theme.providers) || {};
  var hit = providers[String(vendor || "").toLowerCase()];
  return (hit && hit.accent) || "var(--data-gpu)";
}

// 温度读数：优先真 CPU 温度（主板传感器），其次 ACPI 热区（笔记本=机身温度）。
function pickTemperature(snapshot) {
  if (!snapshot || !snapshot.temperatures || !snapshot.temperatures.length) return null;
  for (var i = 0; i < snapshot.temperatures.length; i++) {
    if (snapshot.temperatures[i].label === "CPU") return snapshot.temperatures[i];
  }
  return snapshot.temperatures[0];
}

// ---- 环形仪表 -------------------------------------------------------------

function ringSvg(percent) {
  var covered = isNum(percent) ? clampPercent(percent) : 0;
  return [
    '<svg class="sm-ring" viewBox="0 0 100 100" aria-hidden="true">',
    '<circle class="sm-ring-track" cx="50" cy="50" r="42"></circle>',
    '<circle class="sm-ring-arc' + (covered <= 0.05 ? " is-zero" : "") + '" cx="50" cy="50" r="42"',
    ' pathLength="100" stroke-dasharray="' + covered.toFixed(1) + ' 100" transform="rotate(-90 50 50)"></circle>',
    '</svg>',
  ].join("");
}

function dialHtml(percent, label, ariaText) {
  return [
    '<div class="sm-dial" role="img" aria-label="' + escapeHtml(ariaText) + '">',
    ringSvg(percent),
    '<span class="sm-pct' + (label ? " " + label : "") + '">' + text(percent, "%") + '</span>',
    '</div>',
  ].join("");
}

// ---- 趋势（最近 MAX_HISTORY 次采样；缺数据断开，不补零） --------------------

function buildPath(history, key) {
  if (!history || history.length < 2) return "";
  var parts = [];
  var started = false;
  for (var i = 0; i < history.length; i++) {
    var v = history[i][key];
    if (!isNum(v)) {
      started = false;
      continue;
    }

    var x = (i / (MAX_HISTORY - 1)) * 300;
    var y = 58 - (clampPercent(v) / 100) * 54;
    parts.push((started ? "L" : "M") + x.toFixed(1) + " " + y.toFixed(1));
    started = true;
  }

  return parts.join(" ");
}

function trendHtml(history) {
  var paths = {
    cpu: buildPath(history, "cpu"),
    mem: buildPath(history, "mem"),
    gpu: buildPath(history, "gpu"),
  };
  var hasAny = paths.cpu || paths.mem || paths.gpu;
  return [
    '<section class="sm-trend">',
    '<div class="sm-trend-head">',
    '<span class="sm-trend-title">最近趋势</span>',
    '<span class="sm-legend">',
    '<span class="sm-legend-item"><span class="sm-legend-dot sm-dot-cpu"></span>CPU</span>',
    '<span class="sm-legend-item"><span class="sm-legend-dot sm-dot-mem"></span>内存</span>',
    '<span class="sm-legend-item"><span class="sm-legend-dot sm-dot-gpu"></span>GPU</span>',
    '</span>',
    '</div>',
    '<svg class="sm-spark" viewBox="0 0 300 60" preserveAspectRatio="none" aria-hidden="true">',
    '<line class="sm-spark-grid" x1="0" y1="58" x2="300" y2="58"></line>',
    '<line class="sm-spark-grid" x1="0" y1="31" x2="300" y2="31"></line>',
    '<path class="sm-line sm-line-cpu" d="' + paths.cpu + '"></path>',
    '<path class="sm-line sm-line-mem" d="' + paths.mem + '"></path>',
    '<path class="sm-line sm-line-gpu" d="' + paths.gpu + '"></path>',
    '</svg>',
    hasAny ? "" : '<div class="sm-trend-empty">正在积累趋势…</div>',
    '</section>',
  ].join("");
}

// ---- 渲染 -----------------------------------------------------------------

function sampleHistory(snapshot) {
  var cpu = isNum(snapshot.cpuPercent) ? clampPercent(snapshot.cpuPercent) : null;
  var mem = null;
  if (isNum(snapshot.memoryTotalMb) && snapshot.memoryTotalMb > 0 && isNum(snapshot.memoryUsedMb)) {
    mem = clampPercent((snapshot.memoryUsedMb / snapshot.memoryTotalMb) * 100);
  }

  var gpu = null;
  var gpus = snapshot.gpus || [];
  for (var i = 0; i < gpus.length; i++) {
    if (isNum(gpus[i].utilizationPercent)) {
      var u = clampPercent(gpus[i].utilizationPercent);
      gpu = gpu == null ? u : Math.max(gpu, u);
    }
  }

  return { cpu: cpu, mem: mem, gpu: gpu };
}

function renderCpuMeter(ctx, snapshot, showTemp) {
  var cpu = isNum(snapshot.cpuPercent) ? clampPercent(snapshot.cpuPercent) : null;
  var temp = showTemp ? pickTemperature(snapshot) : null;
  var parts = [
    '<section class="sm-meter sm-meter-cpu" style="--sm-accent:var(--data-cpu)">',
    '<div class="sm-meter-head"><span class="sm-dot"></span><span class="sm-mname">CPU</span></div>',
    dialHtml(cpu, "sm-cpu-pct", "CPU 占用 " + text(cpu, "%")),
  ];
  if (temp) {
    var chips = ['<span class="sm-chip sm-temp' + tempTone(temp.celsius) + '">' + text(temp.celsius, "°C") + '</span>'];
    if (temp.source && temp.source !== "CPU") {
      chips.push('<span class="sm-src">' + escapeHtml(temp.source) + '</span>');
    }

    parts.push('<div class="sm-chips sm-cpu-chips">' + chips.join("") + '</div>');
  }

  parts.push("</section>");
  return parts.join("");
}

function renderMemMeter(snapshot) {
  var total = isNum(snapshot.memoryTotalMb) ? snapshot.memoryTotalMb : 0;
  var used = isNum(snapshot.memoryUsedMb) ? snapshot.memoryUsedMb : null;
  var ratio = total > 0 && used != null ? clampPercent((used / total) * 100) : null;
  return [
    '<section class="sm-meter sm-meter-mem" style="--sm-accent:var(--data-mem)">',
    '<div class="sm-meter-head"><span class="sm-dot"></span><span class="sm-mname">内存</span></div>',
    dialHtml(ratio, "sm-mem-pct", "内存占用 " + text(ratio, "%")),
    '<div class="sm-meta sm-mem-note">' + escapeHtml(memoryText(used, total)) + '</div>',
    '</section>',
  ].join("");
}

function renderGpuMeter(ctx, gpu, opts) {
  var name = gpu && gpu.name ? String(gpu.name) : "GPU";
  var vendor = gpu && gpu.vendor ? String(gpu.vendor) : "";
  var util = gpu && isNum(gpu.utilizationPercent) ? clampPercent(gpu.utilizationPercent) : null;
  var accent = gpuAccent(ctx.theme, vendor);
  var parts = [];
  parts.push('<section class="sm-meter sm-meter-gpu" style="--sm-accent:' + escapeHtml(accent) + '">');
  parts.push('<div class="sm-meter-head" title="' + escapeHtml(name + (vendor ? " · " + vendor : "")) + '">');
  parts.push('<span class="sm-dot"></span><span class="sm-mname sm-gpu-name">' + escapeHtml(name) + '</span>');
  parts.push("</div>");
  parts.push(dialHtml(util, "sm-gpu-pct", name + " 占用 " + text(util, "%")));

  if (opts.showMem) {
    parts.push(
      '<div class="sm-meta sm-gpu-meta">显存 ' +
      escapeHtml(memoryText(gpu && gpu.memoryUsedMb, gpu && gpu.memoryTotalMb)) +
      '</div>'
    );
  }

  var chips = [];
  if (opts.showTemp && gpu && isNum(gpu.temperatureCelsius)) {
    chips.push('<span class="sm-chip sm-temp' + tempTone(gpu.temperatureCelsius) + '">' + text(gpu.temperatureCelsius, "°C") + '</span>');
  }

  if (opts.showFan && gpu && isNum(gpu.fanPercent)) {
    chips.push('<span class="sm-chip">风扇 ' + text(gpu.fanPercent, "%") + '</span>');
  }

  if (opts.showPower && gpu && isNum(gpu.powerWatts)) {
    chips.push('<span class="sm-chip">' + text(gpu.powerWatts, " W", 1) + '</span>');
  }

  if (chips.length > 0) {
    parts.push('<div class="sm-chips">' + chips.join("") + '</div>');
  }

  parts.push("</section>");
  return parts.join("");
}

function renderFans(snapshot, showFan) {
  var fans = snapshot.fans || [];
  if (!showFan || fans.length === 0) return "";
  var parts = [];
  for (var i = 0; i < fans.length; i++) {
    var label = fans[i] && fans[i].label ? String(fans[i].label) : "风扇";
    parts.push('<span class="sm-fan-item"><span class="sm-fan-label">' + escapeHtml(label) + '</span> ' +
      text(fans[i] && fans[i].rpm, " RPM") + '</span>');
  }

  return '<div class="sm-fans"><span class="sm-fans-title">风扇</span>' + parts.join("") + '</div>';
}

function renderBody(ctx, snapshot, history) {
  var showTemp = settingOf(ctx, "showTemperatures", true);
  var showFan = settingOf(ctx, "showFans", true);
  var showMem = settingOf(ctx, "showGpuMemory", true);
  var showPower = settingOf(ctx, "showGpuPower", true);

  var gpus = snapshot.gpus || [];
  var meters = [renderCpuMeter(ctx, snapshot, showTemp), renderMemMeter(snapshot)];
  for (var i = 0; i < gpus.length; i++) {
    meters.push(renderGpuMeter(ctx, gpus[i], {
      showTemp: showTemp,
      showFan: showFan,
      showMem: showMem,
      showPower: showPower,
    }));
  }

  var parts = ['<div class="sm-body">'];
  parts.push('<div class="sm-meters">' + meters.join("") + '</div>');
  if (gpus.length === 0) {
    parts.push('<div class="sm-empty">未检测到显卡</div>');
  }

  parts.push(renderFans(snapshot, showFan));
  parts.push(trendHtml(history));
  parts.push("</div>");
  return parts.join("");
}

function renderPending(els) {
  els.body.innerHTML = '<div class="sm-pending">采样中…</div>';
}

function renderError(els, message) {
  els.body.innerHTML = '<div class="sm-error">' + escapeHtml(message || "系统数据不可用") + '</div>';
}

function render(ctx, els, snapshot) {
  if (!snapshot) {
    renderPending(els);
    return;
  }

  var pending = !snapshot.sampledAt || String(snapshot.sampledAt).indexOf("0001-01-01") === 0;
  if (pending) {
    renderPending(els);
    return;
  }

  els.history.push(sampleHistory(snapshot));
  while (els.history.length > MAX_HISTORY) {
    els.history.shift();
  }

  var scrollTop = els.el.scrollTop || 0;
  els.body.innerHTML = renderBody(ctx, snapshot, els.history);
  els.el.scrollTop = scrollTop;
}

async function tick(ctx, els) {
  try {
    var snapshot = await ctx.bridge.call("system.stats");
    if (!snapshot || typeof snapshot !== "object") {
      return;
    }

    render(ctx, els, snapshot);
  } catch (err) {
    renderError(els, "系统数据不可用");
  }
}

function startTimer(ctx, els) {
  if (els.timer) return;
  tick(ctx, els);
  els.timerCtx = ctx;
  els.timer = ctx.setInterval(function () { tick(ctx, els); }, intervalSecondsOf(ctx) * 1000);
}

function stopTimer(els) {
  if (els && els.timer && els.timerCtx) {
    els.timerCtx.clearInterval(els.timer);
  }

  if (els) {
    els.timer = null;
    els.timerCtx = null;
  }
}

// 自适应（docs/research/10）：窄卡 / 矮卡由 onSizeChanged 打 class，CSS 负责收起次要信息。
function applySize(self) {
  var el = self.els && self.els.el;
  if (!el || !el.classList) return;
  var size = self.size || (self.ctx && self.ctx.size) || {};
  var w = isNum(size.w) ? size.w : null;
  var h = isNum(size.h) ? size.h : null;
  el.classList.toggle("is-compact", w != null && w < 220);
  el.classList.toggle("is-short", h != null && h < 200);
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    this.size = (ctx && ctx.size) || null;
    ctx.root.innerHTML = '<div class="sysmon"><div class="sm-body"></div></div>';
    var el = ctx.root.querySelector(".sysmon");
    this.els = {
      el: el,
      body: el ? el.querySelector(".sm-body") : null,
      history: [],
      timer: null,
      timerCtx: null,
    };
    applySize(this);
  },

  start: function () {
    startTimer(this.ctx, this.els);
    applySize(this);
  },

  onSizeChanged: function (size) {
    this.size = size;
    applySize(this);
  },

  onSettingsChanged: function (settings) {
    this.ctx.settings = settings;
    stopTimer(this.els);
    startTimer(this.ctx, this.els);
  },

  dispose: function () {
    stopTimer(this.els);
    if (this.els) {
      this.els.history = [];
      if (this.els.el) {
        this.els.el.classList.remove("is-compact");
        this.els.el.classList.remove("is-short");
      }
    }
  },
});
})();
