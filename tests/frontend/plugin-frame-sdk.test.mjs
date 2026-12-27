// 插件 iframe 内 SDK（plugin-frame-sdk.js）的托管定时器暂停/恢复回归测试。
//
// 背景（2026-12-16 真机回归）：R8 隔离后托管定时器有两条暂停通道——sm.paused 直改 paused
// 但恢复时不重排 wake，随后 sm.visible 走的 setPaused 又因「状态没变」提前返回
// → scheduleWake 永不再调用，定时器（时钟/天气/用量的刷新）全部死掉，只有重启进程才复活。
// 本测试直接加载真实的 sdk 文件，模拟宿主消息序列，断言「暂停→恢复」后定时器继续走。
//
// 环境是 vm 里的最小 window/DOM 垫片；定时器句柄全部登记，收尾清干净（不然 node --test 不退出）。
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const sdkSource = fs.readFileSync(path.join(root, "src/frontend/js/plugin-frame-sdk.js"), "utf8");
const PARENT_ORIGIN = "https://screenmate.local";

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

function boot() {
  const parentMessages = [];
  const windowListeners = new Map();
  const liveTimers = new Set();

  const parent = {
    postMessage(msg) {
      parentMessages.push(msg);
    },
  };

  const scopeEl = { getBoundingClientRect: () => ({ height: 42 }) };
  const rootEl = { parentElement: scopeEl };
  const rootStyle = {
    _props: {},
    setProperty(name, value) {
      this._props[name] = String(value);
    },
    removeProperty(name) {
      delete this._props[name];
    },
    getPropertyValue(name) {
      return this._props[name] || "";
    },
  };
  const document = {
    getElementById: (id) => (id === "sm-root" ? rootEl : null),
    documentElement: { dataset: {}, style: rootStyle },
  };

  const sandbox = {
    console: { error() {}, warn() {}, log() {} },
    document,
    parent,
    location: { origin: "https://p-test.screenmate.local" },
    setTimeout(fn, ms) {
      const handle = setTimeout(fn, ms);
      liveTimers.add(handle);
      return handle;
    },
    clearTimeout(handle) {
      liveTimers.delete(handle);
      clearTimeout(handle);
    },
    setInterval(fn, ms) {
      const handle = setInterval(fn, ms);
      liveTimers.add(handle);
      return handle;
    },
    clearInterval(handle) {
      liveTimers.delete(handle);
      clearInterval(handle);
    },
  };
  sandbox.window = sandbox;
  sandbox.window.addEventListener = (type, fn) => {
    if (!windowListeners.has(type)) windowListeners.set(type, []);
    windowListeners.get(type).push(fn);
  };

  vm.createContext(sandbox);
  vm.runInContext(sdkSource, sandbox, { filename: "plugin-frame-sdk.js" });

  return {
    parentMessages,
    rootStyle,
    dataset: document.documentElement.dataset,
    register: (definition) => sandbox.window.ScreenMate.register(definition),
    /// 向 iframe 投递宿主页面消息（校验 source/origin 与真实链路一致）。
    deliver(data) {
      for (const fn of windowListeners.get("message") || []) {
        fn({ source: parent, origin: PARENT_ORIGIN, data });
      }
    },
    fire(type) {
      for (const fn of windowListeners.get(type) || []) {
        fn({});
      }
    },
    dispose() {
      for (const handle of liveTimers) {
        clearTimeout(handle);
        clearInterval(handle);
      }
      liveTimers.clear();
    },
  };
}

/// 挂一个每 100ms 走一拍的插件（时钟的最小化版本），返回 tick 计数器。
function mountTicker(env) {
  const counter = { ticks: 0 };
  env.register({
    init(ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML = "";
    },
    start() {
      this.timer = this.ctx.setInterval(() => {
        counter.ticks += 1;
      }, 100);
    },
    dispose() {
      this.ctx.clearInterval(this.timer);
    },
  });
  env.fire("load");
  env.deliver({ sm: true, type: "sm.state", settings: {}, visible: true });
  return counter;
}

const PAUSE_CYCLE = [
  { sm: true, type: "sm.paused", paused: true },
  { sm: true, type: "sm.visible", visible: false },
];
const RESUME_CYCLE = [
  { sm: true, type: "sm.paused", paused: false },
  { sm: true, type: "sm.visible", visible: true },
];

test("托管定时器在「暂停→恢复」后继续走（回归：双通道曾把定时器永久杀死）", async () => {
  const env = boot();
  try {
    const counter = mountTicker(env);
    await sleep(400);
    assert.ok(counter.ticks >= 1, "启动后定时器应开始走");

    PAUSE_CYCLE.forEach(env.deliver, env);
    await sleep(200); // 等在途回调落定
    const frozen = counter.ticks;
    await sleep(400);
    assert.ok(counter.ticks - frozen <= 1, `暂停期间不应继续走（${frozen} → ${counter.ticks}）`);

    RESUME_CYCLE.forEach(env.deliver, env);
    await sleep(500);
    assert.ok(counter.ticks > frozen, `恢复后定时器必须复活（停在 ${frozen}）`);
  } finally {
    env.dispose();
  }
});

