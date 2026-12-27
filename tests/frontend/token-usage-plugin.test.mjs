// token-usage 插件行为测试（2026-12-19，v2.1 多厂商 + 配速条）。
//
// 契约测试（token-usage-contract.test.mjs）只核对解析数字；这里核对「渲染出来的东西」：
// 配速条是否画了时间进度（幽灵段 + 标线）、节奏判定是否按 elapsed/used 推导、余额卡、
// 失败回退缓存、窄/矮卡降级 class、GLM 的非 Bearer 鉴权参数、地区端点组回退。

import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, "..", "..");
const pluginSource = fs.readFileSync(
  path.join(repoRoot, "plugins", "token-usage", "index.js"),
  "utf8"
);
const manifest = JSON.parse(
  fs.readFileSync(path.join(repoRoot, "plugins", "token-usage", "manifest.json"), "utf8")
);

const SECRET_KEYS = {
  minimax: "minimaxKey",
  mimo: "mimoKey",
  glm: "glmKey",
  kimicode: "kimiCodeKey",
  stepfun: "stepfunKey",
  deepseek: "deepseekKey",
  kimi: "kimiKey",
};

function tick() {
  return new Promise((resolve) => setImmediate(resolve));
}

/**
 * 建一个最小沙箱：假 ctx / 桥 / 存储 / .tu 元素。
 * respond(params) 返回 {ok, status, body} 或抛错；调用记录在 calls。
 */
function createHarness({ provider, respond, configured, size }) {
  let registered = null;
  const store = new Map();
  const calls = [];
  const classes = new Set();
  const intervals = [];
  let fakeNow = null;
  let nextIntervalId = 1;
  const el = {
    innerHTML: "",
    classList: {
      toggle(name, force) {
        if (force === undefined ? !classes.has(name) : force) {
          classes.add(name);
        } else {
          classes.delete(name);
        }
      },
      contains(name) {
        return classes.has(name);
      },
    },
  };
  const root = {
    innerHTML: "",
    querySelector: () => el,
  };

  const sandbox = {
    ScreenMate: {
      register(def) {
        registered = def;
      },
    },
    setInterval: () => 0,
    clearInterval: () => {},
    setTimeout: (fn) => {
      void fn;
      return 0;
    },
    clearTimeout: () => {},
    console,
  };
  // 可拨动的时钟（验证「本机走时钟」：不发请求也要让时间刻度 / 重置倒计时跟上）。
  const RealDate = Date;
  sandbox.Date = class FakeDate extends RealDate {
    constructor(...args) {
      super(...(args.length ? args : [fakeNow == null ? RealDate.now() : fakeNow]));
    }

    static now() {
      return fakeNow == null ? RealDate.now() : fakeNow;
    }
  };
  sandbox.window = sandbox;
  sandbox.globalThis = sandbox;
  vm.runInNewContext(pluginSource, sandbox, { filename: "token-usage/index.js" });
  assert.ok(registered, "插件没有调用 ScreenMate.register");

  const active = configured || [provider];
  const ctx = {
    root,
    size: size || null,
    settings: { showInTray: true, refreshMinutes: 5 },
    setInterval: (fn, ms) => {
      const id = nextIntervalId++;
      intervals.push({ id, fn, ms, cleared: false });
      return id;
    },
    clearInterval: (id) => {
      const item = intervals.find((it) => it.id === id);
      if (item) {
        item.cleared = true;
      }
    },
    storage: {
      get: (key) => Promise.resolve(store.has(key) ? store.get(key) : null),
      set: (key, value) => {
        store.set(key, value);
        return Promise.resolve(true);
      },
      remove: (key) => Promise.resolve(store.delete(key)),
    },
    theme: manifest.theme,
    bridge: {
      call(method, params) {
        if (method === "secrets.list") {
          return Promise.resolve(
            Object.keys(SECRET_KEYS).map((id) => ({
              key: SECRET_KEYS[id],
              configured: active.includes(id),
            }))
          );
        }

        if (method === "net.fetchSecret") {
          calls.push({ method, params });
          return Promise.resolve().then(() => respond(params));
        }

        return Promise.reject(new Error("未预期的桥调用：" + method));
      },
    },
  };

  async function settle() {
    for (let i = 0; i < 500; i++) {
      if (!registered.state || !registered.state.inFlight) {
        break;
      }

      await tick();
    }

    for (let i = 0; i < 10; i++) {
      await tick();
    }
  }

  return {
    ctx,
    el,
    calls,
    classes,
    setNow(ms) {
      fakeNow = ms;
    },
    /** 手动跑一次「本机走时钟」（30s 那一路）。 */
    runTimeTick() {
      for (const item of intervals) {
        if (!item.cleared && item.ms === 30000) {
          item.fn();
        }
      }

      return el.innerHTML;
    },
    get def() {
      return registered;
    },
    async start() {
      registered.init(ctx);
      registered.start();
      await settle();
      return el.innerHTML;
    },
    async refresh() {
      registered.onSettingsChanged(ctx.settings);
      await settle();
      return el.innerHTML;
    },
  };
}

