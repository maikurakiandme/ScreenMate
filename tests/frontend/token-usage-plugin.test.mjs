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
  sandbox.window = sandbox;
  sandbox.globalThis = sandbox;
  vm.runInNewContext(pluginSource, sandbox, { filename: "token-usage/index.js" });
  assert.ok(registered, "插件没有调用 ScreenMate.register");

  const active = configured || [provider];
  const ctx = {
    root,
    size: size || null,
    settings: { showInTray: true, refreshMinutes: 5 },
    setInterval: () => 0,
    clearInterval: () => {},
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

test("配速条：时间 30% / 已用 43% → 偏快且给出见底时间", async () => {
  const now = Date.now();
  const endTime = now + 3.5 * 3600 * 1000;
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 57, endTime })),
  });
  const html = await h.start();

  assert.ok(html.includes('class="tu-pacebar"'), "缺配速条");
  assert.ok(html.includes('class="tu-expected" style="width:30.0%"'), "预期区间（0 → 时间进度）应画幽灵段");
  assert.ok(html.includes('class="tu-now" style="left:30.0%"'), "时间进度标线应落在 30%");
  assert.ok(html.includes('class="tu-fill" style="width:43.0%"'), "用量填充应到 43%");
  assert.ok(html.includes('class="tu-pct">57<'), "中心应显示剩余 57%");
  assert.ok(html.includes('<span class="tu-rem-cap">剩余</span>'), "主读数必须标明「剩余」，避免与已用混淆");
  assert.ok(html.includes("已用 43%"), "缺已用百分比");
  assert.ok(html.includes("时间 30%"), "时间进度应为 30%");
  assert.ok(html.includes("偏快"), "已用 43% > 时间 30% 应判偏快");
  assert.ok(html.includes("后见底"), "偏快且周期已知时应估算见底时间");
  assert.ok(html.includes('aria-label="5h窗口：已用 43%，剩余 57%，时间进度 30%，偏快"'));
  assert.ok(!html.includes("tu-warn"), "剩余 57% 不应标记将尽");
});

test("配速条：时间 60% / 已用 20% → 从容（到期约用 33%）", async () => {
  const now = Date.now();
  const endTime = now + 2 * 3600 * 1000;
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 80, endTime })),
  });
  const html = await h.start();

  assert.ok(html.includes("时间 60%"));
  assert.ok(html.includes('class="tu-expected" style="width:60.0%"'));
  assert.ok(html.includes('class="tu-now" style="left:60.0%"'));
  assert.ok(html.includes("从容"), "用得太慢应判从容");
  assert.ok(html.includes("按当前节奏到期约用 33%"), "应显示线性外推的到期用量");
  assert.ok(html.includes("tu-tone-calm"));
  assert.ok(!html.includes("后见底"));
});

test("配速条：刚重置（时间 0%）→ 新周期，不外推", async () => {
  const now = Date.now();
  const h = createHarness({
    provider: "minimax",
    respond: () => ok(minimaxBody({ remaining: 95, endTime: now + 5 * 3600 * 1000 })),
  });
  const html = await h.start();

  assert.ok(html.includes("新周期"));
  assert.ok(html.includes('class="tu-now" style="left:0.0%"'));
  assert.ok(html.includes("周期刚开始"));
  assert.ok(!html.includes("到期约用"));
  assert.ok(!html.includes("后见底"));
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
  assert.ok(html.includes("充值 ¥100.00"));
  assert.ok(html.includes("赠金 ¥10.00"));
  assert.ok(html.includes("tu-tone-calm"));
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
  assert.ok(second.includes("部分数据来自上次结果"));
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
