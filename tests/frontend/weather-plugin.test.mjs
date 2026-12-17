// 天气插件（plugins/weather）的渲染冒烟测试：假 DOM + 网络桩，跑完整主路径。
//
// 背景：`--plugins-probe` 的桥只有 log（net.fetch 未注册），只能验证「错误态渲染」；
// 这里用真实 API 形状的 fixture 驱动「有数据」主路径（实况 / 逐时 / 逐日 / 空气 / 多地点 /
// 单位换算 / 场景属性 / 闪电随机节奏），把渲染逻辑钉成回归网。
//
// 跑法：node --test tests/frontend/weather-plugin.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const pluginPath = path.join(repoRoot, "plugins", "weather", "index.js");
const manifest = JSON.parse(fs.readFileSync(path.join(repoRoot, "plugins", "weather", "manifest.json"), "utf8"));

/* ---- 假 DOM -------------------------------------------------------------- */

function fakeEl() {
  const el = {
    innerHTML: "",
    style: {},
    attrs: {},
    classes: new Set(),
    children: {},
    classList: {
      add: (...names) => names.forEach((n) => el.classes.add(n)),
      remove: (...names) => names.forEach((n) => el.classes.delete(n)),
      toggle: (name, on) => {
        if (on) el.classes.add(name);
        else el.classes.delete(name);
      },
      contains: (name) => el.classes.has(name),
    },
    setAttribute: (key, value) => {
      el.attrs[key] = String(value);
    },
    getAttribute: (key) => (key in el.attrs ? el.attrs[key] : null),
    addEventListener() {},
    removeEventListener() {},
    closest: () => null,
    contains: () => true,
    querySelector: (selector) => {
      if (!el.children[selector]) el.children[selector] = fakeEl();
      return el.children[selector];
    },
    querySelectorAll: () => Array.from({ length: 6 }, () => fakeEl()),
  };
  return el;
}

/* ---- 网络桩（真实 API 形状的 fixture）------------------------------------ */

function forecastFixture() {
  const hours = [];
  for (let i = 0; i < 25; i++) {
    hours.push(new Date(Date.UTC(2026, 11, 16, 21, 0) + i * 3600000).toISOString().slice(0, 13) + ":00");
  }
  const daily = [];
  for (let i = 0; i < 7; i++) {
    daily.push(new Date(Date.UTC(2026, 11, 16) + i * 86400000).toISOString().slice(0, 10));
  }
  return {
    current: {
      time: "2026-12-16T21:50",
      temperature_2m: 3.2,
      relative_humidity_2m: 87,
      apparent_temperature: 1.1,
      is_day: 0,
      precipitation: 0.6,
      snowfall: 0,
      weather_code: 61,
      cloud_cover: 88,
      pressure_msl: 1013,
      wind_speed_10m: 12,
      wind_direction_10m: 45,
      wind_gusts_10m: 30,
    },
    hourly: {
      time: hours,
      temperature_2m: hours.map((_, i) => 3 + i * 0.1),
      precipitation_probability: hours.map((_, i) => (i % 5) * 15),
      weather_code: hours.map(() => 61),
      visibility: hours.map(() => 8400),
      uv_index: hours.map(() => 1.5),
      dew_point_2m: hours.map(() => 1),
    },
    daily: {
      time: daily,
      weather_code: [61, 3, 0, 80, 71, 2, 1],
      temperature_2m_max: [8, 9, 11, 7, 4, 6, 8],
      temperature_2m_min: [-2, -1, 1, 0, -3, -2, 0],
      sunrise: daily.map((d) => `${d}T07:12`),
      sunset: daily.map((d) => `${d}T17:04`),
      uv_index_max: [3, 3, 4, 2, 1, 3, 3],
      precipitation_probability_max: [40, 10, 0, 80, 60, 20, 10],
      wind_gusts_10m_max: [30, 25, 20, 45, 50, 22, 18],
    },
    minutely_15: {
      time: ["2026-12-16T21:45", "2026-12-16T22:00", "2026-12-16T22:15", "2026-12-16T22:30", "2026-12-16T22:45"],
      precipitation: [0.2, 1.2, 1.4, 0.8, 0.4],
    },
  };
}

