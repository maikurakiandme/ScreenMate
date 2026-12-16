// 压测 / 性能度量（docs/research/10-scale-to-100-plugins.md §6）。
// 仅当页面 URL 带 ?perf=1 或 ?stress=N 时启用；正常运行时零开销、不定义 window.ScreenPerf。
// 宿主（--perf-probe）通过 ExecuteScriptAsync 调 window.ScreenPerf.report() 取结果。
(function () {
  "use strict";

  const params = new URLSearchParams(window.location.search);
  if (!params.has("perf") && !params.has("stress")) return;

  const frames = [];
  let last = performance.now();

  function loop(now) {
    const delta = now - last;
    last = now;
    if (delta > 0 && delta < 5000) frames.push(delta);
    if (frames.length > 900) frames.shift();
    requestAnimationFrame(loop);
  }

  requestAnimationFrame(loop);

  const longTasks = [];
  try {
    new PerformanceObserver(function (list) {
      list.getEntries().forEach(function (entry) {
        longTasks.push(Math.round(entry.duration));
        if (longTasks.length > 200) longTasks.shift();
      });
    }).observe({ entryTypes: ["longtask"] });
  } catch (err) {
    // 不支持 longtask 的运行时：留空
  }

  function percentile(sorted, q) {
    if (!sorted.length) return 0;
    const index = Math.min(sorted.length - 1, Math.floor(sorted.length * q));
    return +sorted[index].toFixed(2);
  }

  window.ScreenPerf = {
    report: function () {
      const sorted = frames.slice().sort(function (a, b) {
        return a - b;
      });
      const memory = performance.memory
        ? {
            usedMB: Math.round(performance.memory.usedJSHeapSize / 1048576),
            totalMB: Math.round(performance.memory.totalJSHeapSize / 1048576),
          }
        : null;
      return {
        viewport: {
          w: window.innerWidth,
          h: window.innerHeight,
          dpr: window.devicePixelRatio || 1,
        },
        frames: frames.length,
        frameP50Ms: percentile(sorted, 0.5),
        frameP95Ms: percentile(sorted, 0.95),
        frameMaxMs: sorted.length ? +sorted[sorted.length - 1].toFixed(2) : 0,
        longTasks: longTasks.length,
        maxLongTaskMs: longTasks.length ? Math.max.apply(null, longTasks) : 0,
        memory: memory,
        cards: document.querySelectorAll(".plugin").length,
        registered: window.PluginHost && window.PluginHost.readyCount ? window.PluginHost.readyCount() : -1,
        pluginErrors: window.__smPluginErrors || [],
        csp: (window.__smCspViolations || []).slice(0, 3),
        plugins: window.PluginHost ? window.PluginHost.count() : 0,
        tier: window.ScreenEffects ? window.ScreenEffects.currentTier() : null,
        litCards: document.querySelectorAll(".plugin[data-sm-lit]").length,
        lightSources: window.ScreenEffects && window.ScreenEffects.lightCount
          ? window.ScreenEffects.lightCount()
          : -1,
        effects: window.ScreenEffects && window.ScreenEffects.debugInfo
          ? window.ScreenEffects.debugInfo()
          : null,
      };
    },
  };
})();