test("连续两轮「暂停→恢复」都不断", async () => {
  const env = boot();
  try {
    const counter = mountTicker(env);
    await sleep(300);

    for (let round = 0; round < 2; round++) {
      PAUSE_CYCLE.forEach(env.deliver, env);
      await sleep(150);
      const frozen = counter.ticks;
      RESUME_CYCLE.forEach(env.deliver, env);
      await sleep(400);
      assert.ok(counter.ticks > frozen, `第 ${round + 1} 轮恢复后定时器应继续走`);
    }
  } finally {
    env.dispose();
  }
});

test("皮肤 id 落到 iframe 根元素：sm.state / sm.appearance 都能切换，未知值归一化为标准", () => {
  const env = boot();
  try {
    assert.equal(env.dataset.skin, "standard", "初始应为标准皮肤");

    let seen = null;
    env.register({
      init(ctx) {
        this.ctx = ctx;
        ctx.root.innerHTML = "";
      },
      onAppearanceChanged(a) {
        seen = a.skin;
      },
    });
    env.fire("load");
    env.deliver({ sm: true, type: "sm.state", settings: {}, visible: true, appearance: { skin: "cockpit" } });
    assert.equal(env.dataset.skin, "cockpit", "sm.state 里带来 cockpit 皮肤时应写到根元素");

    env.deliver({ sm: true, type: "sm.appearance", appearance: { skin: "standard" } });
    assert.equal(env.dataset.skin, "standard", "切回标准皮肤时根元素属性要跟着变");
    assert.equal(seen, "standard", "插件通过 onAppearanceChanged 看到的皮肤也要同步");

    env.deliver({ sm: true, type: "sm.appearance", appearance: { skin: "something-else" } });
    assert.equal(env.dataset.skin, "standard", "未知皮肤按标准处理");
  } finally {
    env.dispose();
  }
});

test("只走 sm.visible 一条通道（旧宿主）也能暂停/恢复", async () => {
  const env = boot();
  try {
    const counter = mountTicker(env);
    await sleep(300);

    env.deliver({ sm: true, type: "sm.visible", visible: false });
    await sleep(200);
    const frozen = counter.ticks;
    await sleep(300);
    assert.ok(counter.ticks - frozen <= 1, "暂停期间不应继续走");

    env.deliver({ sm: true, type: "sm.visible", visible: true });
    await sleep(500);
    assert.ok(counter.ticks > frozen, "恢复后定时器必须复活");
  } finally {
    env.dispose();
  }
});

test("托管定时器回调以注册对象为 this（42 §4.2 契约）", async () => {
  const env = boot();
  try {
    // 时钟/倒数日/模板的写法：裸 this 回调，状态挂在注册对象上。
    const def = {
      ticks: 0,
      init(ctx) {
        this.ctx = ctx;
        this.el = { text: "" };
      },
      start() {
        this.timer = this.ctx.setInterval(function () {
          this.el.text = "t" + this.ticks; // this 必须是注册对象，否则抛 TypeError 被吞、卡片停在首帧
          this.ticks += 1;
        }, 100);
      },
    };
    env.register(def);
    env.fire("load");
    env.deliver({ sm: true, type: "sm.state", settings: {}, visible: true });
    await sleep(450);
    assert.ok(def.ticks >= 1, `回调 this 应是注册对象（ticks=${def.ticks}）`);
  } finally {
    env.dispose();
  }
});

test("themeVars 取消的变量要从 inline 样式移除（关掉智能卡片底色后文字回到默认）", async () => {
  const env = boot();
  try {
    mountTicker(env);
    env.deliver({
      sm: true,
      type: "sm.themeVars",
      themeVars: { "--text-primary": "#FFF4E0", "--card-tint": "linear-gradient(red, blue)" },
    });
    assert.equal(env.rootStyle.getPropertyValue("--text-primary"), "#FFF4E0");

    env.deliver({ sm: true, type: "sm.themeVars", themeVars: { "--text-primary": "#EEEEEE" } });
    assert.equal(env.rootStyle.getPropertyValue("--text-primary"), "#EEEEEE");
    assert.equal(env.rootStyle.getPropertyValue("--card-tint"), "");
  } finally {
    env.dispose();
  }
});

test("恢复不补跑：暂停期欠下的拍不会连环补发", async () => {
  const env = boot();
  try {
    const counter = mountTicker(env);
    await sleep(300);

    PAUSE_CYCLE.forEach(env.deliver, env);
    await sleep(1000); // 欠 10 拍
    const base = counter.ticks;
    RESUME_CYCLE.forEach(env.deliver, env);
    await sleep(250); // 只够走 1~2 拍
    assert.ok(counter.ticks - base <= 3, `恢复瞬间不应连环补跑（补了 ${counter.ticks - base} 拍）`);
  } finally {
    env.dispose();
  }
});