function makeBridge(options = {}) {
  const calls = [];
  return {
    calls,
    call(method, params) {
      calls.push({ method, params });
      if (options.failAll) {
        return Promise.reject(new Error("网络不可用"));
      }
      const url = (params && params.url) || "";
      if (url.includes("ipwho.is")) {
        return Promise.resolve({ ok: true, body: JSON.stringify({ success: true, latitude: 30.66667, longitude: 104.06667, city: "Chengdu", region: "Sichuan Sheng" }) });
      }
      if (url.includes("bigdatacloud")) {
        return Promise.resolve({ ok: true, body: JSON.stringify({ city: "成都市", locality: "青羊区", principalSubdivision: "四川省" }) });
      }
      if (url.includes("photon.komoot")) {
        return Promise.resolve({ ok: true, body: JSON.stringify({ features: [{ properties: { name: "武侯区", city: "成都市", type: "district" }, geometry: { coordinates: [104.04, 30.64] } }] }) });
      }
      if (url.includes("geocoding-api.open-meteo.com")) {
        return Promise.resolve({ ok: true, body: JSON.stringify({ results: [{ name: "武侯区", admin1: "成都市", admin2: "成都市", latitude: 30.64, longitude: 104.04 }] }) });
      }
      if (url.includes("air-quality-api")) {
        return Promise.resolve({ ok: true, body: JSON.stringify({ current: { us_aqi: 42, pm2_5: 12, pm10: 20, ozone: 60 } }) });
      }
      if (url.includes("api.open-meteo.com")) {
        return Promise.resolve({ ok: true, body: JSON.stringify(options.forecast || forecastFixture()) });
      }
      return Promise.reject(new Error("未知请求：" + url));
    },
  };
}

/* ---- 装配 --------------------------------------------------------------- */

function boot({ settings, bridge, forecast } = {}) {
  const rootEl = fakeEl();
  let definition = null;
  const pendingTimers = [];
  const sandbox = {
    ScreenMate: {
      register: (def) => {
        definition = def;
      },
    },
    // 一次性 setTimeout 收进队列（可手动触发），托管定时器单独记录。
    setTimeout: (fn) => {
      pendingTimers.push(fn);
      return pendingTimers.length;
    },
    clearTimeout: () => {},
    console: { log() {}, error() {} },
    Math: Object.create(Math),
  };
  sandbox.Math.random = () => 0.001; // 闪电节奏必然触发
  vm.runInNewContext(fs.readFileSync(pluginPath, "utf8"), sandbox, { filename: "weather-index.js" });

  const intervals = [];
  const storageData = {};
  const ctx = {
    root: rootEl,
    settings: Object.assign({ locations: "自动定位", unit: "C", animations: true }, settings),
    size: { w: 800, h: 600 },
    plugin: { id: "weather", name: "天气", version: "2.0.0" },
    theme: { providers: manifest.theme.providers },
    appearance: { performanceTier: "balanced", reducedMotion: false, highContrast: false, colorScheme: "dark" },
    bridge: bridge || makeBridge({ forecast }),
    storage: {
      get: (key) => Promise.resolve(key in storageData ? storageData[key] : null),
      set: (key, value) => {
        storageData[key] = value;
        return Promise.resolve(true);
      },
      remove: (key) => {
        delete storageData[key];
        return Promise.resolve(true);
      },
    },
    setInterval: (fn, ms) => {
      intervals.push({ fn, ms });
      return intervals.length;
    },
    clearInterval: () => {},
    light: { set() {}, clear() {} },
  };

  definition.init(ctx);
  definition.start();
  return { def: definition, ctx, rootEl, weatherEl: rootEl.querySelector(".weather"), intervals, pendingTimers };
}

function settle(ms = 20) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

/* ---- 用例 --------------------------------------------------------------- */

