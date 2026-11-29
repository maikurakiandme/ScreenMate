// 番茄钟（示例插件）：演示「计时状态持久化 + 副屏交互 + 设置项」。
//
// 看点：
//   · 状态（剩余秒 / 是否在跑 / 阶段）存在**插件设置**里 → 关掉 ScreenMate 也不会丢；
//   · 副屏上的按钮要按住 Alt 解锁光标才能点（这是 ScreenMate 的过界手势）；
//   · 用 setInterval 定时刷新，并在 onVisibilityChanged(false) 时停掉，别在看不见时空转。
(function () {
  let timer = null;

  const STATE_KEY = "state";

  function readState(ctx) {
    const raw = (ctx.settings || {})[STATE_KEY];
    if (!raw) {
      return { remaining: focusSeconds(ctx), running: false, phase: "focus" };
    }
    try {
      const parsed = JSON.parse(raw);
      return {
        remaining: Number(parsed.remaining) || 0,
        running: parsed.running === true,
        phase: parsed.phase === "break" ? "break" : "focus",
      };
    } catch (err) {
      return { remaining: focusSeconds(ctx), running: false, phase: "focus" };
    }
  }

  function focusSeconds(ctx) {
    const minutes = Number((ctx.settings || {}).focusMinutes);
    return (Number.isFinite(minutes) && minutes > 0 ? minutes : 25) * 60;
  }

  function breakSeconds(ctx) {
    const minutes = Number((ctx.settings || {}).breakMinutes);
    return (Number.isFinite(minutes) && minutes > 0 ? minutes : 5) * 60;
  }

  function writeState(ctx, state) {
    return ctx.bridge.call("settings.set", {
      values: { [STATE_KEY]: JSON.stringify(state) },
    });
  }

  function format(seconds) {
    const s = Math.max(0, Math.round(seconds));
    const m = Math.floor(s / 60);
    const r = s % 60;
    return (m < 10 ? "0" : "") + m + ":" + (r < 10 ? "0" : "") + r;
  }

  function render(ctx, el, state) {
    const minutes = state.phase === "break" ? breakSeconds(ctx) : focusSeconds(ctx);
    const ratio = Math.max(0, Math.min(1, state.remaining / minutes));
    el.querySelector(".ft-time").textContent = format(state.remaining);
    el.querySelector(".ft-phase").textContent = state.phase === "break" ? "休息" : "专注";
    el.querySelector(".ft-bar-fill").style.width = (ratio * 100).toFixed(1) + "%";
    el.querySelector(".ft-btn-start").textContent = state.running ? "暂停" : "开始";
    el.classList.toggle("is-break", state.phase === "break");
    el.classList.toggle("is-running", state.running);
  }

  async function tick(ctx, el) {
    const state = readState(ctx);
    if (!state.running) {
      render(ctx, el, state);
      return;
    }

    const next = Math.max(0, state.remaining - 1);
    if (next === 0) {
      // 一轮结束：切阶段并停下，等用户点开始。
      const phase = state.phase === "focus" ? "break" : "focus";
      const finished = {
        remaining: phase === "break" ? breakSeconds(ctx) : focusSeconds(ctx),
        running: false,
        phase: phase,
      };
      await writeState(ctx, finished);
      render(ctx, el, finished);
      return;
    }

    const updated = { remaining: next, running: true, phase: state.phase };
    render(ctx, el, updated);
    // 每秒写一次设置有点吵：只在整分钟与归零时落盘，中间用内存值顶着。
    if (next % 60 === 0) {
      await writeState(ctx, updated);
    }
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML =
        '<div class="focus-timer">' +
        '  <div class="ft-phase">专注</div>' +
        '  <div class="ft-time">25:00</div>' +
        '  <div class="ft-bar"><div class="ft-bar-fill"></div></div>' +
        '  <div class="ft-actions">' +
        '    <button class="ft-btn-start">开始</button>' +
        '    <button class="ft-btn-reset">重置</button>' +
        '  </div>' +
        '</div>';

      const el = ctx.root.querySelector(".focus-timer");
      this.el = el;

      el.querySelector(".ft-btn-start").addEventListener("click", async () => {
        const state = readState(ctx);
        const next = state.running
          ? { remaining: state.remaining, running: false, phase: state.phase }
          : { remaining: state.remaining > 0 ? state.remaining : focusSeconds(ctx), running: true, phase: state.phase };
        await writeState(ctx, next);
        render(ctx, el, next);
      });

      el.querySelector(".ft-btn-reset").addEventListener("click", async () => {
        const next = { remaining: focusSeconds(ctx), running: false, phase: "focus" };
        await writeState(ctx, next);
        render(ctx, el, next);
      });
    },

    start: function () {
      const ctx = this.ctx;
      const el = this.el;
      render(ctx, el, readState(ctx));
      timer = setInterval(function () {
        tick(ctx, el);
      }, 1000);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      render(this.ctx, this.el, readState(this.ctx));
    },

    onVisibilityChanged: function (visible) {
      if (visible && !timer) {
        const ctx = this.ctx;
        const el = this.el;
        timer = setInterval(function () {
          tick(ctx, el);
        }, 1000);
      } else if (!visible && timer) {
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