function minimaxBody({ remaining = 57, endTime, weeklyRemaining, weeklyEndTime }) {
  const item = {
    model_name: "general",
    current_interval_remaining_percent: remaining,
    current_weekly_status: weeklyRemaining == null ? 3 : 1,
  };
  if (endTime != null) {
    item.end_time = endTime;
  }

  if (weeklyRemaining != null) {
    item.current_weekly_remaining_percent = weeklyRemaining;
    if (weeklyEndTime != null) {
      item.weekly_end_time = weeklyEndTime;
    }
  }

  return JSON.stringify({
    base_resp: { status_code: 0, status_msg: "success" },
    model_remains: [item],
  });
}

function ok(body) {
  return { ok: true, status: 200, body };
}

test("时间刻度：5h 窗口按小时分档（第 2/5 小时 = 40%）→ 已用 43% 判偏快并给出见底时间", async () => {
  const now = Date.now();
  const endTime = now + 3.5 * 3600 * 1000; // 已过 1.5h → 已进入第 2 小时
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 57, endTime })),
  });
  const html = await h.start();

  assert.ok(html.includes('class="tu-pacebar"'), "缺配速条");
  assert.ok(html.includes('class="tu-expected" style="width:40.0%"'), "幽灵段 = 时间刻度 40%");
  assert.ok(html.includes('class="tu-now" style="left:40.0%"'), "时间刻度标线应落在 40%");
  assert.ok(html.includes('class="tu-fill" style="width:43.0%"'), "用量填充应到 43%");
  assert.ok(html.includes('class="tu-pct">57<'), "中心应显示剩余 57%");
  assert.ok(html.includes('<span class="tu-rem-cap">剩余</span>'), "主读数必须标明「剩余」，避免与已用混淆");
  assert.ok(html.includes("已用 43%"), "可访问名里仍有已用百分比");
  assert.ok(html.includes("第 2/5 小时"), "5h 窗口应按小时分档并写出第几档");
  assert.ok(!html.includes("tu-tick"), "不再画逐档刻度线（减少噪音）");
  assert.ok(html.includes("偏快"), "已用 43% > 本档预算 40% 应判偏快");
  assert.ok(html.includes("超出本档 3%"), "偏快时可见明细写出超额幅度（不再写「本档预算 40%」）");
  assert.ok(html.includes("后见底"), "趋势偏快且周期已知时应估算见底时间");
  assert.ok(html.includes('aria-label="5h窗口：已用 43%，剩余 57%，时间进度 40%（第 2/5 小时），偏快"'));
  assert.ok(!html.includes("tu-warn"), "剩余 57% 不应标记将尽");
});

test("配速条：第 3/5 小时（60%）/ 已用 20% → 从容（按连续时间外推到期约用 33%）", async () => {
  const now = Date.now();
  const endTime = now + 2 * 3600 * 1000 + 30 * 1000; // 已过 2h59.5m → 第 3 小时
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 80, endTime })),
  });
  const html = await h.start();

  assert.ok(html.includes("第 3/5 小时"));
  assert.ok(html.includes('class="tu-expected" style="width:60.0%"'));
  assert.ok(html.includes('class="tu-now" style="left:60.0%"'));
  assert.ok(html.includes("从容"), "可访问名保留节奏判定");
  assert.ok(!html.includes("tu-pace-chip"), "正常态（从容）不显示节奏 chip");
  assert.ok(!html.includes("tu-pace-detail"), "正常态不显示推算明细（减少噪音）");
  assert.ok(!html.includes("本档预算"), "不再输出「本档预算」，推算明细也不在正常态占版面");
  assert.ok(!html.includes("按当前节奏到期约用 33%"));
  assert.ok(html.includes("tu-window-calm"), "窗口仍带从容语义类");
  assert.ok(!html.includes("后见底"));
});