test("主路径：实况 / 逐时 / 7 天 / 详情 / 场景属性", async () => {
  const app = boot();
  await settle();

  const now = app.weatherEl.querySelector(".wx-now").innerHTML;
  assert.match(now, /小雨/, "实况描述要来自天气码");
  assert.match(now, /3<\/span>/, "温度 3.2 → 取整 3");
  assert.match(now, /°C/, "默认摄氏");
  assert.match(now, /体感 1°/, "体感温度");

  assert.match(app.weatherEl.querySelector(".wx-hours").innerHTML, /时/, "逐时条渲染");
  assert.match(app.weatherEl.querySelector(".wx-days").innerHTML, /今天/, "7 天预报渲染");
  const details = app.weatherEl.querySelector(".wx-details").innerHTML;
  assert.match(details, /AQI/, "详情格带空气质量");
  assert.match(details, /42 优/, "AQI 分档");
  assert.match(details, /月相/, "月相（本地推算）");

  // 场景属性：61 = 小雨、夜里（is_day=0）、降水 0.6mm + 分钟级峰值 1.4mm → 雨强 2 档。
  assert.equal(app.weatherEl.attrs["data-scene"], "rain");
  assert.equal(app.weatherEl.attrs["data-rain"], "2");
  assert.equal(app.weatherEl.attrs["data-stars"], "0");
});

test("多地点：概览条含每个地点与温度，缓存键按地点", async () => {
  const app = boot({ settings: { locations: "自动定位, 武侯区" } });
  await settle();

  const places = app.weatherEl.querySelector(".wx-places").innerHTML;
  assert.match(places, /青羊区/, "自动定位反查到区县标签");
  assert.match(places, /武侯区/, "手动地点（Photon 区县级）");
  assert.match(places, /aria-selected="true"/, "当前地点高亮");
});

test("单位 F：温度换算", async () => {
  const app = boot({ settings: { unit: "F" } });
  await settle();

  const expected = Math.round((3.2 * 9) / 5 + 32);
  assert.ok(app.weatherEl.querySelector(".wx-now").innerHTML.includes(`°F`), "单位显示 F");
  assert.ok(app.weatherEl.querySelector(".wx-now").innerHTML.includes(`>${expected}</span>`), `3.2°C → ${expected}°F`);
});

test("网络全挂：错误态不空屏", async () => {
  const app = boot({ bridge: makeBridge({ failAll: true }) });
  await settle();

  assert.match(app.weatherEl.querySelector(".wx-now").innerHTML, /暂时拿不到天气/, "错误态占位");
});

test("雷暴：闪电随机节奏走一次性 class（dispose 清理）", async () => {
  const storm = forecastFixture();
  storm.current.weather_code = 95;
  storm.current.precipitation = 2.5;
  const app = boot({ forecast: storm });
  await settle();

  assert.equal(app.weatherEl.attrs["data-scene"], "storm");
  assert.equal(app.weatherEl.attrs["data-rain"], "3", "强降水 → 雨强 3 档");

  const tick = app.intervals[0].fn;
  tick();
  assert.ok(app.weatherEl.classes.has("flashing"), "tick 触发闪光");
  assert.ok(app.weatherEl.classes.has("bolting"), "随机雷光轮廓");

  app.pendingTimers.forEach((fn) => fn()); // 760ms 一次性定时器
  assert.ok(!app.weatherEl.classes.has("flashing"), "闪光结束后摘掉 class");
});

