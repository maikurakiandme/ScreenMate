// 系统监控插件 v2（plugins/sysmon）回归测试：假 DOM + 假数据桥。
//
// 重点钉住：
// - 三路环形仪表（CPU / 内存 / 每块 GPU）与趋势线的渲染；
// - 缺数据语义（单个数值缺失显示「—」、整项风扇缺失整行隐藏、不把没测到写成 0）；
// - 温度来源标签（CPU 不标、ACPI 标出来）与分级（≥70 偏热 / ≥85 过热）；
// - 设置项（温度 / 风扇 / 显存 / 功耗）即时生效；
// - 趋势只保留最近 30 次采样、缺数据断线不补零、GPU 取多卡最大占用；
// - 窄 / 矮卡的 class 切换与 dispose 清理。

import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, "..", "..");
const pluginSource = fs.readFileSync(path.join(repoRoot, "plugins", "sysmon", "index.js"), "utf8");
const manifest = JSON.parse(
  fs.readFileSync(path.join(repoRoot, "plugins", "sysmon", "manifest.json"), "utf8")
);

function makeElement() {
  const classes = new Set();
  return {
    innerHTML: "",
    scrollTop: 0,
    classList: {
      add: (...names) => names.forEach((n) => classes.add(n)),
      remove: (...names) => names.forEach((n) => classes.delete(n)),
      toggle: (name, force) => {
        if (force === undefined) {
          if (classes.has(name)) classes.delete(name);
          else classes.add(name);
        } else if (force) {
          classes.add(name);
        } else {
          classes.delete(name);
        }
      },
      contains: (name) => classes.has(name),
    },
  };
}

function settle() {
  return new Promise((resolve) => setImmediate(resolve)).then(
    () => new Promise((resolve) => setImmediate(resolve))
  ).then(() => new Promise((resolve) => setImmediate(resolve)));
}

