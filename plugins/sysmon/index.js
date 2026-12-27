// 系统监控插件（内置，数据来自宿主数据桥 system.stats）。
// 数据结构见 src/ScreenMate.Core/Monitoring/SystemSnapshot.cs；规范见 docs/design/42-plugin-standard.md。
// 状态全部挂在实例上（重挂 = 全新实例）；显卡厂商标识色来自 manifest 的 theme.providers。
//
// v2.1.0（2026-12-19）：遥测车道视觉重做（docs/design/33 §七）——去掉嵌套小卡与环形表，
// 每条指标一条车道：左标签 + 右大号读数（右对齐/tabular-nums）→ 线性用量条 →
// （GPU）次读数行 → 该指标自己的 30 次面积趋势。车道之间只用发丝线分隔。
// 数据语义不变：缺单个数值显示「—」；整项缺失（风扇）整行隐藏；温度来源标签照旧（ACPI = 机身温度）。
(function () {

var MAX_HISTORY = 30;

// 趋势图坐标系（viewBox 300×40，preserveAspectRatio=none 拉伸到车道宽）
var SPARK_W = 300;
var SPARK_H = 40;
var SPARK_TOP = 4;
var SPARK_BASE = 36;
var SPARK_INSET = 8;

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

// ---- 车道部件 -------------------------------------------------------------

function pctHtml(percent, extraClass, ariaText) {
  var hasValue = isNum(percent);
  return [
    '<span class="sm-pct ' + extraClass + '" role="img" aria-label="' + escapeHtml(ariaText) + '">',
    hasValue ? Math.round(clampPercent(percent)) : "—",
    hasValue ? '<span class="sm-pct-unit">%</span>' : "",
    '</span>',
  ].join("");
}

function barHtml(percent) {
  var covered = isNum(percent) ? clampPercent(percent) : 0;
  var zero = !isNum(percent) || covered <= 0.05;
  return [
    '<div class="sm-bar" aria-hidden="true">',
    '<span class="sm-bar-fill' + (zero ? " is-zero" : "") + '" style="width:' + covered.toFixed(1) + '%"></span>',
    '</div>',
  ].join("");
}

// ---- 该指标自己的 30 次面积趋势（缺数据断开，不补零） -----------------------

function sparkSegments(history, key) {
  var segments = [];
  var current = [];
  for (var i = 0; i < history.length; i++) {
    var v = history[i][key];
    if (!isNum(v)) {
      if (current.length > 0) segments.push(current);
      current = [];
      continue;
    }

    var x = SPARK_INSET + (i / (MAX_HISTORY - 1)) * (SPARK_W - SPARK_INSET * 2);
    var y = SPARK_BASE - (clampPercent(v) / 100) * (SPARK_BASE - SPARK_TOP);
    current.push({ x: x, y: y });
  }

  if (current.length > 0) segments.push(current);
  return segments;
}

function sparkHtml(history, key, idSuffix, lineClass) {
  var segments = sparkSegments(history, key);
  var total = 0;
  for (var i = 0; i < segments.length; i++) total += segments[i].length;
  if (total < 2) return "";

  var line = [];
  var area = [];
  for (var s = 0; s < segments.length; s++) {
    var pts = segments[s];
    for (var p = 0; p < pts.length; p++) {
      line.push((p === 0 ? "M" : "L") + pts[p].x.toFixed(1) + " " + pts[p].y.toFixed(1));
    }

    if (pts.length >= 2) {
      area.push("M" + pts[0].x.toFixed(1) + " " + SPARK_H);
      for (var q = 0; q < pts.length; q++) {
        area.push("L" + pts[q].x.toFixed(1) + " " + pts[q].y.toFixed(1));
      }

      area.push("L" + pts[pts.length - 1].x.toFixed(1) + " " + SPARK_H + " Z");
    }
  }

  var gradientId = "sm-area-" + idSuffix;
  var parts = [
    '<div class="sm-spark-wrap">',
    '<svg class="sm-spark" viewBox="0 0 ' + SPARK_W + " " + SPARK_H + '" preserveAspectRatio="none" aria-hidden="true">',
    '<defs><linearGradient id="' + gradientId + '" x1="0" y1="0" x2="0" y2="1">',
    '<stop class="sm-area-top" offset="0"></stop>',
    '<stop class="sm-area-bottom" offset="1"></stop>',
    '</linearGradient></defs>',
    area.length > 0 ? '<path class="sm-area" fill="url(#' + gradientId + ')" d="' + area.join(" ") + '"></path>' : "",
    '<path class="sm-line ' + lineClass + '" d="' + line.join(" ") + '"></path>',
    '</svg>',
  ];

  // 当前值圆点：只在最新一次采样有读数时画（用百分比定位，避免 preserveAspectRatio=none 把圆压扁）。
  var lastSegment = segments.length > 0 ? segments[segments.length - 1] : null;
  var lastPoint = lastSegment && lastSegment.length > 0 ? lastSegment[lastSegment.length - 1] : null;
  var newestHasValue = history.length > 0 && isNum(history[history.length - 1][key]);
  if (lastPoint && newestHasValue) {
    parts.push(
      '<span class="sm-spark-dot" style="left:' + ((lastPoint.x / SPARK_W) * 100).toFixed(1) + '%;top:' +
      ((lastPoint.y / SPARK_H) * 100).toFixed(1) + '%"></span>'
    );
  }

  parts.push("</div>");
  return parts.join("");
}

function hasAnyTrend(history) {
  var keys = ["cpu", "mem", "gpu"];
  for (var k = 0; k < keys.length; k++) {
    var segments = sparkSegments(history, keys[k]);
    var total = 0;
    for (var i = 0; i < segments.length; i++) total += segments[i].length;
    if (total >= 2) return true;
  }

  return false;
}

// ---- 各条车道 -------------------------------------------------------------

function renderCpuLane(ctx, snapshot, showTemp, history) {
  var cpu = isNum(snapshot.cpuPercent) ? clampPercent(snapshot.cpuPercent) : null;
  var temp = showTemp ? pickTemperature(snapshot) : null;
  var meta = "";
  if (temp) {
    meta = '<span class="sm-temp' + tempTone(temp.celsius) + '">' + text(temp.celsius, "°C") + '</span>';
    if (temp.source && temp.source !== "CPU") {
      meta += '<span class="sm-src">' + escapeHtml(temp.source) + '</span>';
    }
  }

  return [
    '<section class="sm-meter sm-meter-cpu" style="--sm-accent:var(--data-cpu)">',
    '<div class="sm-lane-head">',
    '<span class="sm-dot" aria-hidden="true"></span>',
    '<span class="sm-mname">CPU</span>',
    meta ? '<span class="sm-head-meta sm-cpu-meta">' + meta + '</span>' : '<span class="sm-head-meta"></span>',
    pctHtml(cpu, "sm-cpu-pct", "CPU 占用 " + text(cpu, "%")),
    '</div>',
    barHtml(cpu),
    sparkHtml(history, "cpu", "cpu", "sm-line-cpu"),
    '</section>',
  ].join("");
}

function renderMemLane(snapshot, history) {
  var total = isNum(snapshot.memoryTotalMb) ? snapshot.memoryTotalMb : 0;
  var used = isNum(snapshot.memoryUsedMb) ? snapshot.memoryUsedMb : null;
  var ratio = total > 0 && used != null ? clampPercent((used / total) * 100) : null;
  return [
    '<section class="sm-meter sm-meter-mem" style="--sm-accent:var(--data-mem)">',
    '<div class="sm-lane-head">',
    '<span class="sm-dot" aria-hidden="true"></span>',
    '<span class="sm-mname">内存</span>',
    '<span class="sm-head-meta sm-mem-note">' + escapeHtml(memoryText(used, total)) + '</span>',
    pctHtml(ratio, "sm-mem-pct", "内存占用 " + text(ratio, "%")),
    '</div>',
    barHtml(ratio),
    sparkHtml(history, "mem", "mem", "sm-line-mem"),
    '</section>',
  ].join("");
}

function renderGpuLane(ctx, gpu, opts, history, index) {
  var name = gpu && gpu.name ? String(gpu.name) : "GPU";
  var vendor = gpu && gpu.vendor ? String(gpu.vendor) : "";
  var util = gpu && isNum(gpu.utilizationPercent) ? clampPercent(gpu.utilizationPercent) : null;
  var accent = gpuAccent(ctx.theme, vendor);
  var title = name + (vendor ? " · " + vendor : "");

  var metaParts = [];
  if (name && name !== "GPU") {
    metaParts.push('<span class="sm-model" title="' + escapeHtml(title) + '">' + escapeHtml(name) + '</span>');
  }

  if (opts.showTemp && gpu && isNum(gpu.temperatureCelsius)) {
    metaParts.push('<span class="sm-temp' + tempTone(gpu.temperatureCelsius) + '">' +
      text(gpu.temperatureCelsius, "°C") + '</span>');
  }

  var sub = [];
  if (opts.showMem) {
    sub.push('<span class="sm-sub-item">显存 ' +
      escapeHtml(memoryText(gpu && gpu.memoryUsedMb, gpu && gpu.memoryTotalMb)) + '</span>');
  }

  if (opts.showFan && gpu && isNum(gpu.fanPercent)) {
    sub.push('<span class="sm-sub-item">显卡风扇 ' + text(gpu.fanPercent, "%") + '</span>');
  }

  if (opts.showPower && gpu && isNum(gpu.powerWatts)) {
    sub.push('<span class="sm-sub-item">' + text(gpu.powerWatts, " W", 1) + '</span>');
  }

  return [
    '<section class="sm-meter sm-meter-gpu" style="--sm-accent:' + escapeHtml(accent) + '">',
    '<div class="sm-lane-head">',
    '<span class="sm-dot" aria-hidden="true"></span>',
    '<span class="sm-mname">GPU</span>',
    metaParts.length > 0
      ? '<span class="sm-head-meta sm-gpu-meta">' + metaParts.join("") + '</span>'
      : '<span class="sm-head-meta"></span>',
    pctHtml(util, "sm-gpu-pct", name + " 占用 " + text(util, "%")),
    '</div>',
    barHtml(util),
    sub.length > 0 ? '<div class="sm-sub">' + sub.join("") + '</div>' : "",
    sparkHtml(history, "gpu", "gpu-" + index, "sm-line-gpu"),
    '</section>',
  ].join("");
}

function renderFans(snapshot, showFan) {
  var fans = snapshot.fans || [];
  if (!showFan || fans.length === 0) return "";
  var parts = [];
  for (var i = 0; i < fans.length; i++) {
    var label = fans[i] && fans[i].label ? String(fans[i].label) : "风扇";
    parts.push('<span class="sm-fan-item"><span class="sm-fan-label">' + escapeHtml(label) + '</span>' +
      text(fans[i] && fans[i].rpm, " RPM") + '</span>');
  }

  return '<div class="sm-fans"><span class="sm-fans-title">风扇</span>' + parts.join("") + '</div>';
}

function skinOf(ctx) {
  return ctx && ctx.appearance && ctx.appearance.skin === "cockpit" ? "cockpit" : "standard";
}

// ---- 驾驶舱皮肤：仪表盘（docs/design/48）-----------------------------------
// 每条指标一个 270° 弧形表盘（刻度环 + 数据色弧 + 指针 + 中央数字读数），
// 四个表盘 2×2 排成仪表面板；矮态（iframe < 200px）切成 4 列小表盘。全部 SVG，无动画新增。

var DIAL_CX = 60;
var DIAL_CY = 60;
var DIAL_R = 46;
var DIAL_START = 135;
var DIAL_SWEEP = 270;

function dialPoint(deg, radius) {
  var rad = (deg * Math.PI) / 180;
  return { x: DIAL_CX + radius * Math.cos(rad), y: DIAL_CY + radius * Math.sin(rad) };
}

function dialTicksMarkup() {
  var out = [];
  for (var i = 0; i <= 9; i++) {
    var a = DIAL_START + (DIAL_SWEEP / 9) * i;
    var inner = dialPoint(a, 50);
    var outer = dialPoint(a, 55);
    out.push('<line class="sm-dial-tick" x1="' + inner.x.toFixed(1) + '" y1="' + inner.y.toFixed(1) +
      '" x2="' + outer.x.toFixed(1) + '" y2="' + outer.y.toFixed(1) + '"></line>');
  }
  return out.join("");
}

function dialOffsetOf(pct) {
  return ((1 - clampPercent(pct) / 100) * (DIAL_SWEEP / 360) * 100).toFixed(2);
}

function dialAngleOf(pct) {
  return (DIAL_START + (clampPercent(pct) / 100) * DIAL_SWEEP).toFixed(1);
}

function gaugeDialMarkup(percent, prevPercent) {
  var has = isNum(percent);
  var pct = has ? clampPercent(percent) : 0;
  var fromPct = isNum(prevPercent) ? clampPercent(prevPercent) : 0;
  var offset = dialOffsetOf(pct);
  var fromOffset = dialOffsetOf(fromPct);
  var angle = dialAngleOf(pct);
  var fromAngle = dialAngleOf(fromPct);
  var parts = ['<svg class="sm-gauge-dial" viewBox="0 0 120 120" preserveAspectRatio="xMidYMid meet" aria-hidden="true">'];
  parts.push('<circle class="sm-dial-rim" cx="60" cy="60" r="57"></circle>');
  parts.push(dialTicksMarkup());
  parts.push('<circle class="sm-dial-inner" cx="60" cy="60" r="36"></circle>');
  parts.push('<circle class="sm-dial-track" cx="60" cy="60" r="46" pathLength="100" stroke-dasharray="75 25" transform="rotate(135 60 60)"></circle>');
  if (has) {
    parts.push('<circle class="sm-dial-fill sm-dial-anim" cx="60" cy="60" r="46" pathLength="100" stroke-dasharray="75 100" transform="rotate(135 60 60)" style="--sm-o-from:' +
      fromOffset + ';--sm-o-to:' + offset + '"></circle>');
    parts.push('<line class="sm-dial-needle sm-dial-anim" x1="51" y1="60" x2="102" y2="60" style="--sm-a-from:' + fromAngle +
      'deg;--sm-a-to:' + angle + 'deg"></line>');
  }
  parts.push('<circle class="sm-dial-hub" cx="60" cy="60" r="3"></circle>');
  parts.push('<circle class="sm-dial-hub-in" cx="60" cy="60" r="1"></circle>');
  parts.push("</svg>");
  return parts.join("");
}

function gaugeMarkup(opts) {
  var has = isNum(opts.percent);
  var pct = has ? clampPercent(opts.percent) : null;
  var parts = [];
  parts.push('<section class="sm-gauge ' + (opts.className || "") + '" style="--sm-accent:' + escapeHtml(opts.accent) + '">');
  parts.push('<div class="sm-gauge-head">');
  parts.push('<span class="sm-dot" aria-hidden="true"></span>');
  parts.push('<span class="sm-gauge-name">' + escapeHtml(opts.name) + '</span>');
  if (opts.meta) parts.push('<span class="sm-gauge-meta">' + opts.meta + '</span>');
  parts.push('</div>');
  parts.push('<div class="sm-gauge-body">');
  parts.push(gaugeDialMarkup(pct, opts.prevPercent));
  parts.push('<div class="sm-gauge-readout" role="img" aria-label="' + escapeHtml(opts.aria) + '">');
  parts.push('<span class="sm-gauge-num">');
  parts.push('<span class="sm-gauge-pct">' + (pct == null ? "—" : Math.round(pct)) + '</span>');
  if (pct != null) parts.push('<span class="sm-gauge-unit">%</span>');
  parts.push('</span>');
  parts.push('<span class="sm-gauge-cap">' + escapeHtml(opts.caption || "占用") + '</span>');
  parts.push('</div>');
  parts.push('</div>');
  if (opts.foot) parts.push(opts.foot);
  if (opts.spark) parts.push(opts.spark);
  parts.push('</section>');
  return parts.join("");
}

function cockpitMetaHtml(parts) {
  return parts.join("");
}

function renderCockpitBody(ctx, snapshot, history, els) {
  var showTemp = settingOf(ctx, "showTemperatures", true);
  var showFan = settingOf(ctx, "showFans", true);
  var showMem = settingOf(ctx, "showGpuMemory", true);
  var showPower = settingOf(ctx, "showGpuPower", true);

  var prevMap = (els && els.cockpitPrev) || {};
  var nextMap = {};
  var gauges = [];

  // CPU
  var cpu = isNum(snapshot.cpuPercent) ? clampPercent(snapshot.cpuPercent) : null;
  var temp = showTemp ? pickTemperature(snapshot) : null;
  var cpuMeta = "";
  if (temp) {
    cpuMeta = '<span class="sm-temp' + tempTone(temp.celsius) + '">' + text(temp.celsius, "°C") + '</span>';
    if (temp.source && temp.source !== "CPU") {
      cpuMeta += '<span class="sm-src">' + escapeHtml(temp.source) + '</span>';
    }
  }
  nextMap.cpu = cpu;
  gauges.push(gaugeMarkup({
    className: "sm-gauge-cpu",
    name: "CPU",
    accent: "var(--data-cpu)",
    percent: cpu,
    prevPercent: prevMap.cpu,
    meta: cockpitMetaHtml([cpuMeta]),
    aria: "CPU 占用 " + text(cpu, "%"),
    spark: sparkHtml(history, "cpu", "cpu", "sm-line-cpu"),
  }));

  // 内存
  var total = isNum(snapshot.memoryTotalMb) ? snapshot.memoryTotalMb : 0;
  var used = isNum(snapshot.memoryUsedMb) ? snapshot.memoryUsedMb : null;
  var memRatio = total > 0 && used != null ? clampPercent((used / total) * 100) : null;
  nextMap.mem = memRatio;
  gauges.push(gaugeMarkup({
    className: "sm-gauge-mem",
    name: "内存",
    accent: "var(--data-mem)",
    percent: memRatio,
    prevPercent: prevMap.mem,
    meta: cockpitMetaHtml(['<span class="sm-mem-note">' + escapeHtml(memoryText(used, total)) + '</span>']),
    aria: "内存占用 " + text(memRatio, "%"),
    spark: sparkHtml(history, "mem", "mem", "sm-line-mem"),
  }));

  // GPU（每块一张表盘）
  var gpus = snapshot.gpus || [];
  for (var i = 0; i < gpus.length; i++) {
    var gpu = gpus[i];
    var gpuName = gpu && gpu.name ? String(gpu.name) : "GPU";
    var vendor = gpu && gpu.vendor ? String(gpu.vendor) : "";
    var util = gpu && isNum(gpu.utilizationPercent) ? clampPercent(gpu.utilizationPercent) : null;
    var accent = gpuAccent(ctx.theme, vendor);
    var title = gpuName + (vendor ? " · " + vendor : "");
    var metaParts = [];
    if (gpuName && gpuName !== "GPU") {
      metaParts.push('<span class="sm-model" title="' + escapeHtml(title) + '">' + escapeHtml(gpuName) + '</span>');
    }
    if (showTemp && gpu && isNum(gpu.temperatureCelsius)) {
      metaParts.push('<span class="sm-temp' + tempTone(gpu.temperatureCelsius) + '">' +
        text(gpu.temperatureCelsius, "°C") + '</span>');
    }
    var sub = [];
    if (showMem) {
      sub.push('<span class="sm-sub-item">显存 ' +
        escapeHtml(memoryText(gpu && gpu.memoryUsedMb, gpu && gpu.memoryTotalMb)) + '</span>');
    }
    if (showFan && gpu && isNum(gpu.fanPercent)) {
      sub.push('<span class="sm-sub-item">显卡风扇 ' + text(gpu.fanPercent, "%") + '</span>');
    }
    if (showPower && gpu && isNum(gpu.powerWatts)) {
      sub.push('<span class="sm-sub-item">' + text(gpu.powerWatts, " W", 1) + '</span>');
    }
    var gpuKey = "gpu" + i;
    nextMap[gpuKey] = util;
    gauges.push(gaugeMarkup({
      className: "sm-gauge-gpu",
      name: gpus.length > 1 ? "GPU " + (i + 1) : "GPU",
      accent: accent,
      percent: util,
      prevPercent: prevMap[gpuKey],
      meta: cockpitMetaHtml(metaParts),
      aria: gpuName + " 占用 " + text(util, "%"),
      foot: sub.length > 0 ? '<div class="sm-sub">' + sub.join("") + '</div>' : "",
      spark: sparkHtml(history, "gpu", "gpu-" + i, "sm-line-gpu"),
    }));
  }

  if (els) els.cockpitPrev = nextMap;

  var parts = ['<div class="sm-body sm-body-cockpit">'];
  parts.push('<div class="sm-gauge-grid">' + gauges.join("") + '</div>');
  if (gpus.length === 0) {
    parts.push('<div class="sm-empty">未检测到显卡</div>');
  }
  if (!hasAnyTrend(history)) {
    parts.push('<div class="sm-trend-empty">正在积累趋势…</div>');
  }
  parts.push(renderFans(snapshot, showFan));
  parts.push("</div>");
  return parts.join("");
}

function renderBody(ctx, snapshot, history, els) {
  if (skinOf(ctx) === "cockpit") {
    return renderCockpitBody(ctx, snapshot, history, els);
  }

  var showTemp = settingOf(ctx, "showTemperatures", true);
  var showFan = settingOf(ctx, "showFans", true);
  var showMem = settingOf(ctx, "showGpuMemory", true);
  var showPower = settingOf(ctx, "showGpuPower", true);

  var gpus = snapshot.gpus || [];
  var lanes = [renderCpuLane(ctx, snapshot, showTemp, history), renderMemLane(snapshot, history)];
  for (var i = 0; i < gpus.length; i++) {
    lanes.push(renderGpuLane(ctx, gpus[i], {
      showTemp: showTemp,
      showFan: showFan,
      showMem: showMem,
      showPower: showPower,
    }, history, i));
  }

  var parts = ['<div class="sm-body">'];
  parts.push('<div class="sm-lanes">' + lanes.join("") + '</div>');
  if (gpus.length === 0) {
    parts.push('<div class="sm-empty">未检测到显卡</div>');
  }

  if (!hasAnyTrend(history)) {
    parts.push('<div class="sm-trend-empty">正在积累趋势…</div>');
  }

  parts.push(renderFans(snapshot, showFan));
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

  // 皮肤切换重绘复用同一份快照时不重复记历史点（否则趋势会突然多一个重复样本）。
  els.snapshot = snapshot;
  if (els.historySnapshot !== snapshot) {
    els.historySnapshot = snapshot;
    els.history.push(sampleHistory(snapshot));
    while (els.history.length > MAX_HISTORY) {
      els.history.shift();
    }
  }

  var scrollTop = els.el.scrollTop || 0;
  els.body.innerHTML = renderBody(ctx, snapshot, els.history, els);
  els.el.scrollTop = scrollTop;
}

// ---- 采样 -----------------------------------------------------------------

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
  // 收趋势的阈值必须 ≥ 展开趋势所需的高度（4 条车道带趋势约需 420px）：
  // 旧阈值 300 在 300~420 之间会「既显示趋势、又装不下」→ 卡片出现滚动条。
  el.classList.toggle("is-dense", h != null && h < 430);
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
      snapshot: null,
      historySnapshot: null,
      cockpitPrev: {},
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

  onAppearanceChanged: function () {
    // 皮肤切换（标准 ⇄ cockpit）要重绘：两种皮肤的表盘 / 车道标记结构不同。
    if (!this.els || !this.els.snapshot || !this.els.body || !this.ctx) return;
    var scrollTop = this.els.el ? this.els.el.scrollTop || 0 : 0;
    this.els.body.innerHTML = renderBody(this.ctx, this.els.snapshot, this.els.history, this.els);
    if (this.els.el) this.els.el.scrollTop = scrollTop;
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
        this.els.el.classList.remove("is-dense");
      }
    }
  },
});
})();
