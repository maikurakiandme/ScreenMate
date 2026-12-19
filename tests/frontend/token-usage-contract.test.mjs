// token-usage 孪生解析器的**契约**测试（插件 JS 一半，2026-12-04）。
//
// 为什么需要：副屏仪表盘由插件 JS 自己取数自己解析，托盘提示由宿主 C# 解析 ——
// 两份实现必须给出同一套数字，而以前只有 C# 那边有测试。改了一边的字段口径，
// 另一边会静默走偏（症状：副屏显示 43%、托盘显示 50%）。
//
// 怎么保证两边一致：fixture 与期望都在 tests/fixtures/token-usage/，
// 宿主那一半在 tests/ScreenMate.Tests/TokenUsageContractTests.cs，两边读同一份 expectations.json。
//
// 做法：把 plugins/token-usage/index.js 放进一个 vm 沙箱（假的 ScreenMate.register /
// ctx.storage / 定时器），用假的桥把 fixture 响应体喂给它，再断言渲染出来的 HTML。

import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, "..", "..");
const fixtureDir = path.join(repoRoot, "tests", "fixtures", "token-usage");
const pluginSource = fs.readFileSync(
  path.join(repoRoot, "plugins", "token-usage", "index.js"),
  "utf8"
);

const contract = JSON.parse(
  fs.readFileSync(path.join(fixtureDir, "expectations.json"), "utf8")
);
const manifest = JSON.parse(
  fs.readFileSync(path.join(repoRoot, "plugins", "token-usage", "manifest.json"), "utf8")
);

const PROVIDER_SECRETS = {
  minimax: "minimaxKey",
  mimo: "mimoKey",
  glm: "glmKey",
  kimicode: "kimiCodeKey",
  stepfun: "stepfunKey",
  deepseek: "deepseekKey",
  kimi: "kimiKey",
};

const PROVIDER_URL_HINTS = {
  minimax: ["minimax"],
  mimo: ["xiaomimimo"],
  glm: ["bigmodel", "z.ai"],
  kimicode: ["api.kimi.com", "api.kimi.ai"],
  stepfun: ["stepfun"],
  deepseek: ["deepseek"],
  kimi: ["moonshot"],
};

/** 在沙箱里加载插件并跑一次 start()，返回渲染出来的 HTML。 */
async function renderWith(bodyText, provider) {
  let registered = null;
  const store = new Map();
  const el = { innerHTML: "" };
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
    // 插件已迁到 ctx.storage（docs/design/42）：不再提供 localStorage（回归会直接抛错）。
    // 定时器一律不真的启动（否则测试进程不会退出）。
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

  const ctx = {
    root,
    settings: { showInTray: true, refreshMinutes: 5 },
    // 托管定时器（docs/research/10）：测试里只需要占位。
    setInterval: () => 0,
    clearInterval: () => {},
    // 宿主私有键值存储（按插件隔离；这里用内存 Map 模拟）。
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
            Object.keys(PROVIDER_SECRETS).map((id) => ({
              key: PROVIDER_SECRETS[id],
              configured: id === provider,
            }))
          );
        }

        if (method === "net.fetchSecret") {
          // 只对当前 provider 的地址返回 fixture；其它一律 404（模拟多地址回退）。
          const url = (params && params.url) || "";
          const hints = PROVIDER_URL_HINTS[provider] || [];
          if (hints.some((hint) => url.includes(hint))) {
            return Promise.resolve({ ok: true, status: 200, body: bodyText });
          }

          return Promise.resolve({ ok: false, status: 404, error: "接口地址不存在" });
        }

        return Promise.reject(new Error("未预期的桥调用：" + method));
      },
    },
  };

  registered.init(ctx);
  registered.start();

  // start() 不 await update()，等渲染落地（所有桥调用都是立刻 resolve，几轮微任务足够）。
  for (let i = 0; i < 200 && el.innerHTML === ""; i++) {
    await new Promise((resolve) => setImmediate(resolve));
  }
  await new Promise((resolve) => setImmediate(resolve));

  assert.notEqual(el.innerHTML, "", "插件没有渲染任何内容");
  return el.innerHTML;
}

for (const testCase of contract.cases) {
  test(`插件 JS 与共享契约一致：${testCase.name}`, async () => {
    const bodyText = fs.readFileSync(path.join(fixtureDir, testCase.body), "utf8");
    const html = await renderWith(bodyText, testCase.provider);

    if (!testCase.ok) {
      assert.ok(
        html.includes(testCase.errorContains),
        `${testCase.name}：渲染结果里没有期望的错误文案「${testCase.errorContains}」\n实际：${html}`
      );
      return;
    }

    for (const w of testCase.windows) {
      assert.ok(
        html.includes(`<span class="tu-wlabel">${w.label}</span>`),
        `${testCase.name}：缺窗口「${w.label}」\n实际：${html}`
      );
      assert.ok(
        html.includes(`已用 ${Math.round(w.usedPercent)}%`),
        `${testCase.name}：窗口「${w.label}」的已用百分比不是 ${Math.round(w.usedPercent)}%\n实际：${html}`
      );
    }

    if (testCase.balanceContains) {
      assert.ok(
        html.includes(testCase.balanceContains),
        `${testCase.name}：余额卡里没有出现「${testCase.balanceContains}」\n实际：${html}`
      );
      assert.ok(html.includes("tu-balance"), `${testCase.name}：余额类 provider 应渲染成余额卡\n实际：${html}`);
    }

    if (testCase.warn) {
      assert.ok(html.includes("tu-warn"), `${testCase.name}：剩余 ≤10% 时应出低额度告警\n实际：${html}`);
    }
  });
}

test("契约文件本身没被改坏（每条都指向存在的 fixture）", () => {
  assert.ok(contract.cases.length > 0);
  for (const c of contract.cases) {
    assert.ok(fs.existsSync(path.join(fixtureDir, c.body)), `${c.name} 指向不存在的 ${c.body}`);
    assert.ok(
      Object.keys(PROVIDER_SECRETS).includes(c.provider),
      `${c.name} 的 provider 未知：${c.provider}`
    );
  }
});