function createHarness({ snapshot, settings, size }) {
  let registered = null;
  const sysmonEl = makeElement();
  const bodyEl = makeElement();
  sysmonEl.querySelector = (selector) => (selector === ".sm-body" ? bodyEl : null);
  const root = {
    innerHTML: "",
    querySelector: (selector) => (selector === ".sysmon" ? sysmonEl : null),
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
  vm.runInNewContext(pluginSource, sandbox, { filename: "sysmon/index.js" });
  assert.ok(registered, "插件没有调用 ScreenMate.register");

  let current = snapshot;
  let fail = false;
  let intervalCb = null;
  let intervalId = 0;
  const cleared = [];
  const ctx = {
    root,
    size: size || null,
    settings: Object.assign(
      {
        intervalSeconds: 2,
        showTemperatures: true,
        showFans: true,
        showGpuMemory: true,
        showGpuPower: true,
      },
      settings || {}
    ),
    theme: manifest.theme,
    setInterval(cb) {
      intervalCb = cb;
      intervalId += 1;
      return intervalId;
    },
    clearInterval(id) {
      cleared.push(id);
    },
    bridge: {
      call(method) {
        if (method !== "system.stats") {
          return Promise.reject(new Error("未预期的桥调用：" + method));
        }

        if (fail) {
          return Promise.reject(new Error("bridge down"));
        }

        return Promise.resolve(JSON.parse(JSON.stringify(current)));
      },
    },
  };

  return {
    ctx,
    sysmonEl,
    bodyEl,
    cleared,
    get def() {
      return registered;
    },
    setSnapshot(next) {
      current = next;
    },
    setFail(value) {
      fail = value;
    },
    async start() {
      registered.init(ctx);
      registered.start();
      await settle();
      return bodyEl.innerHTML;
    },
    async nextSnapshot(next) {
      current = next;
      if (intervalCb) {
        intervalCb();
      }

      await settle();
      return bodyEl.innerHTML;
    },
  };
}

function baseSnapshot(overrides) {
  return Object.assign(
    {
      cpuPercent: 42,
      memoryUsedMb: 8192,
      memoryTotalMb: 16384,
      temperatures: [{ label: "ACPI", celsius: 72, source: "ACPI" }],
      fans: [{ label: "机箱", rpm: 1200, source: "WMI" }],
      gpus: [
        {
          name: "NVIDIA GeForce RTX 4070",
          vendor: "NVIDIA",
          index: 0,
          utilizationPercent: 35,
          temperatureCelsius: 66,
          temperatureSource: "NVIDIA",
          fanPercent: 40,
          memoryUsedMb: 4096,
          memoryTotalMb: 8192,
          powerWatts: 95.5,
        },
      ],
      sampledAt: "2026-12-19T13:00:00+08:00",
    },
    overrides || {}
  );
}

test("完整快照：CPU/内存/GPU 环形仪表、温度来源与风扇行", async () => {
  const h = createHarness({ snapshot: baseSnapshot() });
  const html = await h.start();

  assert.ok(html.includes("sm-meter-cpu"));
  assert.ok(html.includes("sm-meter-mem"));
  assert.ok(html.includes("sm-meter-gpu"));
  assert.ok(html.includes('aria-label="CPU 占用 42%"'));
  assert.ok(html.includes('class="sm-pct sm-cpu-pct">42%<'));
  assert.ok(html.includes('class="sm-pct sm-mem-pct">50%<'));
  assert.ok(html.includes("8.0 / 16.0 GB"));
  assert.ok(html.includes("72°C"));
  assert.ok(html.includes('<span class="sm-src">ACPI</span>'), "ACPI 来源必须标出来");
  assert.ok(html.includes("sm-temp sm-warm"), "72°C 应判偏热（sm-warm）");
  assert.ok(html.includes("NVIDIA GeForce RTX 4070"));
  assert.ok(html.includes('style="--sm-accent:#76B900"'), "NVIDIA 卡应用 manifest 里的厂商标识色");
  assert.ok(html.includes('class="sm-pct sm-gpu-pct">35%<'));
  assert.ok(html.includes("显存 4.0 / 8.0 GB"));
  assert.ok(html.includes("66°C"));
  assert.ok(html.includes("风扇 40%"));
  assert.ok(html.includes("95.5 W"));
  assert.ok(html.includes("sm-fans"));
  assert.ok(html.includes("机箱"));
  assert.ok(html.includes("1200 RPM"));
  assert.ok(html.includes("sm-trend"));
  assert.ok(html.includes("sm-line-cpu"));
  assert.ok(html.includes("正在积累趋势…"), "只有 1 个采样时应提示趋势在积累");
});

test("温度来源 CPU 不显示标签；≥85 判过热；GPU 厂商标识色按 manifest", async () => {
  const h = createHarness({
    snapshot: baseSnapshot({
      temperatures: [{ label: "CPU", celsius: 88, source: "CPU" }],
      gpus: [
        baseSnapshot().gpus[0],
        {
          name: "Intel UHD Graphics 770",
          vendor: "Intel",
          index: 1,
          utilizationPercent: 12,
          temperatureCelsius: null,
          temperatureSource: null,
          fanPercent: null,
          memoryUsedMb: 420,
          memoryTotalMb: 16384,
          powerWatts: null,
        },
      ],
    }),
  });
  const html = await h.start();

  assert.ok(html.includes("88°C"));
  assert.ok(html.includes("sm-temp sm-hot"), "88°C 应判过热（sm-hot）");
  assert.ok(!html.includes('<span class="sm-src">CPU</span>'), "真 CPU 温度不应标来源");
  assert.ok(html.includes('style="--sm-accent:#0071C5"'), "Intel 卡应用 Intel 标识色");
  assert.ok(html.includes("Intel UHD Graphics 770"));
  assert.ok(html.includes("12%"));
});

test("缺数据：整项风扇隐藏、没测到写「—」不写 0", async () => {
  const h = createHarness({
    snapshot: baseSnapshot({
      cpuPercent: null,
      memoryUsedMb: null,
      memoryTotalMb: 0,
      temperatures: [],
      fans: [],
      gpus: [],
    }),
  });
  const html = await h.start();

  assert.ok(html.includes('class="sm-pct sm-cpu-pct">—<'));
  assert.ok(html.includes('class="sm-pct sm-mem-pct">—<'));
  assert.ok(!html.includes("sm-fans"), "没有风扇数据时整行不出现");
  assert.ok(!html.includes("sm-temp"), "没有温度时不出现温度 chip");
  assert.ok(html.includes("未检测到显卡"));
  assert.ok(!html.includes("0%"), "没测到不能写成 0%");
  assert.ok(html.includes("sm-trend-empty"));
});

test("GPU 缺项只隐藏该项：显存「—」、无风扇/功耗/温度时不出 chips", async () => {
  const h = createHarness({
    snapshot: baseSnapshot({
      temperatures: [],
      gpus: [
        {
          name: "AMD Radeon RX 7900",
          vendor: "AMD",
          index: 0,
          utilizationPercent: null,
          temperatureCelsius: null,
          temperatureSource: null,
          fanPercent: null,
          memoryUsedMb: null,
          memoryTotalMb: null,
          powerWatts: null,
        },
      ],
    }),
  });
  const html = await h.start();

  assert.ok(html.includes('style="--sm-accent:#ED1C24"'));
  assert.ok(html.includes('class="sm-pct sm-gpu-pct">—<'));
  assert.ok(html.includes("显存 —"));
  assert.ok(html.includes("is-zero"), "占位 0 的圆环不画弧");
  assert.ok(!html.includes("风扇 "));
  assert.ok(!html.includes(" W<"));
  assert.ok(!html.includes("sm-chips"), "没有任何 chip 时不渲染容器");
});

test("设置项关闭：温度 / 风扇 / 显存 / 功耗全部不出现，改设置立即生效", async () => {
  const h = createHarness({
    snapshot: baseSnapshot(),
    settings: {
      showTemperatures: false,
      showFans: false,
      showGpuMemory: false,
      showGpuPower: false,
    },
  });
  let html = await h.start();

  assert.ok(!html.includes("72°C"));
  assert.ok(!html.includes("ACPI"));
  assert.ok(!html.includes("sm-fans"));
  assert.ok(!html.includes("1200 RPM"));
  assert.ok(!html.includes("显存 4.0 / 8.0 GB"));
  assert.ok(!html.includes("95.5 W"));
  assert.ok(!html.includes("风扇 40%"), "关掉风扇设置后 GPU 风扇百分比也不显示");
  // 重新打开设置（onSettingsChanged 停旧表 + 重新起表 + 立即取一次）。
  const nextSettings = {
    intervalSeconds: 2,
    showTemperatures: true,
    showFans: true,
    showGpuMemory: true,
    showGpuPower: true,
  };
  h.def.onSettingsChanged.call(h.def, nextSettings);
  assert.ok(h.cleared.length >= 1, "换设置前应停旧定时器");
  await settle();
  html = h.bodyEl.innerHTML;
  assert.ok(html.includes("72°C"));
  assert.ok(html.includes("sm-fans"));
  assert.ok(html.includes("显存 4.0 / 8.0 GB"));
  assert.ok(html.includes("风扇 40%"));
  assert.ok(html.includes("95.5 W"));
});

test("采样中：显示「采样中…」不报 0%；桥失败显示错误态", async () => {
  const h = createHarness({
    snapshot: baseSnapshot({ sampledAt: "0001-01-01T00:00:00+08:00" }),
  });
  const pending = await h.start();
  assert.ok(pending.includes("采样中"));
  assert.ok(!pending.includes("sm-pct"), "采样中不画仪表数字");

  const errorHtml = await h.nextSnapshot(baseSnapshot());
  assert.ok(errorHtml.includes("42%"), "正常快照应恢复渲染");
  h.setFail(true);
  const failed = await h.nextSnapshot(baseSnapshot());
  assert.ok(failed.includes("sm-error"));
  assert.ok(failed.includes("系统数据不可用"));
});

test("趋势：保留最近 30 次采样、GPU 取多卡最大占用、缺数据断线不补零", async () => {
  const h = createHarness({ snapshot: baseSnapshot() });
  await h.start();

  // 第二次采样：GPU 占用 62 与 18 → 趋势取 62。
  await h.nextSnapshot(
    baseSnapshot({
      gpus: [
        Object.assign({}, baseSnapshot().gpus[0], { utilizationPercent: 62 }),
        {
          name: "Intel UHD",
          vendor: "Intel",
          index: 1,
          utilizationPercent: 18,
          memoryUsedMb: 100,
          memoryTotalMb: 1024,
        },
      ],
      cpuPercent: 55,
    })
  );
  const def = h.def;
  assert.equal(def.els.history.length, 2);
  assert.equal(def.els.history[1].cpu, 55);
  assert.equal(def.els.history[1].gpu, 62);
  assert.ok(h.bodyEl.innerHTML.includes("sm-line-cpu"));
  assert.ok(/sm-line-cpu" d="M[^"]+L/.test(h.bodyEl.innerHTML), "两个采样后 CPU 趋势应有折线");

  // 第三次采样 CPU 缺失 → 趋势里 CPU 该点断开（不补 0）；第四次有数据另起一段 M。
  await h.nextSnapshot(baseSnapshot({ cpuPercent: null }));
  assert.equal(def.els.history[2].cpu, null);
  await h.nextSnapshot(baseSnapshot({ cpuPercent: 30 }));
  const cpuPath = h.bodyEl.innerHTML.match(/sm-line-cpu" d="([^"]*)"/);
  assert.ok(cpuPath, "应有 CPU 趋势 path");
  assert.equal((cpuPath[1].match(/M/g) || []).length, 2, "缺数据点应断开，而不是连到 0");

  // 连灌 40 次，历史长度不超过 30。
  for (let i = 0; i < 40; i++) {
    await h.nextSnapshot(baseSnapshot({ cpuPercent: (i * 7) % 100 }));
  }

  assert.equal(def.els.history.length, 30);
});

test("尺寸与生命周期：窄/矮卡打 class、onSizeChanged 收放、dispose 清理", async () => {
  const h = createHarness({ snapshot: baseSnapshot(), size: { w: 180, h: 150 } });
  await h.start();

  assert.ok(h.sysmonEl.classList.contains("is-compact"));
  assert.ok(h.sysmonEl.classList.contains("is-short"));

  h.def.onSizeChanged.call(h.def, { w: 420, h: 320 });
  assert.ok(!h.sysmonEl.classList.contains("is-compact"));
  assert.ok(!h.sysmonEl.classList.contains("is-short"));

  h.def.dispose.call(h.def);
  assert.ok(h.cleared.length >= 1);
  assert.equal(h.def.els.history.length, 0);
});