test("场景色来自 manifest theme.providers（内联样式有透明度变体）", async () => {
  const app = boot();
  await settle();

  const sky = app.weatherEl.querySelector(".wx-sky").style.backgroundImage;
  // 夜里（is_day=0）天空优先取 sky-night 色板（skyProviderOf 的次序）。
  assert.ok(sky.includes(manifest.theme.providers["sky-night"].accent), "夜间天空取 sky-night 色板");
  const rain = app.weatherEl.querySelector(".wx-rain-a").style.backgroundImage;
  assert.match(rain, /repeating-linear-gradient\(/, "雨丝渐变");
  assert.ok(rain.includes(manifest.theme.providers.rain.accent), "雨丝色取 rain 色板");
  assert.match(rain, /[0-9a-fA-F]{6}[0-9a-fA-F]{2}\b/, "透明度变体 = hex + 两位 alpha");
});

/* ---- 尺寸降级阶梯（2026-12-17：自适应变体 + 迟滞）------------------------- */

test("降级阶梯：只选「塞得进当前高度」的最大变体，带迟滞不抖", async () => {
  const app = boot();
  await settle();

  // 模型：各变体的栈高（完整 574 → h-md 448 → h-sm 380 → h-xs 160）。
  // 降档预算 = max(24, 高×28%)；升档要 48px 富余（迟滞）。
  const stacks = [574, 448, 380, 160];
  const levelOf = () =>
    app.weatherEl.classes.has("h-xs")
      ? 3
      : app.weatherEl.classes.has("h-sm")
        ? 2
        : app.weatherEl.classes.has("h-md")
          ? 1
          : 0;
  Object.defineProperty(app.weatherEl, "scrollHeight", {
    configurable: true,
    get: () => stacks[levelOf()],
  });

  const setSize = (h) => {
    app.ctx.size.h = h;
    app.def.onSizeChanged.call(app.def);
  };

  setSize(655);
  assert.equal(levelOf(), 0, "装得下完整变体就不降级");

  setSize(500);
  assert.equal(levelOf(), 0, "挤压 74px（≤ 预算 28%）→ 完整变体不降级（旧实现在 560 就提前降档）");

  setSize(445);
  assert.equal(levelOf(), 1, "挤压超出预算 → h-md(448)");

  setSize(352);
  assert.equal(levelOf(), 1, "h-md 挤 96px（≤ 预算 28%）→ 不降");

  setSize(300);
  assert.equal(levelOf(), 2, "h-md 塞不下 → h-sm(380)");

  setSize(340);
  assert.equal(levelOf(), 2, "迟滞：升档要 48px 富余（448+48>340）→ 保持 h-sm");

  setSize(520);
  assert.equal(levelOf(), 1, "富余够 → 升回 h-md（574+48>520 → 不升到完整）");

  setSize(640);
  assert.equal(levelOf(), 0, "574+48≤640 → 升回完整");

  setSize(220);
  assert.equal(levelOf(), 3, "一路降到 h-xs(160)");
});

test("挤压段挂 .clipped（渐隐收边），不挤不挂", async () => {
  const app = boot();
  await settle();

  const days = app.weatherEl.querySelector(".wx-days");
  days.scrollHeight = 200;
  days.clientHeight = 100;

  app.def.onSizeChanged.call(app.def);
  assert.ok(days.classes.has("clipped"), "被裁掉的段要挂 clipped");

  days.scrollHeight = 100;
  days.clientHeight = 100;
  app.def.onSizeChanged.call(app.def);
  assert.ok(!days.classes.has("clipped"), "装得下就摘掉 clipped");
});

test("变体栈高按脱钩方式量（flex: 0 0 auto + height: auto），量完还原", async () => {
  const app = boot();
  await settle();

  const seen = [];
  Object.defineProperty(app.weatherEl, "scrollHeight", {
    configurable: true,
    get() {
      seen.push([app.weatherEl.style.flex, app.weatherEl.style.height]);
      return 400;
    },
  });
  app.weatherEl.style.height = "320px";
  app.weatherEl.style.flex = "1 1 auto";
  app.ctx.size.h = 600;
  app.def.onSizeChanged.call(app.def);
  assert.ok(seen.length > 0, "确实量过栈高");
  assert.ok(
    seen.every(([flex, height]) => flex === "0 0 auto" && height === "auto"),
    "量高时临时脱钩 flex 拉伸（只设 height:auto 不够 —— 拉伸会压过 inline height）"
  );
  assert.equal(app.weatherEl.style.height, "320px", "量完还原 height");
  assert.equal(app.weatherEl.style.flex, "1 1 auto", "量完还原 flex");
});