test("新周期：没用过（0%）→ 新周期，不外推", async () => {
  const now = Date.now();
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 100, endTime: now + 5 * 3600 * 1000 })),
  });
  const html = await h.start();

  assert.ok(html.includes("新周期"));
  assert.ok(html.includes('<span class="tu-pace-chip tu-tone-neutral">新周期</span>'));
  assert.ok(!html.includes("还没开始用，额度还是满的"), "新周期的说明文字不常驻显示");
  assert.ok(html.includes('class="tu-now" style="left:20.0%"'), "第 1 小时 = 20% 刻度");
  assert.ok(!html.includes("到期约用"));
  assert.ok(!html.includes("后见底"));
});

test("周窗口按天分档（7 档）+ 刚开窗口用了一点不误报偏快", async () => {
  const now = Date.now();
  const h = createHarness({
    provider: "minimax",
    respond: () =>
      ok(
        minimaxBody({
          remaining: 95,
          endTime: now + 5 * 3600 * 1000, // 5h 窗口第 1 小时，已用 5% ≤ 20% → 从容
          weeklyRemaining: 70,
          weeklyEndTime: now + 4.5 * 24 * 3600 * 1000, // 已过 2.5 天 → 第 3 天（42.9%），已用 30% 未超
        })
      ),
  });
  const html = await h.start();

  assert.ok(html.includes("第 1/5 小时"));
  assert.ok(html.includes("从容"), "本档预算 20%，已用 5% -> 从容（aria-label）");
  assert.ok(!html.includes("tu-pace-chip"), "正常态不显示节奏 chip");
  assert.ok(!html.includes("到期约用 25%"), "开场不到全场 10% 不外推（避免误报）");
  assert.ok(!html.includes("后见底"), "刚开窗口不应误报见底");
  assert.ok(html.includes("第 3/7 天"), "周窗口应按天分档");
  assert.ok(html.includes('class="tu-now" style="left:42.9%"'), "周窗口第 3 天标线在 42.9%");
  assert.ok(!html.includes("tu-tick"), "不画逐档刻度线");
});

test("本机走时钟：不发请求，跨小时刻度后 30s 重排就把标线推到下一档", async () => {
  const base = Date.now();
  const endTime = base + 3.5 * 3600 * 1000; // 已过 1.5h → 第 2/5 小时
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 57, endTime })),
  });
  const first = await h.start();
  assert.ok(first.includes("第 2/5 小时"));
  const callsAfterStart = h.calls.length;

  h.setNow(base + 3600 * 1000 + 1000); // 再过 1h → 已过 2.5h → 第 3/5 小时（60%）
  const second = h.runTimeTick();

  assert.equal(h.calls.length, callsAfterStart, "本机走时钟不得发请求");
  assert.ok(second.includes("第 3/5 小时"), "刻度应跟着时钟走到第 3 档");
  assert.ok(second.includes('class="tu-now" style="left:60.0%"'), "标线应移到 60%");
});

test("本档预算边界：19% 不算超、21% 算超（第 1 小时 20%）", async () => {
  const now = Date.now();
  const under = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 81, endTime: now + 4.75 * 3600 * 1000 })),
  });
  const underHtml = await under.start();
  assert.ok(underHtml.includes("第 1/5 小时"));
  assert.ok(!underHtml.includes("tu-pace-chip"), "未超预算时无告警 chip");
  assert.ok(!underHtml.includes("偏快"), "已用 19% 未超本档预算 20%，不应判偏快");
  assert.ok(!underHtml.includes("tu-tone-warn"));

  const over = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 79, endTime: now + 4.75 * 3600 * 1000 })),
  });
  const overHtml = await over.start();
  assert.ok(overHtml.includes("偏快"));
  assert.ok(overHtml.includes("超出本档 1%"));
  assert.ok(!overHtml.includes("本档预算"), "明细里不再写「本档预算 X%」");
});

