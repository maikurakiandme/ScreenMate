// 帧时间看门狗纯逻辑（docs/research/10-scale-to-100-plugins.md P2）。
//
// 每 2 秒一个窗口，按窗口的 p50 / p95 决定「自动降级」等级：
// - 超过 BAD（max(22ms, 名义帧间隔 × 1.75)）连续 2 个窗口 → 降一级；
// - 低于 GOOD（max(12ms, 名义帧间隔 × 1.2)）连续 8 个窗口（约 16s）→ 回升一级；
// - 名义帧间隔从 p50 慢速跟随（60Hz ≈ 16.7ms，120Hz ≈ 8.3ms），避免把 60Hz 的正常帧误判成卡顿。
//
// 纯函数 + 有 node 单测；effects.js 只负责喂窗口与执行降级动作。
(function () {
  "use strict";

  const MAX_DEGRADE = 3;
  const BAD_WINDOWS = 2;
  const GOOD_WINDOWS = 8;

  function createState(nominalMs) {
    return {
      nominalMs: typeof nominalMs === "number" && nominalMs > 0 ? nominalMs : 16.7,
      degradeLevel: 0,
      bad: 0,
      good: 0,
    };
  }

  function thresholds(state) {
    return {
      bad: Math.max(22, state.nominalMs * 1.75),
      good: Math.max(12, state.nominalMs * 1.2),
    };
  }

  /// 喂一个采样窗口；返回 "none" | "degrade" | "recover"（并就地更新 state）。
  function evaluate(state, p50, p95) {
    if (typeof p50 === "number" && p50 >= 4 && p50 <= 50) {
      state.nominalMs = state.nominalMs * 0.8 + p50 * 0.2;
    }

    const limits = thresholds(state);
    if (p95 > limits.bad) {
      state.bad++;
      state.good = 0;
      if (state.bad >= BAD_WINDOWS && state.degradeLevel < MAX_DEGRADE) {
        state.degradeLevel++;
        state.bad = 0;
        return "degrade";
      }
      return "none";
    }

    if (p95 <= limits.good) {
      state.good++;
      state.bad = 0;
      if (state.good >= GOOD_WINDOWS && state.degradeLevel > 0) {
        state.degradeLevel--;
        state.good = 0;
        return "recover";
      }
      return "none";
    }

    state.bad = 0;
    state.good = 0;
    return "none";
  }

  const api = {
    MAX_DEGRADE: MAX_DEGRADE,
    BAD_WINDOWS: BAD_WINDOWS,
    GOOD_WINDOWS: GOOD_WINDOWS,
    createState: createState,
    thresholds: thresholds,
    evaluate: evaluate,
  };

  if (typeof window !== "undefined") {
    window.WatchdogLogic = api;
  }

  if (typeof module !== "undefined" && module.exports) {
    module.exports = api;
  }
})();
