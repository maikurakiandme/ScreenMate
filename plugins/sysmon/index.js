// 系统监控插件（内置，数据来自宿主数据桥 system.stats）。
// 数据结构见 src/ScreenMate.Core/Monitoring/SystemSnapshot.cs；规范见 docs/design/42-plugin-standard.md。
// 状态全部挂在实例上（重挂 = 全新实例）；显卡厂商标识色来自 manifest 的 theme.providers。
(function () {

function settingOf(ctx, key, fallback) {
  var raw = ctx.settings ? ctx.settings[key] : undefined;
  if (raw === undefined || raw === null) return fallback;
  if (typeof raw === "boolean") return raw;
  if (typeof raw === "string") return raw === "true" ? true : raw === "false" ? false : fallback;
  return fallback;
}

function intervalOf(ctx) {
  var raw = ctx.settings && ctx.settings.intervalSeconds;
  var seconds = typeof raw === "number" ? raw : parseInt(raw, 10);
  return Math.min(Math.max(isNaN(seconds) ? 2 : seconds, 1), 60) * 1000;
}

// ---- 取值与格式化 ---------------------------------------------------------

function isNum(v) {
  return typeof v === "number" && !isNaN(v);
}

// 没有数据一律显示「—」（不显示 0：0 与「没测到」是两回事）。
function text(v, suffix, digits) {
  if (!isNum(v)) return "—";
  var fixed = digits === undefined ? Math.round(v) : v.toFixed(digits);
  return fixed + (suffix || "");
}

function tempClass(c) {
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
  return (hit && hit.accent) || "var(--text-secondary)";
}

// 温度读数：优先真 CPU 温度（主板传感器），其次 ACPI 热区（笔记本=机身温度）。
function pickTemperature(snapshot) {
  if (!snapshot || !snapshot.temperatures || !snapshot.temperatures.length) return null;
  for (var i = 0; i < snapshot.temperatures.length; i++) {
    if (snapshot.temperatures[i].label === "CPU") return snapshot.temperatures[i];
  }
  return snapshot.temperatures[0];
}

// ---- GPU 列表 -------------------------------------------------------------

function ensureGpuNodes(ctx, els, gpus) {
  var host = ctx.root.querySelector(".sm-gpus");
  if (!host) return;

  // 显卡数量或顺序变了才重建 DOM（每 2 秒重建会闪）。
  var gpuNodes = els.gpuNodes;
  var same = gpuNodes.length === gpus.length;
  if (same) {
    for (var i = 0; i < gpus.length; i++) {
      if (gpuNodes[i].name !== gpus[i].name) { same = false; break; }
    }
  }
  if (same) return;

  host.innerHTML = "";
  gpuNodes = [];
  els.gpuNodes = gpuNodes;
  for (var j = 0; j < gpus.length; j++) {
    var gpu = gpus[j];
    var block = document.createElement("div");
    block.className = "sm-gpu";
    block.innerHTML = [
      '<div class="sm-gpu-head">',
      '<span class="sm-gpu-dot"></span>',
      '<span class="sm-gpu-name"></span>',
      '<span class="sm-gpu-vendor"></span>',
      '</div>',
      '<div class="sm-gpu-metrics">',
      '<span class="sm-spacer"></span>',
      '<span class="sm-bar"><span class="sm-fill sm-gpu-fill"></span></span>',
      '<span class="sm-pct">—</span>',
      '<span class="sm-note sm-gpu-note"></span>',
      '</div>',
      '<div class="sm-gpu-meta"></div>',
    ].join("");

    block.querySelector(".sm-gpu-dot").style.background = gpuAccent(ctx.theme, gpu.vendor);
    block.querySelector(".sm-gpu-name").textContent = gpu.name;
    block.querySelector(".sm-gpu-vendor").textContent = gpu.vendor || "";

    host.appendChild(block);
    gpuNodes.push({
      name: gpu.name,
      fill: block.querySelector(".sm-gpu-fill"),
      pct: block.querySelector(".sm-pct"),
      note: block.querySelector(".sm-gpu-note"),
      meta: block.querySelector(".sm-gpu-meta"),
    });
  }
}

// ---- 渲染 -----------------------------------------------------------------

function render(ctx, els, snapshot) {
  var showTemp = settingOf(ctx, "showTemperatures", true);
  var showFan = settingOf(ctx, "showFans", true);
  var showMem = settingOf(ctx, "showGpuMemory", true);
  var showPower = settingOf(ctx, "showGpuPower", true);

  // 宿主第一次采样还没完成（快照时间为空）→ 先显示「采样中」，不要报 0% / 「未检测到显卡」。
  var pending = !!(snapshot.sampledAt && snapshot.sampledAt.indexOf("0001-01-01") === 0);
  if (pending) {
    els.cpuPct.textContent = "采样中…";
    els.gpuEmpty.textContent = "采样中…";
    els.gpuEmpty.style.display = "";
    return;
  }

  // CPU
  var cpu = isNum(snapshot.cpuPercent) ? snapshot.cpuPercent : null;
  els.cpuPct.textContent = text(cpu, "%");
  els.cpuFill.style.width = Math.min(100, cpu || 0) + "%";

  var temp = pickTemperature(snapshot);
  if (showTemp && temp) {
    els.cpuTemp.textContent = text(temp.celsius, "°C");
    els.cpuTemp.className = "sm-note sm-temp" + tempClass(temp.celsius);
    els.cpuSrc.textContent = temp.source === "CPU" ? "" : temp.source;
    els.cpuSrc.style.display = temp.source === "CPU" ? "none" : "";
  } else {
    els.cpuTemp.textContent = "";
    els.cpuSrc.textContent = "";
  }

  // 内存
  var memTotal = isNum(snapshot.memoryTotalMb) ? snapshot.memoryTotalMb : 0;
  var memUsed = isNum(snapshot.memoryUsedMb) ? snapshot.memoryUsedMb : 0;
  var memRatio = memTotal > 0 ? (memUsed / memTotal) * 100 : 0;
  els.memPct.textContent = text(memTotal > 0 ? memRatio : null, "%");
  els.memFill.style.width = Math.min(100, memRatio) + "%";
  els.memNote.textContent = memoryText(memUsed, memTotal);

  // 风扇（机箱风扇：WMI Win32_Fan，笔记本通常不暴露）→ 没有数据就整行隐藏，不拿「—」占位。
  var fans = snapshot.fans || [];
  if (showFan && fans.length) {
    els.fanRow.style.display = "";
    var parts = [];
    for (var i = 0; i < fans.length; i++) {
      parts.push(fans[i].label + " " + text(fans[i].rpm, " RPM"));
    }
    els.fanNote.textContent = parts.join(" · ");
  } else {
    els.fanRow.style.display = "none";
  }

  // GPU
  var gpus = snapshot.gpus || [];
  ensureGpuNodes(ctx, els, gpus);
  var gpuNodes = els.gpuNodes;
  els.gpuEmpty.textContent = "未检测到显卡";
  els.gpuEmpty.style.display = gpus.length ? "none" : "";

  for (var g = 0; g < gpus.length && g < gpuNodes.length; g++) {
    var gpu = gpus[g];
    var node = gpuNodes[g];

    var util = isNum(gpu.utilizationPercent) ? gpu.utilizationPercent : null;
    node.pct.textContent = text(util, "%");
    node.fill.style.width = Math.min(100, util || 0) + "%";

    var notes = [];
    if (showTemp && isNum(gpu.temperatureCelsius)) {
      notes.push(text(gpu.temperatureCelsius, "°C"));
    }
    // 风扇：读不到就不显示（笔记本显卡的 fan.speed 往往是 N/A）。
    if (showFan && isNum(gpu.fanPercent)) {
      notes.push("风扇 " + text(gpu.fanPercent, "%"));
    }
    if (showPower && isNum(gpu.powerWatts)) {
      notes.push(text(gpu.powerWatts, " W", 1));
    }
    node.note.textContent = notes.join(" · ");
    node.note.className = "sm-note sm-gpu-note" + (showTemp ? tempClass(gpu.temperatureCelsius) : "");

    if (showMem) {
      node.meta.textContent = "显存 " + memoryText(gpu.memoryUsedMb, gpu.memoryTotalMb);
      node.meta.style.display = "";
    } else {
      node.meta.style.display = "none";
    }
  }
}

async function tick(ctx, els) {
  try {
    var snapshot = await ctx.bridge.call("system.stats");
    if (!snapshot) return;
    render(ctx, els, snapshot);
  } catch (err) {
    els.cpuPct.textContent = "不可用";
  }
}

function startTimer(ctx, els) {
  if (els.timer) return;
  tick(ctx, els);
  els.timerCtx = ctx;
  els.timer = ctx.setInterval(function () { tick(ctx, els); }, intervalOf(ctx));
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

// 自适应（docs/research/10）：卡片很窄时收起「备注 / 来源」等次要信息，保住主读数。
function syncCompact(ctx, width) {
  var root = ctx.root.querySelector(".sysmon");
  if (root) {
    root.classList.toggle("compact", width > 0 && width < 200);
  }
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = [
      '<div class="sysmon">',
      '<div class="sm-sys">',
      '<div class="sm-row sm-row-metric">',
      '<span class="sm-name">CPU</span>',
      '<span class="sm-bar"><span class="sm-fill sm-cpu-fill"></span></span>',
      '<span class="sm-pct sm-cpu-pct">—</span>',
      '<span class="sm-note sm-cpu-temp"></span>',
      '<span class="sm-src"></span>',
      '</div>',
      '<div class="sm-row sm-row-metric">',
      '<span class="sm-name">内存</span>',
      '<span class="sm-bar"><span class="sm-fill sm-mem-fill"></span></span>',
      '<span class="sm-pct sm-mem-pct">—</span>',
      '<span class="sm-note sm-mem-note"></span>',
      '</div>',
      '<div class="sm-row sm-fan-row" style="display:none">',
      '<span class="sm-name">风扇</span>',
      '<span class="sm-note sm-fan-note"></span>',
      '</div>',
      '</div>',
      '<div class="sm-gpus"></div>',
      '<div class="sm-empty">未检测到显卡</div>',
      '</div>',
    ].join("");

    this.els = {
      cpuPct: ctx.root.querySelector(".sm-cpu-pct"),
      cpuFill: ctx.root.querySelector(".sm-cpu-fill"),
      cpuTemp: ctx.root.querySelector(".sm-cpu-temp"),
      cpuSrc: ctx.root.querySelector(".sm-src"),
      memPct: ctx.root.querySelector(".sm-mem-pct"),
      memFill: ctx.root.querySelector(".sm-mem-fill"),
      memNote: ctx.root.querySelector(".sm-mem-note"),
      fanRow: ctx.root.querySelector(".sm-fan-row"),
      fanNote: ctx.root.querySelector(".sm-fan-note"),
      gpuEmpty: ctx.root.querySelector(".sm-empty"),
      timer: null,
      timerCtx: null,
      gpuNodes: [],
    };
  },

  start: function () {
    startTimer(this.ctx, this.els);
    syncCompact(this.ctx, this.ctx.size && this.ctx.size.w);
  },

  onSizeChanged: function (size) {
    syncCompact(this.ctx, size && size.w);
  },

  onSettingsChanged: function (settings) {
    this.ctx.settings = settings;
    stopTimer(this.els);
    startTimer(this.ctx, this.els);
  },

  dispose: function () {
    stopTimer(this.els);
    this.els.gpuNodes = [];
  },
});
})();