test("非整档窗口（90 分钟）：档位边界按真实时间算，不是 k / round(时长÷单位)", async () => {
  const now = Date.now();
  const start = now - 45 * 60 * 1000;
  const end = start + 90 * 60 * 1000;
  const h = createHarness({
    provider: "mimo",
    respond: () =>
      ok(
        JSON.stringify({
          plan_code: "token-plan-pro",
          period: { start_at: new Date(start).toISOString(), end_at: new Date(end).toISOString() },
          quota: { total_credits: 1000, used_credits: 300, remaining_credits: 700 },
        })
      ),
  });
  const html = await h.start();

  assert.ok(html.includes("第 1/2 小时"), "90 分钟 = 2 个档，已过 45 分钟仍在第 1 档");
  assert.ok(html.includes('class="tu-now" style="left:66.7%"'), "第 1 档末 = 1h / 90min = 66.7%");
  assert.ok(!html.includes("tu-tick"), "不再画逐档刻度线");
});

test("低额度：剩余 7% → 告急、将尽标记与 danger tone", async () => {
  const now = Date.now();
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 7, endTime: now + 2.5 * 3600 * 1000 })),
  });
  const html = await h.start();

  assert.ok(html.includes("告急"));
  assert.ok(html.includes("tu-warn"));
  assert.ok(html.includes("将尽"));
  assert.ok(html.includes("tu-tone-danger"));
  assert.ok(html.includes("剩余不足 10%"));
});

test("没有重置时间就不画时间进度（不硬编造）", async () => {
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 50 })),
  });
  const html = await h.start();

  assert.ok(html.includes("已用 50%"));
  assert.ok(html.includes('class="tu-fill" style="width:50.0%"'));
  assert.ok(!html.includes("tu-expected"), "无 reset 时间不应出现预期区间幽灵段");
  assert.ok(!html.includes("tu-now"), "无 reset 时间不应出现时间进度标线");
  assert.ok(!html.includes("时间 "), "无 reset 时间不应显示时间百分比");
  assert.ok(!html.includes("tu-pace-chip"), "无时间进度时不应给节奏判定");
  assert.ok(!html.includes("tu-tone-steady") && !html.includes("平稳"), "无时间进度时不外推「平稳」");
  assert.ok(!html.includes("tu-health"), "全部窗口都没有时间进度时不给厂商级节奏判定");
});

test("用尽：已用 100% / 剩余 0% → 填充满条、将尽与告急", async () => {
  const now = Date.now();
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 0, endTime: now + 2 * 3600 * 1000 })),
  });
  const html = await h.start();

  assert.ok(html.includes('class="tu-pct">0<'));
  assert.ok(html.includes('class="tu-fill" style="width:100.0%"'));
  assert.ok(html.includes("将尽"));
  assert.ok(html.includes("告急"));
  assert.ok(html.includes("本期额度已用完"));
});

test("余额卡：DeepSeek 显示金额与充值/赠金明细，而不是配速条", async () => {
  const h = createHarness({
    provider: "deepseek",
    respond: () =>
      ok(
        JSON.stringify({
          is_available: true,
          balance_infos: [
            {
              currency: "CNY",
              total_balance: "110.00",
              granted_balance: "10.00",
              topped_up_balance: "100.00",
            },
          ],
        })
      ),
  });
  const html = await h.start();

  assert.ok(html.includes("tu-balance"), "余额类 provider 应渲染余额卡");
  assert.ok(html.includes("¥110.00"));
  assert.ok(html.includes("充值 ¥100.00 · 赠金 ¥10.00"), "余额明细合并成一行");
  assert.ok(!html.includes("tu-health"), "正常余额不再显示聚合状态词");
  assert.ok(!html.includes("tu-pacebar"), "余额卡不应出现配速条");
  assert.ok(!html.includes("tu-coin"), "余额卡不再用硬币图标");
});

test("StepFun：到期不是周期 → 不画时间进度；保留 Credits 明细", async () => {
  const h = createHarness({
    provider: "stepfun",
    respond: () =>
      ok(
        JSON.stringify({
          plan: {
            family: "token",
            name: "Token-Plus-月付",
            subscription: { expires_at_ms: 4102444800000 },
          },
          quota: {
            allowed: true,
            windows: [],
            credit_buckets: [
              {
                type: "subscription",
                total: "1600000000",
                remaining: "983000000",
                used_percent: 38.5625,
                expires_at_ms: 4102444800000,
              },
            ],
          },
        })
      ),
  });
  const html = await h.start();

  assert.ok(html.includes("已用 39%"));
  assert.ok(html.includes("剩 983M / 1.6B Credits"));
  assert.ok(html.includes("Plus"));
  assert.ok(!html.includes("tu-expected"), "到期时间不是周期起点，不应算时间进度");
  assert.ok(!html.includes("tu-now"), "到期时间不是周期起点，不应画时间标线");
  assert.ok(html.includes("后到期"));
});

