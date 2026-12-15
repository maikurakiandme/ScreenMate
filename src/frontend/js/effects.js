// 副屏效果层（docs/research/10-scale-to-100-plugins.md §4 / §5）：
// 1. 氛围光：共享一张全屏低分辨率 canvas 画光场 + 给受影响卡片写 CSS 变量
//    （卡片 ::after 用径向渐变承接；不做逐像素遮挡/折射）。
//    API：插件通过 ctx.light.set({ color, intensity, radius, falloff }) 注册自己的光源。
// 2. 动画预算 + 性能档位：按档位限制同时播放动画的卡片数，超出预算的暂停。
//
// 只依赖 DOM；不需要插件配合（插件正常写 CSS 动画即可被预算管理）。
(function () {
  "use strict";

  const MAX_LIGHTS = 4;

  // 档位配置：同时播放动画的卡片数上限、是否启用光效。
  const TIERS = {
    performance: { animCards: 16, lights: true },
    balanced: { animCards: 6, lights: true },
    saver: { animCards: 0, lights: false },
  };

  let tier = "balanced";
  // 自动降级等级（0 = 正常；1 = 动画预算减半；2 = 暂停全部动画；3 = 连光效一起关）。
  // 由帧时间看门狗触发（docs/research/10 P2）：4K / 弱 GPU 上宁可降观感也不卡。
  let degradeLevel = 0;
  // 电池供电（宿主推 powerState）：动画预算减半（不落盘，接回电源恢复）。
  let ecoMode = false;
  let canvas = null;
  let context = null;
  let cardsMap = null; // Map<pluginId, card element>（PluginHost 共享）
  let paused = false;

  const lights = new Map(); // pluginId -> { color, intensity, radius, falloff }
  const litCards = new Set(); // 当前带光效变量的卡片
  let dirty = false;
  let rafHandle = 0;
  let lastPaint = 0;

  let budgetTimer = null;
  const pausedByUs = new Set(); // 被预算暂停的 Animation 对象
  let lastActiveCount = 0;
  let lastPaintAt = 0;

  function clamp(value, min, max) {
    return Math.min(max, Math.max(min, value));
  }

  /// 把 CSS 颜色解析成 [r,g,b]（只支持 #rgb / #rrggbb / rgb() / rgba()；认不出回退白色）。
  function parseColor(text) {
    const input = String(text || "").trim();
    let match = /^#([0-9a-f]{3})$/i.exec(input);
    if (match) {
      const hex = match[1];
      return [
        parseInt(hex[0] + hex[0], 16),
        parseInt(hex[1] + hex[1], 16),
        parseInt(hex[2] + hex[2], 16),
      ];
    }

    match = /^#([0-9a-f]{6})$/i.exec(input);
    if (match) {
      const hex = match[1];
      return [
        parseInt(hex.slice(0, 2), 16),
        parseInt(hex.slice(2, 4), 16),
        parseInt(hex.slice(4, 6), 16),
      ];
    }

    match = /^rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)/i.exec(input);
    if (match) {
      return [
        Math.round(clamp(parseFloat(match[1]), 0, 255)),
        Math.round(clamp(parseFloat(match[2]), 0, 255)),
        Math.round(clamp(parseFloat(match[3]), 0, 255)),
      ];
    }

    return [255, 255, 255];
  }

  // ---- 光场 --------------------------------------------------------------------

  function tierConfig() {
    return TIERS[tier] || TIERS.balanced;
  }

  /// 实际生效配置 = 档位配置叠加自动降级等级。
  function effectiveConfig() {
    const base = tierConfig();
    let animCards = base.animCards;
    let lightsOn = base.lights;
    if (degradeLevel >= 1) animCards = Math.floor(animCards / 2);
    if (degradeLevel >= 2) animCards = 0;
    if (degradeLevel >= 3) lightsOn = false;
    if (ecoMode) animCards = Math.floor(animCards / 2);
    return { animCards: animCards, lights: lightsOn };
  }


  function lightSet(id, el, options) {
    if (lights.size >= MAX_LIGHTS && !lights.has(id)) {
      // 超过上限：忽略新光源（容器状态不报错，只记一条日志）。
      if (window.ScreenMate && window.ScreenMate.bridge) {
        window.ScreenMate.bridge.call("log", { message: "光效数量已达上限（" + MAX_LIGHTS + "），忽略：" + id }).catch(function () {});
      }
      return;
    }

    const color = typeof options.color === "string" && options.color.trim() ? options.color.trim() : "#ffffff";
    lights.set(id, {
      el: el,
      color: color,
      rgb: parseColor(color),
      intensity: clamp(Number(options.intensity) || 0.8, 0.05, 1.5),
      radius: clamp(Number(options.radius) || 360, 40, 1600),
      falloff: clamp(Number(options.falloff) || 2, 0.5, 4),
    });

    requestPaint();
  }

  function lightClear(id) {
    if (lights.delete(id)) {
      requestPaint();
    }
  }

  function requestPaint() {
    dirty = true;
    if (rafHandle) return;
    if (typeof requestAnimationFrame !== "function") return;
    rafHandle = requestAnimationFrame(paint);
  }

  function paint(now) {
    rafHandle = 0;
    if (!dirty) return;

    // ≤30fps：变化不频繁的光场不需要 60fps。
    if (now - lastPaint < 32) {
      rafHandle = requestAnimationFrame(paint);
      return;
    }

    lastPaint = now;
    dirty = false;
    render();
  }

  function render() {
    if (!canvas) return;
    const cfg = effectiveConfig();
    const width = canvas.clientWidth || 0;
    const height = canvas.clientHeight || 0;

    if (!context || width <= 0 || height <= 0) return;

    const active = [];
    if (cfg.lights && !paused) {
      lights.forEach(function (light) {
        if (light.el && light.el.isConnected) {
          const rect = light.el.getBoundingClientRect();
          if (rect.width > 0 && rect.height > 0) {
            active.push({
              x: rect.left + rect.width / 2,
              y: rect.top + rect.height / 2,
              light: light,
            });
          }
        }
      });
    }

    // 画光场（低分辨率，1/4）：全屏只画几个径向渐变，成本可忽略。
    const scale = 0.25;
    const cw = Math.max(1, Math.round(width * scale));
    const ch = Math.max(1, Math.round(height * scale));
    if (canvas.width !== cw || canvas.height !== ch) {
      canvas.width = cw;
      canvas.height = ch;
    }

    context.setTransform(1, 0, 0, 1, 0, 0);
    context.clearRect(0, 0, cw, ch);
    context.globalCompositeOperation = "lighter";

    active.forEach(function (item) {
      const light = item.light;
      const radius = light.radius * scale;
      const cx = item.x * scale;
      const cy = item.y * scale;
      const gradient = context.createRadialGradient(cx, cy, 0, cx, cy, radius);
      const rgb = light.rgb;
      const alpha = (0.32 * light.intensity).toFixed(3);
      gradient.addColorStop(0, "rgba(" + rgb[0] + "," + rgb[1] + "," + rgb[2] + "," + alpha + ")");
      gradient.addColorStop(1, "rgba(" + rgb[0] + "," + rgb[1] + "," + rgb[2] + ",0)");
      context.fillStyle = gradient;
      context.fillRect(cx - radius, cy - radius, radius * 2, radius * 2);
    });

    lastActiveCount = active.length;
    lastPaintAt = Date.now();
    applyCardLights(active);
  }

  function applyCardLights(active) {
    if (!cardsMap || cardsMap.size === 0) {
      litCards.clear();
      return;
    }

    cardsMap.forEach(function (el) {
      if (!el.isConnected) return;

      let best = null;
      let bestStrength = 0;
      const rect = el.getBoundingClientRect();
      const centerX = rect.left + rect.width / 2;
      const centerY = rect.top + rect.height / 2;

      active.forEach(function (item) {
        const dx = item.x - centerX;
        const dy = item.y - centerY;
        const distance = Math.sqrt(dx * dx + dy * dy);
        if (distance >= item.light.radius) return;
        const falloff = Math.pow(1 - distance / item.light.radius, item.light.falloff);
        const strength = item.light.intensity * falloff;
        if (strength > bestStrength) {
          bestStrength = strength;
          best = { item: item, dx: dx, dy: dy };
        }
      });

      if (best && bestStrength > 0.01) {
        const light = best.item.light;
        // 光源方向换算成卡片内的百分比（径向渐变的圆心）。
        const xPercent = clamp(50 + (best.dx / Math.max(1, rect.width)) * 50, 0, 100);
        const yPercent = clamp(50 + (best.dy / Math.max(1, rect.height)) * 50, 0, 100);
        el.style.setProperty("--sm-light-color", light.color);
        el.style.setProperty("--sm-light-x", xPercent.toFixed(1) + "%");
        el.style.setProperty("--sm-light-y", yPercent.toFixed(1) + "%");
        el.style.setProperty("--sm-light-strength", clamp(bestStrength * 0.6, 0, 0.5).toFixed(3));
        el.dataset.smLit = "1";
        litCards.add(el);
      } else if (litCards.has(el)) {
        el.style.removeProperty("--sm-light-color");
        el.style.removeProperty("--sm-light-x");
        el.style.removeProperty("--sm-light-y");
        el.style.removeProperty("--sm-light-strength");
        delete el.dataset.smLit;
        litCards.delete(el);
      }
    });
  }

  function clearAllLights() {
    litCards.forEach(function (el) {
      el.style.removeProperty("--sm-light-color");
      el.style.removeProperty("--sm-light-x");
      el.style.removeProperty("--sm-light-y");
      el.style.removeProperty("--sm-light-strength");
      delete el.dataset.smLit;
    });
    litCards.clear();
  }

  // ---- 动画预算 ----------------------------------------------------------------

  function collectAnimations(el) {
    if (!el || typeof el.getAnimations !== "function") return [];
    try {
      return el.getAnimations({ subtree: true });
    } catch (err) {
      return [];
    }
  }

  /// 扫描所有卡片：预算内的卡片动画放行，超出的暂停；预算变大时恢复被我们暂停的。
  function enforceAnimationBudget() {
    const budget = paused ? 0 : effectiveConfig().animCards;
    let remaining = budget;

    if (cardsMap) {
      cardsMap.forEach(function (el) {
        if (!el.isConnected) return;
        const anims = collectAnimations(el);
        if (!anims.length) return;

        const animating = anims.some(function (a) {
          return a.playState === "running" || a.playState === "pending";
        }) || anims.some(function (a) {
          return pausedByUs.has(a);
        });
        if (!animating) return;

        if (remaining > 0) {
          remaining--;
          anims.forEach(function (a) {
            if (pausedByUs.has(a)) {
              pausedByUs.delete(a);
              try {
                a.play();
              } catch (err) {
                // 已失效的动画忽略
              }
            }
          });
          return;
        }

        anims.forEach(function (a) {
          if (a.playState === "running" || a.playState === "pending") {
            try {
              a.pause();
              pausedByUs.add(a);
            } catch (err) {
              // 忽略
            }
          }
        });
      });
    }

    // 档位变化 / 恢复后，把不在卡片集合里的旧暂停记录清掉。
    pausedByUs.forEach(function (a) {
      if (a.playState === "idle" || !a.effect) pausedByUs.delete(a);
    });
  }

  function restartBudgetTimer() {
    if (budgetTimer) clearInterval(budgetTimer);
    budgetTimer = setInterval(enforceAnimationBudget, 1500);
  }

  // ---- 对外 --------------------------------------------------------------------

  function configure(options) {
    canvas = options && options.canvas ? options.canvas : null;
    context = canvas ? canvas.getContext("2d") : null;
    cardsMap = options && options.cards ? options.cards : null;
    if (options && options.tier) setTier(options.tier);
    restartBudgetTimer();
    startWatchdog();
  }

  function setTier(value) {
    const next = TIERS[value] ? value : "balanced";
    if (next === tier) {
      document.documentElement.dataset.perf = tier;
      return;
    }

    tier = next;
    watchdogResetAll();
    document.documentElement.dataset.perf = tier;
    applyDegradeState();
  }

  function applyDegradeState() {
    document.documentElement.dataset.perfDegrade = String(degradeLevel);
    if (!effectiveConfig().lights) {
      clearAllLights();
    }
    enforceAnimationBudget();
    requestPaint();
  }

  function logWatchdog(message) {
    if (window.ScreenMate && window.ScreenMate.bridge && typeof window.ScreenMate.bridge.call === "function") {
      window.ScreenMate.bridge
        .call("log", { message: "性能看门狗：" + message })
        .catch(function () {});
    }
  }

  // ---- 帧时间看门狗（自适应降级）------------------------------------------------
  //
  // 判定逻辑在 watchdog-logic.js（纯函数 + node 单测）；这里只负责采帧、喂窗口、执行降级。
  const WATCHDOG_WINDOW_MS = 2000;

  const watchdogLogic = window.WatchdogLogic;
  let watchdogState = watchdogLogic ? watchdogLogic.createState(16.7) : null;
  let watchdogFrames = [];
  let watchdogLast = 0;
  let watchdogWindowStart = 0;
  let watchdogLastP95 = 0;
  let watchdogStarted = false;

  function watchdogReset() {
    watchdogFrames = [];
    watchdogLast = 0;
    watchdogWindowStart = 0;
    if (watchdogLogic && watchdogState) {
      watchdogState.bad = 0;
      watchdogState.good = 0;
    }
  }

  function watchdogResetAll() {
    watchdogReset();
    if (watchdogLogic) {
      watchdogState = watchdogLogic.createState(16.7);
    }
    degradeLevel = 0;
  }

  function percentile95(values) {
    if (!values.length) return 0;
    const sorted = values.slice().sort(function (a, b) {
      return a - b;
    });
    return sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * 0.95))];
  }

  function percentile50(values) {
    if (!values.length) return 0;
    const sorted = values.slice().sort(function (a, b) {
      return a - b;
    });
    return sorted[Math.floor(sorted.length / 2)];
  }

  function watchdogEvaluate() {
    const frames = watchdogFrames;
    watchdogFrames = [];
    if (frames.length < 8 || !watchdogLogic || !watchdogState) return;

    const p50 = percentile50(frames);
    const p95 = percentile95(frames);
    watchdogLastP95 = Math.round(p95 * 10) / 10;

    const action = watchdogLogic.evaluate(watchdogState, p50, p95);
    if (watchdogState.degradeLevel !== degradeLevel) {
      degradeLevel = watchdogState.degradeLevel;
      if (action === "degrade") {
        logWatchdog("帧时间偏高 p95=" + watchdogLastP95 + "ms / 名义 " + watchdogState.nominalMs.toFixed(1)
          + "ms → 自动降级到 " + degradeLevel + " 级");
      } else {
        logWatchdog("帧时间恢复 p95=" + watchdogLastP95 + "ms → 回到 " + degradeLevel + " 级");
      }
      applyDegradeState();
    }
  }

  function watchdogTick(now) {
    requestAnimationFrame(watchdogTick);

    if (paused || (typeof document !== "undefined" && document.hidden)) {
      watchdogReset();
      watchdogLast = now;
      return;
    }

    if (!watchdogLast) {
      watchdogLast = now;
      watchdogWindowStart = now;
      return;
    }

    const delta = now - watchdogLast;
    watchdogLast = now;

    // 页面被系统挂起 / 睡醒后的超长间隔不算卡顿。
    if (delta <= 0 || delta > 1000) {
      watchdogFrames = [];
      watchdogWindowStart = now;
      return;
    }

    watchdogFrames.push(delta);
    if (now - watchdogWindowStart >= WATCHDOG_WINDOW_MS) {
      watchdogWindowStart = now;
      watchdogEvaluate();
    }
  }

  function startWatchdog() {
    if (watchdogStarted || typeof requestAnimationFrame !== "function") return;
    watchdogStarted = true;
    requestAnimationFrame(watchdogTick);
  }

  function setPaused(value) {
    const next = !!value;
    if (next === paused) return;
    paused = next;
    enforceAnimationBudget();
    if (paused) {
      clearAllLights();
    } else {
      requestPaint();
    }
    if (paused) watchdogReset();
  }

  function refresh() {
    requestPaint();
    enforceAnimationBudget();
  }

  /// 电池供电开关（宿主 powerState 事件）：动画预算减半；接回电源恢复。
  function setBatteryMode(onBattery) {
    const next = !!onBattery;
    if (next === ecoMode) return;
    ecoMode = next;
    logWatchdog(next ? "电池供电 → 动画预算减半" : "接通电源 → 动画预算恢复");
    applyDegradeState();
  }

  window.ScreenEffects = {
    configure: configure,
    setTier: setTier,
    setPaused: setPaused,
    setBatteryMode: setBatteryMode,
    refresh: refresh,
    lightSet: lightSet,
    lightClear: lightClear,
    currentTier: function () {
      return tier;
    },
    lightCount: function () {
      return lights.size;
    },
    debugInfo: function () {
      return {
        tier: tier,
        degradeLevel: degradeLevel,
        ecoMode: ecoMode,
        animBudget: effectiveConfig().animCards,
        lightsEnabled: effectiveConfig().lights,
        watchdogP95Ms: watchdogLastP95,
        nominalFrameMs: watchdogState ? Math.round(watchdogState.nominalMs * 10) / 10 : null,
        lights: lights.size,
        active: lastActiveCount,
        cards: cardsMap ? cardsMap.size : -1,
        lit: litCards.size,
        paintedAt: lastPaintAt,
        canvas: canvas ? [canvas.clientWidth, canvas.clientHeight] : null,
        hasContext: !!context,
      };
    },
  };
})();