test("GLM：请求官方端点（鉴权头由宿主按 manifest 声明注入，不靠前端加 Bearer）", async () => {
  const h = createHarness({
    provider: "glm",
    respond: () =>
      ok(
        JSON.stringify({
          success: true,
          data: {
            level: "pro",
            limits: [
              {
                type: "TOKENS_LIMIT",
                unit: 3,
                number: 5,
                percentage: 42,
                nextResetTime: Date.now() + 3 * 3600 * 1000,
              },
            ],
          },
        })
      ),
  });
  const html = await h.start();

  assert.equal(h.calls.length, 1);
  assert.equal(h.calls[0].params.secret, "glmKey");
  assert.equal(h.calls[0].params.authHeader, undefined, "鉴权头名只由 manifest 决定，前端不传");
  assert.equal(h.calls[0].params.authPrefix, undefined, "前缀只由 manifest 决定，前端不传");
  assert.ok(html.includes("智谱 GLM"));
  assert.ok(html.includes("已用 42%"));
});

test("地区端点回退：国内组 401 时自动换国际组，不弹错", async () => {
  const now = Date.now();
  const h = createHarness({
    provider: "minimax",
    respond: (params) => {
      const url = params.url || "";
      if (url.includes("minimax.cn") || url.includes("minimaxi.com")) {
        return { ok: false, status: 401, body: '{"base_resp":{"status_code":1004}}' };
      }

      if (url.includes("minimax.io")) {
        return ok(minimaxBody({ remaining: 66, endTime: now + 4 * 3600 * 1000 }));
      }

      return { ok: false, status: 404, error: "not found" };
    },
  });
  const html = await h.start();

  const urls = h.calls.map((c) => c.params.url);
  assert.ok(urls.some((u) => u.includes("www.minimax.cn")));
  assert.ok(urls.some((u) => u.includes("www.minimax.io")), "应回退到国际组");
  assert.ok(html.includes("MiniMax"));
  assert.ok(html.includes("已用 34%"));
  assert.ok(!html.includes("is-error"));
});

test("鉴权失败且无缓存 → 错误卡（文案统一）", async () => {
  const h = createHarness({
    provider: "minimax",
    respond: () => ({ ok: false, status: 401, body: "{}" }),
  });
  const html = await h.start();

  assert.ok(html.includes("is-error"));
  assert.ok(html.includes("Key 无效或与所选区域不匹配"));
});

test("刷新失败但有缓存 → 保留上次数据并标 stale", async () => {
  const now = Date.now();
  let fail = false;
  const h = createHarness({
    provider: "minimax",
    respond: () => {
      if (fail) {
        return { ok: false, status: 401, body: "{}" };
      }

      return ok(minimaxBody({ remaining: 57, endTime: now + 3.5 * 3600 * 1000 }));
    },
  });

  const first = await h.start();
  assert.ok(first.includes("已用 43%"));
  assert.ok(!first.includes("上次数据"));

  fail = true;
  const second = await h.refresh();
  assert.ok(second.includes("上次数据"), "失败后应标记 stale");
  assert.ok(second.includes("is-stale"));
  assert.ok(second.includes("已用 43%"), "应保留缓存里的旧数字");
  assert.ok(second.includes("更新于"), "页脚只留更新时间（不再重复 stale 说明）");
});

test("尺寸回调：160×120 加 is-compact/is-short，拉大后去掉", async () => {
  const h = createHarness({
    provider: "minimax",
    size: { w: 160, h: 120 },
    respond: () => ok(minimaxBody({ remaining: 57, endTime: Date.now() + 3.5 * 3600 * 1000 })),
  });

  await h.start();
  assert.ok(h.classes.has("is-compact"), "窄卡应加 is-compact");
  assert.ok(h.classes.has("is-short"), "矮卡应加 is-short");

  h.def.onSizeChanged.call(h.def, { w: 420, h: 320 });
  assert.ok(!h.classes.has("is-compact"));
  assert.ok(!h.classes.has("is-short"));
});

test("未配置任何 Key → 显示设置引导文案", async () => {
  const h = createHarness({
    provider: "minimax",
    configured: [],
    respond: () => ok("{}"),
  });
  const html = await h.start();

  assert.ok(html.includes("设置 → 插件 → Token 用量"));
  assert.ok(html.includes("智谱 GLM"));
});
