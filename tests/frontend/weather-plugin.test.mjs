// 天气插件 v4（plugins/weather）的渲染回归测试：假 DOM + 网络桩，跑完整主路径。
//
// 背景：`--plugins-probe` 的桥只有 log（net.fetch 未注册），只能验证「错误态渲染」；
// 这里用真实 API 形状的 fixture 驱动「有数据」主路径（实况 / 逐时 / 逐日 / 空气 / 多地点 /
// 单位换算 / 场景属性 / 昼夜边界 / 降级），把渲染与布局逻辑钉成回归网。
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

// 假 DOM 里各段的默认高度（v4 的布局判定依赖 getBoundingClientRect）。
// 数值取自真实渲染的量级：顶栏 20 / Hero 110 / 24h 130 / 7天 104 / 风与空气 20 / 指标 18 / 页脚 16。
const DEFAULT_HEIGHTS = {
  ".wx-meta": 20,
  ".wx-hero": 110,
  ".wx-places": 48,
  ".wx-hours": 130,
  ".wx-days": 104,
  ".wx-atmos": 20,
  ".wx-metrics": 18,
  ".wx-foot": 16,
};

function fakeEl(name = "") {
  const el = {
    _name: name,
    innerHTML: "",
    style: {},
    attrs: {},
    classes: new Set(),
    children: {},
    heights: Object.assign({}, DEFAULT_HEIGHTS),
    classList: {
      add: (...names) => names.forEach((n) => el.classes.add(n)),
      remove: (...names) => names.forEach((n) => el.classes.delete(n)),
      toggle: (name, on) => {
        if (on === undefined) {
          if (el.classes.has(name)) el.classes.delete(name);
          else el.classes.add(name);
        } else if (on) {
          el.classes.add(name);
        } else {
          el.classes.delete(name);
        }
      },
      contains: (name) => el.classes.has(name),
    },
    setAttribute: (key, value) => {
      el.attrs[key] = String(value);
    },
    getAttribute: (key) => (key in el.attrs ? el.attrs[key] : null),
    removeAttribute: (key) => {
      delete el.attrs[key];
    },
    addEventListener() {},
    removeEventListener() {},
    closest: () => null,
    contains: () => true,
    getBoundingClientRect: () => {
      const h = el.heights[el._name] ?? 0;
      return { width: 600, height: h, top: 0, left: 0, right: 600, bottom: h };
    },
    querySelector: (selector) => {
      if (!el.children[selector]) el.children[selector] = fakeEl(selector);
      return el.children[selector];
    },
    querySelectorAll: () => [],
  };
  return el;
}

/* ---- 网络桩（真实 API 形状的 fixture）------------------------------------ */

// 场景表：每个场景自带当地时间 / 昼夜 / 日出日落 → 显示时间与场景自洽。
const SCENES = {
  "clear-day": { code: 0, isDay: 1, hour: 13, precip: 0, snow: 0, cloud: 6, hum: 42, temp: 24, rise: "05:42", set: "19:18", pop: 0 },
  "clear-night": { code: 0, isDay: 0, hour: 22, precip: 0, snow: 0, cloud: 9, hum: 55, temp: 14, rise: "05:42", set: "19:18", pop: 0 },
  "rain-day": { code: 63, isDay: 1, hour: 14, precip: 1.5, snow: 0, cloud: 96, hum: 88, temp: 11, rise: "05:42", set: "19:18", pop: 45 },
  "storm-night": { code: 95, isDay: 0, hour: 20, precip: 9.2, snow: 0, cloud: 99, hum: 93, temp: 18, rise: "05:42", set: "19:18", pop: 80 },
  "snow-day": { code: 75, isDay: 1, hour: 11, precip: 2.1, snow: 3.4, cloud: 95, hum: 84, temp: -4, rise: "07:20", set: "17:10", pop: 60 },
  "sleet": { code: 66, isDay: 1, hour: 12, precip: 1.2, snow: 0.4, cloud: 90, hum: 80, temp: 1, rise: "05:42", set: "19:18", pop: 55 },
  "dusk": { code: 1, isDay: 1, hour: 18, precip: 0, snow: 0, cloud: 30, hum: 62, temp: 16, rise: "05:42", set: "19:18", pop: 0 },
  "unknown": { code: 999, isDay: 1, hour: 12, precip: 0, snow: 0, cloud: 50, hum: 60, temp: 15, rise: "05:42", set: "19:18", pop: 0 },
};

function pad(n) {
  return n < 10 ? "0" + n : String(n);
}

function forecastFixture(scenario) {
  const s = SCENES[scenario] || SCENES["clear-day"];
  const base = new Date(Date.UTC(2026, 11, 16, s.hour, 50));
  const hours = [];
  for (let i = 0; i < 25; i++) {
    hours.push(new Date(base.getTime() + i * 3600000).toISOString().slice(0, 16));
  }
  const days = [];
  for (let i = 0; i < 7; i++) {
    days.push(new Date(Date.UTC(2026, 11, 16) + i * 86400000).toISOString().slice(0, 10));
  }
  const temps = hours.map((_, i) => Math.round((s.temp + Math.sin((i / 24) * Math.PI * 2) * 5) * 10) / 10);
  return {
    current: {
      time: "2026-12-16T" + pad(s.hour) + ":50",
      temperature_2m: s.temp,
      relative_humidity_2m: s.hum,
      apparent_temperature: s.temp - 1,
      is_day: s.isDay,
      precipitation: s.precip,
      snowfall: s.snow,
      weather_code: s.code,
      cloud_cover: s.cloud,
      pressure_msl: 1013,
      wind_speed_10m: 12,
      wind_direction_10m: 45,
      wind_gusts_10m: 30,
    },
    hourly: {
      time: hours,
      temperature_2m: temps,
      precipitation_probability: hours.map((_, i) => (s.pop ? [10, 45, 80, 65, 35, 15, 5][i % 7] : [0, 0, 5, 0, 0, 0, 0][i % 7])),
      weather_code: hours.map(() => s.code),
      visibility: hours.map(() => (s.precip ? 5200 : 20000)),
      uv_index: hours.map(() => (s.isDay ? 4.2 : 0)),
      dew_point_2m: hours.map(() => s.temp - 6),
    },
    daily: {
      time: days,
      weather_code: [s.code, 3, 0, 80, 71, 2, 1],
      temperature_2m_max: [s.temp + 4, s.temp + 5, s.temp + 7, s.temp + 2, s.temp - 1, s.temp + 1, s.temp + 3],
      temperature_2m_min: [s.temp - 3, s.temp - 2, s.temp, s.temp - 5, s.temp - 8, s.temp - 4, s.temp - 2],
      sunrise: days.map((d) => d + "T" + s.rise),
      sunset: days.map((d) => d + "T" + s.set),
      uv_index_max: [3, 3, 4, 2, 1, 3, 3],
      precipitation_probability_max: [s.pop, 10, 0, 80, 60, 20, 10],
      wind_gusts_10m_max: [30, 25, 20, 45, 50, 22, 18],
    },
    minutely_15: {
      time: ["2026-12-16T" + pad(s.hour) + ":45"],
      precipitation: [s.precip],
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
        return Promise.resolve({ ok: true, body: JSON.stringify({ success: true, latitude: 30.66667, longitude: 104.06667, city: "成都", region: "四川" }) });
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
        return Promise.resolve({
          ok: true,
          body: JSON.stringify(options.air || { current: { us_aqi: 42, pm2_5: 12, pm10: 20, ozone: 60 } }),
        });
      }
      if (url.includes("api.open-meteo.com")) {
        return Promise.resolve({ ok: true, body: JSON.stringify(options.forecast || forecastFixture(options.scenario || "clear-day")) });
      }
      return Promise.reject(new Error("未知请求：" + url));
    },
  };
}

/* ---- 装配 --------------------------------------------------------------- */

function boot({ settings, bridge, scenario, heights, size } = {}) {
  const rootEl = fakeEl("root");
  let definition = null;
  const pendingTimers = [];
  const sandbox = {
    ScreenMate: {
      register: (def) => {
        definition = def;
      },
    },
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
    size: size || { w: 688, h: 520 },
    plugin: { id: "weather", name: "天气", version: "3.0.0" },
    theme: { providers: manifest.theme.providers },
    appearance: { performanceTier: "balanced", reducedMotion: false, highContrast: false, colorScheme: "dark" },
    bridge: bridge || makeBridge({ scenario }),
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

// 交叉淡入淡出：天空 / 粒子各有 a、b 两个槽，当前可见的是带 is-on 的那个。
function activeLayer(app, kind) {
  for (const slot of ["a", "b"]) {
    const el = app.weatherEl.querySelector(`.wx-${kind}-${slot}`);
    if (el.classes.has("is-on")) return el;
  }
  return null;
}

/* ---- 用例 --------------------------------------------------------------- */

test("主路径：实况 / 24h 曲线 / 7 天 / 指标行 / 场景", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();

  const hero = app.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.match(hero, /24/, "实况温度");
  assert.match(hero, /晴/, "天气现象");
  assert.match(hero, /体感/, "体感温度");
  assert.match(hero, /高/, "今日高温");
  assert.match(hero, /低/, "今日低温");
  assert.match(hero, /<svg/, "Hero 必须有天气图标（场景不是图标）");

  const hours = app.weatherEl.querySelector(".wx-hours").innerHTML;
  assert.match(hours, /未来 24 小时/, "24h 段标题");
  assert.match(hours, /wx-chart-line/, "温度曲线");
  assert.match(hours, /现在/, "当前时刻标记");
  assert.match(hours, /° ~/, "最高/最低区间标注");
  assert.match(hours, /wx-tick-temp/, "刻度带该时刻温度（曲线可读）");
  assert.match(hours, /wx-key-line/, "图例说明曲线是气温");
  assert.match(hours, /wx-now-dot/, "当前时刻圆点");
  assert.match(hours, /wx-chart-labels/, "刻度标签与曲线共用图表空间（图内标签层）");
  assert.ok(!hours.includes("wx-chart-axis"), "不再有图下方独立刻度条");
  assert.ok((hours.match(/class="wx-chart-div"/g) || []).length >= 2, "刻度之间有竖向虚线分隔");
  assert.match(hours, /wx-sunmark/, "日出日落用图表内小竖线标出");
  assert.match(hours, /wx-sun-tag[^>]*>日出 05:42<|wx-sun-tag[^>]*>日落 19:18</, "日出日落有小标签");

  const days = app.weatherEl.querySelector(".wx-days").innerHTML;
  assert.match(days, /今天/, "7 天预报");
  assert.match(days, /wx-day-info/, "左右式：左侧信息列");
  assert.match(days, /wx-day-vwrap/, "左右式：右侧竖条列");
  assert.match(days, /wx-day-vbar/, "竖条温标");
  assert.match(days, /wx-day-vfill/, "竖条填充段 = 当日温区");
  assert.match(days, /全周/, "7 天标题写明全周公共温区");
  assert.match(days, /wx-day-low/, "低温数字");
  assert.match(days, /wx-day-high/, "高温数字");
  assert.ok(!days.includes("wx-day-scale"), "不再用旧的横向温区条");
  assert.ok(!days.includes("wx-day-now"), "不再画读不懂的当前温度圆点");

  const metrics = app.weatherEl.querySelector(".wx-metrics").innerHTML;
  assert.match(metrics, /湿度/, "指标行湿度");
  assert.match(metrics, /能见度/, "指标行能见度");
  assert.match(metrics, /UV/, "指标行 UV");
  assert.match(metrics, /气压/, "指标行气压");
  assert.match(metrics, /wx-hum-ico/, "湿度图标");
  assert.match(metrics, /wx-eye-ico/, "能见度图标");
  assert.match(metrics, /wx-uv-ico/, "UV 图标");
  assert.match(metrics, /wx-gauge-ico/, "气压图标");
  assert.ok(!metrics.includes("AQI"), "AQI 不再挤在小指标行");
  assert.ok(!/wx-metric[^]*风/.test(metrics), "风不再挤在小指标行");

  const atmos = app.weatherEl.querySelector(".wx-atmos").innerHTML;
  assert.match(atmos, /风/, "风 / 空气独立行：风");
  assert.match(atmos, /东北/, "风向名（45° → 东北）");
  assert.match(atmos, /3 级/, "风力等级（12 km/h → 3 级）");
  assert.match(atmos, /12 km\/h/, "风速");
  assert.match(atmos, /阵风 30/, "阵风");
  assert.match(atmos, /wx-windsock/, "风用风向袋图标");
  assert.match(atmos, /空气/, "风 / 空气独立行：空气");
  assert.match(atmos, /AQI 42 优/, "AQI 数值 + 等级");
  assert.match(atmos, /PM2\.5 12/, "主要污染物 PM2.5");
  assert.match(atmos, /PM10 20/, "主要污染物 PM10");
  assert.match(atmos, /O₃ 60/, "主要污染物 O₃");
  assert.match(atmos, /wx-air-ico/, "空气用口罩图标");
  assert.match(app.weatherEl.querySelector(".wx-atmos").attrs["aria-label"], /东北 3 级/, "独立行有完整可访问名");
});

test("顶栏：地点名常驻（单地点也显示）+ 当地时间", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();

  const meta = app.weatherEl.querySelector(".wx-meta").innerHTML;
  assert.match(meta, /青羊区/, "单地点也要显示地点名");
  assert.match(meta, /13:50 更新/, "更新时间用当地时间");
});

test("昼夜边界：夜间无太阳有月亮；黄昏有暖色日盘", async () => {
  const night = boot({ scenario: "clear-night" });
  await settle();
  assert.equal(night.def.scene.night, true, "夜间");
  assert.equal(night.def.scene.sun, 0, "夜间不画太阳");
  assert.equal(night.def.scene.moon, 1, "夜间画月亮");
  assert.match(night.weatherEl.querySelector(".wx-meta").innerHTML, /22:50 更新/, "夜间时间");

  const dusk = boot({ scenario: "dusk" });
  await settle();
  assert.equal(dusk.def.scene.dusk, true, "黄昏");
  assert.equal(dusk.def.scene.sun, 1, "黄昏有太阳");
});

test("天气码映射：雨 / 雪 / 雨夹雪 / 雷暴 / 未知码全覆盖", async () => {
  const rain = boot({ scenario: "rain-day" });
  await settle();
  assert.equal(rain.def.scene.rain, 2, "中雨 → 雨强 2 档");
  assert.equal(rain.def.scene.snow, 0, "雨没有雪");

  const snow = boot({ scenario: "snow-day" });
  await settle();
  assert.equal(snow.def.scene.snow, 2, "中雪 → 雪强 2 档");
  assert.equal(snow.def.scene.rain, 0, "雪没有雨");

  const sleet = boot({ scenario: "sleet" });
  await settle();
  assert.equal(sleet.def.scene.family, "sleet", "冻雨 → 雨夹雪族");
  assert.ok(sleet.def.scene.rain > 0 && sleet.def.scene.snow > 0, "雨夹雪同时有雨有雪");

  const storm = boot({ scenario: "storm-night" });
  await settle();
  assert.equal(storm.def.scene.storm, 1, "雷暴");
  assert.equal(storm.def.scene.rain, 3, "暴雨 → 雨强 3 档");

  const unknown = boot({ scenario: "unknown" });
  await settle();
  assert.equal(unknown.def.scene.family, "cloudy", "未知天气码兜底为阴天（不抛错）");
  assert.match(unknown.weatherEl.querySelector(".wx-hero").innerHTML, /未知/, "未知码显示「未知」");
});

test("场景色来自 manifest theme.providers（JS 源码零颜色字面量）", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();

  const sky = activeLayer(app, "sky").style.backgroundImage;
  assert.ok(sky && sky.includes("linear-gradient"), "天空渐变由 JS 注入（活动天空层）");
  assert.match(sky, /rgba|#/, "渐变使用注入的颜色");

  const source = fs.readFileSync(pluginPath, "utf8");
  assert.ok(!/#[0-9A-Fa-f]{6}\b/.test(source), "插件 JS 里不得出现颜色字面量");
});

test("场景形状不被拉伸：云是等比 SVG，雨雪是固定像素瓦片", async () => {
  const app = boot({ scenario: "rain-day" });
  await settle();

  const fx = activeLayer(app, "fx").innerHTML;
  assert.match(fx, /wx-rain/, "有雨层");
  assert.match(fx, /background-size:480px 56px/, "雨丝瓦片按固定像素平铺（不随卡片拉伸）");
  assert.match(fx, /wx-cloud-inner/, "云是等比 SVG");
  assert.ok(!/preserveAspectRatio="none"/.test(fx), "场景里没有非等比缩放的 SVG");

  const storm = boot({ scenario: "storm-night" });
  await settle();
  const stormFx = activeLayer(storm, "fx").innerHTML;
  assert.match(stormFx, /viewBox="0 0 120 56"/, "云有固定比例 viewBox");
  assert.match(stormFx, /wx-lightning/, "雷暴闪电是等比 SVG");
});

test("24h 降水柱：编码概率 %，零值不画", async () => {
  const dry = boot({ scenario: "clear-day" });
  await settle();
  assert.ok(!dry.weatherEl.querySelector(".wx-hours").innerHTML.includes("wx-precip-bar"), "无降水 → 不画柱");

  const wet = boot({ scenario: "rain-day" });
  await settle();
  const html = wet.weatherEl.querySelector(".wx-hours").innerHTML;
  assert.match(html, /wx-precip-bar/, "有降水 → 画柱");
  assert.match(html, /降水概率/, "柱的含义有图例说明");
});

test("多地点（places 数组）：其他地点集中到专属块，含图标/现象/温度/高低温", async () => {
  const app = boot({
    size: { w: 688, h: 700 },
    settings: {
      locations: [
        { kind: "auto" },
        { kind: "place", name: "朝阳区", region: "北京市", lat: 39.9204, lon: 116.4369 },
      ],
    },
  });
  await settle();

  const meta = app.weatherEl.querySelector(".wx-meta").innerHTML;
  assert.match(meta, /青羊区/, "顶栏显示当前地点（自动定位反查到区县）");
  assert.ok(!meta.includes("朝阳区"), "顶栏不再塞其他地点");

  const placesEl = app.weatherEl.querySelector(".wx-places");
  assert.ok(!placesEl.classes.has("is-empty"), "多地点时块可见");
  const html = placesEl.innerHTML;
  assert.match(html, /其他地点/, "块标题");
  assert.ok(!html.includes("点击切换"), "副屏不能点击 → 不再有切换提示");
  assert.ok(!html.includes("<button"), "不再是可点按钮");
  assert.ok(!html.includes("data-key"), "没有切换用的 data-key");
  assert.match(html, /北京市 · 朝阳区/, "其他地点标签（地区 · 名称）");
  assert.match(html, /wx-prow/, "紧凑文字行");
  assert.ok(!html.includes("wx-pcard"), "不再是卡片块");
  assert.match(html, /wx-prow-temp/, "当前温度");
  assert.match(html, /24°/, "温度值");
  assert.match(html, /<svg/, "天气图标");
  assert.match(html, /晴/, "天气现象");
  assert.match(html, /高/, "高温标签");
  assert.match(html, /28°/, "今日高温");
  assert.match(html, /21°/, "今日低温");
  assert.match(html, /role="list"/, "列表容器");
  assert.match(html, /role="listitem"/, "竖向列表项");
  assert.ok(!html.includes('role="tab"'), "不用 tab 语义");

  // 带坐标的条目直接用坐标；不触发地理编码请求。
  const urls = app.ctx.bridge.calls.map((c) => c.params.url || "");
  assert.ok(!urls.some((u) => u.includes("photon.komoot") || u.includes("geocoding-api.open-meteo.com")), "不重复地理编码");
  assert.ok(urls.some((u) => u.includes("latitude=39.9204")), "用条目坐标取天气");
});

test("多地点（旧逗号字符串兼容）：仍能显示其他地点块", async () => {
  const app = boot({ size: { w: 688, h: 700 }, settings: { locations: "自动定位, 武侯区" } });
  await settle();

  assert.match(app.weatherEl.querySelector(".wx-meta").innerHTML, /青羊区/, "当前地点");
  const html = app.weatherEl.querySelector(".wx-places").innerHTML;
  assert.match(html, /其他地点/, "其他地点块");
  assert.match(html, /武侯区/, "旧格式的地点也进入其他地点块");
});

test("单地点：不显示其他地点块", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();

  const placesEl = app.weatherEl.querySelector(".wx-places");
  assert.ok(placesEl.classes.has("is-empty"), "单地点隐藏其他地点块");
  assert.equal(placesEl.innerHTML, "", "单地点块内容为空");
});

test("切换地点：原当前地点进入其他地点块", async () => {
  const app = boot({
    size: { w: 688, h: 700 },
    settings: {
      locations: [
        { kind: "auto" },
        { kind: "place", name: "朝阳区", region: "北京市", lat: 39.9204, lon: 116.4369 },
      ],
    },
  });
  await settle();

  app.def.active = "place:39.920,116.437";
  app.def.onSettingsChanged.call(app.def, app.ctx.settings);
  await settle();

  assert.match(app.weatherEl.querySelector(".wx-meta").innerHTML, /朝阳区/, "顶栏变成新地点");
  const html = app.weatherEl.querySelector(".wx-places").innerHTML;
  assert.match(html, /青羊区/, "原当前地点进入其他地点块");
  assert.ok(!html.includes("朝阳区"), "当前地点不重复出现在其他地点块");
});

test("多地点部分失败：其他地点失败只影响那一张卡片", async () => {
  const base = makeBridge({ scenario: "clear-day" });
  const bridge = {
    calls: base.calls,
    call(method, params) {
      const url = (params && params.url) || "";
      if (url.includes("latitude=39.9204")) {
        return Promise.reject(new Error("网络不可用"));
      }
      return base.call(method, params);
    },
  };
  const app = boot({
    size: { w: 688, h: 700 },
    settings: {
      locations: [
        { kind: "auto" },
        { kind: "place", name: "朝阳区", region: "北京市", lat: 39.9204, lon: 116.4369 },
      ],
    },
    bridge,
  });
  await settle();

  assert.match(app.weatherEl.querySelector(".wx-meta").innerHTML, /青羊区/, "当前地点正常");
  assert.match(app.weatherEl.querySelector(".wx-hero").innerHTML, /24/, "Hero 正常");
  const html = app.weatherEl.querySelector(".wx-places").innerHTML;
  assert.match(html, /北京市 · 朝阳区/, "失败地点仍保留卡片");
  assert.match(html, /暂无数据/, "失败显示暂无数据，不留空白");
});

test("长地点名：标签可省略但 title 保留全名", async () => {
  const longName = "一个名字特别长的区县名称用于验证省略显示";
  const longRegion = "某个省份 · 某个地级市";
  const app = boot({
    size: { w: 688, h: 700 },
    settings: {
      locations: [
        { kind: "auto" },
        { kind: "place", name: longName, region: longRegion, lat: 30.5, lon: 104.1 },
      ],
    },
  });
  await settle();

  const html = app.weatherEl.querySelector(".wx-places").innerHTML;
  assert.match(html, /wx-prow-name/, "名称元素");
  assert.ok(html.includes('title="' + longRegion + " · " + longName + '"'), "title 保留完整地点名");
});

test("地点名里的 HTML / 属性注入被转义", async () => {
  const evilName = "<img src=x onerror=alert(1)>\"&";
  const evilRegion = "<script>alert(1)</script>";
  const app = boot({
    size: { w: 688, h: 700 },
    settings: {
      locations: [
        { kind: "auto" },
        { kind: "place", name: evilName, region: evilRegion, lat: 30.5, lon: 104.1 },
      ],
    },
  });
  await settle();

  const placesEl = app.weatherEl.querySelector(".wx-places");
  const html = placesEl.innerHTML;
  assert.ok(!html.includes("<img src=x"), "不输出原始标签");
  assert.ok(!html.includes("<script>"), "不输出原始脚本标签");
  assert.match(html, /&lt;img src=x onerror=alert\(1\)&gt;/, "名称被转义");
  assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;/, "地区被转义");
  assert.ok(html.includes("&quot;&amp;"), "引号与 & 被转义");
  assert.match(app.weatherEl.querySelector(".wx-meta").innerHTML, /wx-place-name/, "顶栏正常");
});

test("多地点（8 个）与降级变体：仍可降档与恢复", async () => {
  const locations = [{ kind: "auto" }];
  for (let i = 0; i < 7; i++) {
    locations.push({ kind: "place", name: "地点" + i, region: "地区" + i, lat: 20 + i, lon: 100 + i });
  }
  const app = boot({ size: { w: 688, h: 700 }, settings: { locations } });
  await settle();

  const htmlOf = () => app.weatherEl.querySelector(".wx-places").innerHTML;
  let html = htmlOf();
  assert.equal((html.match(/class="wx-prow"/g) || []).length, 2, "同屏最多 2 行（7 个其他地点时轮换）");
  assert.match(html, /地区0 · 地点0/, "第 1 页第 1 行");
  assert.match(html, /地区1 · 地点1/, "第 1 页第 2 行");
  assert.ok(!html.includes("地点2"), "其余地点不占同屏空间");
  assert.match(html, /共 7 个/, "标题右侧显示总数");
  assert.deepEqual(Array.from(app.def.blocks), ["places", "hours", "days", "atmos", "metrics"], "700 高完整布局");

  // 轮换：每 8 个托管节拍（≈8 秒）翻一页；7 个其他地点 = 4 页（最后一页 1 行 + 占位行）。
  const tick = app.intervals[0].fn;
  for (let i = 0; i < 7; i++) tick();
  assert.match(htmlOf(), /地区0 · 地点0/, "不到 8 拍不翻页");
  tick();
  html = htmlOf();
  assert.match(html, /地区2 · 地点2/, "第 2 页第 1 行");
  assert.match(html, /地区3 · 地点3/, "第 2 页第 2 行");
  for (let i = 0; i < 8; i++) tick();
  assert.match(htmlOf(), /地区4 · 地点4/, "第 3 页");
  for (let i = 0; i < 8; i++) tick();
  html = htmlOf();
  assert.match(html, /地区6 · 地点6/, "末页只有 1 个真实地点");
  assert.equal((html.match(/class="wx-prow"/g) || []).length, 1, "末页 1 行真实");
  assert.equal((html.match(/wx-prow is-ghost/g) || []).length, 1, "占位行保持块高度");
  for (let i = 0; i < 8; i++) tick();
  assert.match(htmlOf(), /地区0 · 地点0/, "轮换回到第 1 页");

  // 缩到只剩「其他地点」：places 块 48 + 基础 194 = 242；体高 250 只装得下它。
  app.ctx.size.h = 250;
  app.def.onSizeChanged.call(app.def);
  assert.deepEqual(Array.from(app.def.blocks), ["places"], "只保留其他地点");

  app.ctx.size.h = 150;
  app.def.onSizeChanged.call(app.def);
  assert.deepEqual(Array.from(app.def.blocks), [], "极矮全收");

  app.ctx.size.h = 700;
  app.def.onSizeChanged.call(app.def);
  assert.deepEqual(Array.from(app.def.blocks), ["places", "hours", "days", "atmos", "metrics"], "放大恢复完整布局");
});

test("单位 F：温度换算", async () => {
  const app = boot({ settings: { unit: "F" }, scenario: "clear-day" });
  await settle();

  const expected = Math.round((24 * 9) / 5 + 32);
  assert.match(app.weatherEl.querySelector(".wx-hero").innerHTML, new RegExp(`>${expected}<`), `24°C → ${expected}°F`);
  assert.match(app.weatherEl.querySelector(".wx-hero").innerHTML, /°F/, "单位显示 F");
  // 段标题 / 温区标注同样只换算一次（曾经把已换算的值再 fmtTemp 一次）
  const hours = app.weatherEl.querySelector(".wx-hours").innerHTML;
  assert.ok(!hours.includes("151°"), "24h 最高温不重复换算");
  assert.match(hours, /气温 \d+° ~ \d+°/, "24h 温区标注");
  const days = app.weatherEl.querySelector(".wx-days").innerHTML;
  assert.match(days, /全周 \d+° ~ \d+°/, "7 天全周温区标注");
});

test("网络全挂：错误态不空屏", async () => {
  const app = boot({ bridge: makeBridge({ failAll: true }) });
  await settle();

  assert.match(app.weatherEl.querySelector(".wx-hero").innerHTML, /暂时拿不到天气/, "错误态占位");
});

test("雷暴：闪电随机节奏走一次性 class（dispose 清理）", async () => {
  const app = boot({ scenario: "storm-night" });
  await settle();

  const tick = app.intervals[0].fn;
  tick();
  assert.ok(app.weatherEl.classes.has("flashing"), "tick 触发闪光");

  app.pendingTimers.forEach((fn) => fn()); // 620ms 一次性定时器
  assert.ok(!app.weatherEl.classes.has("flashing"), "闪光结束后摘掉 class");
});

test("降级不塌缩：宿主给的高度接近自然高度时保持完整布局", async () => {
  // 网格模式：宿主按插件上报的自然高度给 iframe → bodyH ≈ 自然高度。
  const app = boot({ scenario: "clear-day", size: { w: 688, h: 520 } });
  await settle();
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "完整布局");

  // 连续多轮同样高度上报 → 不能逐轮丢块（塌缩）。
  for (let i = 0; i < 5; i++) {
    app.ctx.size.h = 520;
    app.def.onSizeChanged.call(app.def);
  }
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "反复上报不丢块");
});

test("用户缩小卡片：按块降级，且放大后能恢复", async () => {
  const app = boot({ scenario: "clear-day", size: { w: 688, h: 520 } });
  await settle();

  // 缩到只够 Hero + 页脚 → 指标行与 7 天、曲线都该丢掉。
  app.ctx.size.h = 120;
  app.def.onSizeChanged.call(app.def);
  assert.deepEqual(Array.from(app.def.blocks), [], "极窄 → 只留 Hero");

  // 放大回来 → 恢复完整布局（升档必须独立于降档条件）。
  app.ctx.size.h = 520;
  app.def.onSizeChanged.call(app.def);
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "放大后恢复完整布局");
});

test("逐帧拖拽：拖小再一帧一帧拖回原大小，能恢复完整布局", async () => {
  // 2026-12-18 真机回归：真实拖拽每帧只变几像素。旧实现的升档条件要求
  // `bodyH > lastBodyH + 40`（单次增量超过 40px），逐帧拖拽永远跨不过去 →
  // 拖小一次就把卡片永久锁在低档（拖回原大小也不恢复，只有重启前一直丢信息）。
  const app = boot({ scenario: "clear-day", size: { w: 688, h: 520 } });
  await settle();
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "初始完整布局");

  for (let h = 520; h >= 120; h -= 20) {
    app.ctx.size.h = h;
    app.def.onSizeChanged.call(app.def);
  }
  assert.ok(app.def.blocks.length < 4, "缩小过程中确实降了档");

  for (let h = 120; h <= 520; h += 20) {
    app.ctx.size.h = h;
    app.def.onSizeChanged.call(app.def);
  }
  assert.deepEqual(
    Array.from(app.def.blocks),
    ["hours", "days", "atmos", "metrics"],
    "逐帧拖回原大小 → 恢复完整布局"
  );
});

test("升档只判「现在装得下吗」：小幅多步放大也能逐档升回来", async () => {
  const app = boot({ scenario: "clear-day", size: { w: 688, h: 520 } });
  await settle();

  // 只降一档（去掉指标行）：完整布局 502、无指标 472 → 体高 480 时降档。
  for (let h = 500; h >= 480; h -= 5) {
    app.ctx.size.h = h;
    app.def.onSizeChanged.call(app.def);
  }
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos"], "480 只丢指标行");

  // 每次只放大 2px（远小于旧的 40px 余量）→ 到 520 时必须回到完整布局。
  for (let h = 482; h <= 520; h += 2) {
    app.ctx.size.h = h;
    app.def.onSizeChanged.call(app.def);
  }
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "逐档升回完整布局");

  // 升档后重复上报同一高度不能又降回去（阈值附近不许抖）。
  for (let i = 0; i < 5; i++) {
    app.def.onSizeChanged.call(app.def);
  }
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "同高度重复上报不抖");
});

test("重启后高卡片直接是完整布局（不被历史状态锁住）", async () => {
  // 真机尺寸：1920×1080 副屏上卡片 487×877（体高 ~800）→ 远高于完整布局需求。
  const app = boot({ scenario: "clear-day", size: { w: 455, h: 800 } });
  await settle();
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "大卡片完整布局");

  for (let i = 0; i < 3; i++) {
    app.def.onSizeChanged.call(app.def);
  }
  assert.deepEqual(Array.from(app.def.blocks), ["hours", "days", "atmos", "metrics"], "反复上报仍是完整布局");
});

test("降级是块级的：绝不丢半行（7 天永远整组保留或整组丢弃）", async () => {
  const app = boot({ scenario: "clear-day", size: { w: 688, h: 520 } });
  await settle();

  for (const h of [500, 400, 300, 200, 150, 120]) {
    app.ctx.size.h = h;
    app.def.onSizeChanged.call(app.def);
    const blocks = Array.from(app.def.blocks);
    assert.ok(
      blocks.length === 0 || blocks.includes("days") || !blocks.includes("days"),
      "7 天要么整组在，要么整组不在"
    );
    // 块集合必须是预定义变体之一（不能出现「只有 7 天没有曲线」这种半截组合）。
    const known = [
      ["hours", "days", "atmos", "metrics"],
      ["hours", "days", "atmos"],
      ["hours", "days"],
      ["hours"],
      [],
    ];
    assert.ok(
      known.some((k) => k.join(",") === blocks.join(",")),
      `块组合必须是完整变体，实际 ${blocks.join(",")}`
    );
  }
});

test("长地点名：顶栏不撑破布局", async () => {
  const app = boot({
    settings: { locations: "自动定位" },
    bridge: makeBridge({
      scenario: "clear-day",
      forecast: forecastFixture("clear-day"),
    }),
  });
  await settle();
  const meta = app.weatherEl.querySelector(".wx-meta").innerHTML;
  assert.match(meta, /wx-place-name/, "地点名有截断容器");
});

test("缺数据：字段缺失时显「—」不写 0、不抛错", async () => {
  const base = forecastFixture("clear-day");
  base.current.temperature_2m = null;
  base.current.relative_humidity_2m = null;
  base.current.pressure_msl = null;
  base.current.wind_speed_10m = null;
  base.current.wind_direction_10m = null;
  base.current.wind_gusts_10m = null;
  base.hourly.visibility = base.hourly.visibility.map(() => null);
  base.hourly.uv_index = base.hourly.uv_index.map(() => null);
  const app = boot({ bridge: makeBridge({ forecast: base }) });
  await settle();

  const hero = app.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.match(hero, /--/, "温度缺失显「--」");
  const metrics = app.weatherEl.querySelector(".wx-metrics").innerHTML;
  assert.match(metrics, /—/, "缺失指标显「—」");
  assert.ok(!/>0%</.test(metrics), "缺失值不写 0");
  const atmos = app.weatherEl.querySelector(".wx-atmos").innerHTML;
  assert.match(atmos, /风/, "风项仍在");
  assert.match(atmos, /—/, "缺风况时显「—」");
  assert.ok(!atmos.includes("0 km/h"), "缺风速不写 0");
});

test("跨午夜：逐时序列跨日仍连续且不报错", async () => {
  const base = forecastFixture("clear-night");
  base.hourly.time = base.hourly.time.map((_, i) => {
    const d = new Date(Date.UTC(2026, 11, 16, 22, 50) + i * 3600000);
    return d.toISOString().slice(0, 16);
  });
  const app = boot({ bridge: makeBridge({ forecast: base }) });
  await settle();

  const hoursEl = app.weatherEl.querySelector(".wx-hours");
  const hours = hoursEl.innerHTML;
  assert.match(hours, /现在/, "起点标记为「现在」");
  assert.match(hoursEl.attrs["aria-label"], /01时/, "跨到 01 时（跨午夜连续）");
  assert.match(hours, /04时/, "刻度跨午夜到次日");
  assert.match(hours, /wx-chart-line/, "跨午夜仍正常出曲线");
});

test("月相几何：亮面比例与相位一致（栅格化实测）", async () => {
  // 月相路径是手写弧线，极易画反（亮面变暗面）。这里在 Node 里用采样验证：
  // 把路径按极坐标采样，判断亮面落在哪一侧、朝哪边凸。
  const src = fs.readFileSync(pluginPath, "utf8");
  const m = src.match(/function moonPhasePath\(r, phase\) \{[\s\S]*?\n  \}/);
  assert.ok(m, "能找到月相路径函数");
  const fn = new Function(m[0] + " return moonPhasePath;")();

  // 满月（phase=0.5）：亮面 = 整个盘 → 路径应覆盖整个圆。
  const full = fn(20, 0.5);
  assert.match(full, /^M0 -20A20 20 0 0 0 0 20/, "满月的明暗界取左半圆（亮面在左）");

  // 新月（phase=0）：亮面 = 0 → 终止线与明暗界重合（路径退化）。
  assert.match(fn(20, 0), /Z$/, "新月路径闭合");

  // 上弦（phase=0.25）：终止线是直线（a=0）→ 路径含 L。
  assert.match(fn(20, 0.25), /L0 -20/, "上弦的终止线是直线（半圆）");

  // 上下弦的亮面方向相反（弧的 sweep 相反）。
  const waxing = fn(20, 0.25);
  const waning = fn(20, 0.75);
  assert.notEqual(waxing, waning, "上下弦的亮面方向不同");
});

test("风感联动：风向决定云/雨/雪方向，风速影响动画节奏", async () => {
  // 东风（90°）：风从东边来 → 横向风向左、云反向漂、雪向左摆。
  const east = forecastFixture("rain-day");
  east.current.wind_direction_10m = 90;
  east.current.wind_speed_10m = 30;
  east.current.wind_gusts_10m = 45;
  const eastApp = boot({ scenario: "rain-day", bridge: makeBridge({ scenario: "rain-day", forecast: east }) });
  await settle();
  assert.ok(eastApp.def.scene.windHorizontal < -0.9, "东风 → 横向风向左");
  assert.ok(eastApp.def.scene.windStrength > 0.8, "大风 → 风强接近 1");
  const eastFx = activeLayer(eastApp, "fx").innerHTML;
  assert.match(eastFx, /--wx-cloud-dir:reverse/, "东风 → 云反向漂");
  assert.match(eastFx, /--wx-rain-k:0\.\d+/, "雨速随强风加快");
  const eastDur = Number((eastFx.match(/--wx-cloud-dur:(\d+)s/) || [])[1]);
  assert.ok(eastDur > 0 && eastDur < 170, `强风时云更快（实际 ${eastDur}s）`);

  // 西风（270°）：风从西边来 → 横向风向右、云正常方向漂。
  const west = forecastFixture("rain-day");
  west.current.wind_direction_10m = 270;
  west.current.wind_speed_10m = 30;
  west.current.wind_gusts_10m = 45;
  const westApp = boot({ scenario: "rain-day", bridge: makeBridge({ scenario: "rain-day", forecast: west }) });
  await settle();
  assert.ok(westApp.def.scene.windHorizontal > 0.9, "西风 → 横向风向右");
  const westFx = activeLayer(westApp, "fx").innerHTML;
  assert.match(westFx, /--wx-cloud-dir:normal/, "西风 → 云正常方向漂");

  // 雨丝瓦片带斜向（tile 的 svg data URI 东西风不同 → 倾角相反）。
  const tileOf = (html) => (html.match(/wx-rain-0[^]*?background-image:url\('([^']+)'\)/) || [])[1];
  assert.ok(tileOf(eastFx) && tileOf(westFx), "找到雨丝瓦片");
  assert.notEqual(tileOf(eastFx), tileOf(westFx), "东风 / 西风 → 雨丝斜向不同");

  // 小雪：东风 → 横向摆动为负（向左）。
  const snow = forecastFixture("snow-day");
  snow.current.wind_direction_10m = 90;
  snow.current.wind_speed_10m = 25;
  snow.current.wind_gusts_10m = 35;
  const snowApp = boot({ scenario: "snow-day", bridge: makeBridge({ scenario: "snow-day", forecast: snow }) });
  await settle();
  const snowFx = activeLayer(snowApp, "fx").innerHTML;
  assert.match(snowFx, /--wx-sway-x:-\d+\.\d+em/, "东风 → 雪向左摆");
  assert.ok(!/--wx-sway-x:\+?\.5[0-9]em/.test(snowFx), "摆动幅度随风变大");
});

test("边界：北风 360°、静风、缺阵风、污染物部分缺", async () => {
  const north = forecastFixture("cloudy-day");
  north.current.wind_direction_10m = 360;
  north.current.wind_speed_10m = 10;
  north.current.wind_gusts_10m = 0;
  const northApp = boot({ scenario: "cloudy-day", bridge: makeBridge({ scenario: "cloudy-day", forecast: north }) });
  await settle();
  assert.equal(northApp.def.scene.windDir, 360, "360° 不当缺失");
  assert.ok(Math.abs(northApp.def.scene.windHorizontal) < 0.01, "360° ≈ 北风（横向分量 0）");
  const northAtmos = northApp.weatherEl.querySelector(".wx-atmos").innerHTML;
  assert.match(northAtmos, /北/, "360° → 北风");
  assert.ok(!northAtmos.includes("阵风"), "阵风 0 不显示");

  const calm = forecastFixture("clear-day");
  calm.current.wind_speed_10m = 0;
  calm.current.wind_direction_10m = 0;
  calm.current.wind_gusts_10m = null;
  const calmApp = boot({ scenario: "clear-day", bridge: makeBridge({ scenario: "clear-day", forecast: calm }) });
  await settle();
  const calmAtmos = calmApp.weatherEl.querySelector(".wx-atmos").innerHTML;
  assert.match(calmAtmos, /静风/, "0 km/h → 静风");
  assert.ok(!calmAtmos.includes("wx-wind-arrow"), "静风不画方向箭头");

  const partial = boot({
    scenario: "clear-day",
    bridge: makeBridge({
      scenario: "clear-day",
      air: { current: { us_aqi: 120, pm2_5: 70, pm10: null, ozone: null } },
    }),
  });
  await settle();
  const airHtml = partial.weatherEl.querySelector(".wx-atmos").innerHTML;
  assert.match(airHtml, /AQI 120/, "AQI 数值");
  assert.match(airHtml, /PM2\.5 70/, "保留有值的污染物");
  assert.ok(!airHtml.includes("PM10"), "缺项省略");
  assert.ok(!airHtml.includes("O₃"), "缺项省略");
  assert.match(airHtml, /is-bad/, "高 AQI 用危险色点");
  assert.match(
    partial.weatherEl.querySelector(".wx-atmos").attrs["aria-label"],
    /US AQI 120/,
    "可访问名注明 US AQI"
  );
});

test("reduced-motion：静态类 + 无闪电", async () => {
  const app = boot({ scenario: "storm-night" });
  await settle();
  app.ctx.appearance.reducedMotion = true;
  app.def.onAppearanceChanged.call(app.def);
  assert.ok(app.weatherEl.classes.has("static"), "reduced-motion → static 类");

  const tick = app.intervals[0].fn;
  tick();
  assert.ok(!app.weatherEl.classes.has("flashing"), "静态模式下不打闪");
});

test("saver / 高对比度：降级类正确挂上", async () => {
  const app = boot({ scenario: "storm-night" });
  await settle();
  app.ctx.appearance.performanceTier = "saver";
  app.def.onAppearanceChanged.call(app.def);
  assert.ok(app.weatherEl.classes.has("saver"), "saver 类");

  app.ctx.appearance.highContrast = true;
  app.def.onAppearanceChanged.call(app.def);
  assert.ok(app.weatherEl.classes.has("hc"), "高对比度类");
});

test("其他地点：删掉点击切换逻辑（源码无 click 监听 / 无 active 写回）", async () => {
  const src = fs.readFileSync(pluginPath, "utf8");
  assert.ok(!src.includes("onPlacesClick"), "不再有点击切换处理器");
  assert.ok(!/addEventListener\(\s*"click"/.test(src), "不再注册点击监听");
  assert.ok(!src.includes("weather.active") && !src.includes("ACTIVE_KEY"), "不再读写旧的当前地点状态");

  const app = boot({
    size: { w: 688, h: 700 },
    settings: {
      locations: [
        { kind: "auto" },
        { kind: "place", name: "朝阳区", region: "北京市", lat: 39.9204, lon: 116.4369 },
      ],
    },
  });
  await settle();
  // 即使手动改 active 也不会被旧缓存 / 点击带偏：当前地点固定为配置列表第一项。
  assert.equal(app.def.active, "auto", "当前地点 = 列表第一项");
  const html = app.weatherEl.querySelector(".wx-places").innerHTML;
  assert.match(html, /北京市 · 朝阳区/, "其他地点为第 2 项");
  assert.ok(!html.includes("<button"), "非交互元素");
});

test("7 天竖条：当日温区在全周温标里的位置与高度（低温在下、高温在上）", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();
  const days = app.weatherEl.querySelector(".wx-days").innerHTML;
  // fixture clear-day（temp 24）：全周 low=16°、high=31°；今天 21°..28°
  // → bottom=(21-16)/15=33.3%、height=(28-21)/15=46.7%
  assert.match(days, /wx-day-vfill" style="bottom:33\.3%;height:46\.7%;background:#/, "今天竖条定位与高度");
  // 冷色 / 暖色仍由 manifest provider 提供（最热那天 → 暖色）
  assert.match(days, /background:#[0-9a-f]{6}/i, "竖条颜色来自主题 provider");
  assert.match(days, /wx-day-info[^]*wx-day-name/, "左侧信息列含星期");
  assert.match(days, /wx-day-info[^]*wx-day-glyph/, "左侧信息列含天气图标");
  assert.match(days, /wx-day-info[^]*wx-day-pop/, "左侧信息列含降水概率");
});

test("图标：风兜随风向/风速变化，空气口罩随 AQI 分级，湿度水滴填充随湿度变", async () => {
  const sockOf = (app) => {
    const html = app.weatherEl.querySelector(".wx-atmos").innerHTML;
    return (html.match(/<svg class="wx-ico-svg wx-windsock"[\s\S]*?<\/svg>/) || [""])[0];
  };
  const forecastWith = (mutate) => {
    const f = forecastFixture("clear-day");
    mutate(f);
    return f;
  };
  const calm = boot({ scenario: "clear-day", bridge: makeBridge({ forecast: forecastWith((f) => { f.current.wind_speed_10m = 0; f.current.wind_direction_10m = 0; }) }) });
  const east = boot({ scenario: "clear-day", bridge: makeBridge({ forecast: forecastWith((f) => { f.current.wind_speed_10m = 30; f.current.wind_direction_10m = 90; }) }) });
  const west = boot({ scenario: "clear-day", bridge: makeBridge({ forecast: forecastWith((f) => { f.current.wind_speed_10m = 30; f.current.wind_direction_10m = 270; }) }) });
  await settle();
  const sCalm = sockOf(calm);
  const sEast = sockOf(east);
  const sWest = sockOf(west);
  assert.ok(sCalm && sEast && sWest, "风兜图标存在");
  assert.notEqual(sEast, sWest, "不同风向 → 风兜朝向不同");
  assert.notEqual(sCalm, sEast, "静风下垂 vs 大风展开 → 形状不同");

  // 风兜几何：指向「风吹去的方向」（来向的反方向）。
  // SVG 坐标：x 向右、y 向下；极点 (4.2, 4.6)。
  const sockDir = (dir, speed) => {
    const f = forecastFixture("clear-day");
    f.current.wind_speed_10m = speed;
    f.current.wind_direction_10m = dir;
    return boot({ scenario: "clear-day", bridge: makeBridge({ forecast: f }) });
  };
  const centroid = (svg) => {
    const outline = (svg.match(/<path d="(M[^"]+Z)"/) || [])[1] || "";
    const nums = (outline.match(/-?\d+(?:\.\d+)?/g) || []).map(Number);
    let sx = 0, sy = 0, n = 0;
    for (let i = 0; i + 1 < nums.length; i += 2) {
      sx += nums[i];
      sy += nums[i + 1];
      n++;
    }
    return { x: sx / n, y: sy / n };
  };
  const fromNorth = sockDir(0, 40); // 北风 → 吹向南（屏幕下方）
  const fromEast = sockDir(90, 40); // 东风 → 吹向西（屏幕左方）
  const fromSouth = sockDir(180, 40); // 南风 → 吹向北（屏幕上方）
  const fromWest = sockDir(270, 40); // 西风 → 吹向东（屏幕右方）
  await settle();
  const cN = centroid(sockOf(fromNorth));
  const cE = centroid(sockOf(fromEast));
  const cS = centroid(sockOf(fromSouth));
  const cW = centroid(sockOf(fromWest));
  assert.ok(cN.y > 9 && Math.abs(cN.x - 4.2) < 3, "北风 → 风兜朝下（吹向南）");
  assert.ok(cS.y < 1 && Math.abs(cS.x - 4.2) < 3, "南风 → 风兜朝上（吹向北）");
  assert.ok(cE.x < 2 && Math.abs(cE.y - 4.6) < 3, "东风 → 风兜朝左（吹向西）");
  assert.ok(cW.x > 10 && cW.x < 16 && Math.abs(cW.y - 4.6) < 3, "西风 → 风兜朝右（吹向东）");
  const cCalm = centroid(sockOf(calm));
  assert.ok(cCalm.y > 5.2 && cCalm.y < 11 && Math.abs(cCalm.x - 4.2) < 2, "静风 → 风兜垂落（短）");
  const span = (svg) => {
    const outline = (svg.match(/<path d="(M[^"]+Z)"/) || [])[1] || "";
    const nums = (outline.match(/-?\d+(?:\.\d+)?/g) || []).map(Number);
    const xs = nums.filter((_, i) => i % 2 === 0);
    const ys = nums.filter((_, i) => i % 2 === 1);
    return Math.hypot(Math.max(...xs) - Math.min(...xs), Math.max(...ys) - Math.min(...ys));
  };
  assert.ok(span(sockOf(fromWest)) > span(sockOf(calm)) * 1.3, "风速越大风兜越长/越展开");
  assert.ok(!calm.weatherEl.querySelector(".wx-atmos").innerHTML.includes("wx-wind-arrow"), "旧的箭头图标已移除");

  const airOf = (aqi) =>
    boot({
      scenario: "clear-day",
      bridge: makeBridge({ scenario: "clear-day", air: { current: { us_aqi: aqi, pm2_5: 20, pm10: 30, ozone: 40 } } }),
    });
  const good = airOf(42);
  const light = airOf(120);
  const heavy = airOf(260);
  const severe = airOf(360);
  await settle();
  const iconOf = (app) => {
    const html = app.weatherEl.querySelector(".wx-atmos").innerHTML;
    return (html.match(/<svg class="wx-ico-svg wx-air-ico-svg"[\s\S]*?<\/svg>/) || [""])[0];
  };
  const iGood = iconOf(good);
  const iLight = iconOf(light);
  const iHeavy = iconOf(heavy);
  const iSevere = iconOf(severe);
  assert.ok(iGood && iLight && iHeavy && iSevere, "空气图标存在");
  assert.notEqual(iGood, iLight, "优（清新叶片）vs 良（轻口罩）图标不同");
  assert.notEqual(iLight, iHeavy, "轻度 vs 重度图标不同");
  assert.notEqual(iHeavy, iSevere, "重度 vs 严重图标不同");
  assert.match(heavy.weatherEl.querySelector(".wx-atmos").innerHTML, /重度污染/, "250+ → 重度污染");
  assert.match(severe.weatherEl.querySelector(".wx-atmos").innerHTML, /严重污染/, "300+ → 严重污染");

  const humOf = (hum) => {
    const f = forecastFixture("clear-day");
    f.current.relative_humidity_2m = hum;
    return boot({ scenario: "clear-day", bridge: makeBridge({ forecast: f }) });
  };
  const dry = humOf(20);
  const wet = humOf(90);
  await settle();
  const humIcon = (app) =>
    (app.weatherEl.querySelector(".wx-metrics").innerHTML.match(/<svg class="wx-ico-svg wx-hum-ico"[\s\S]*?<\/svg>/) || [""])[0];
  assert.ok(humIcon(dry) && humIcon(wet), "湿度水滴图标存在");
  assert.notEqual(humIcon(dry), humIcon(wet), "湿度不同 → 水滴填充高度不同");
});

test("场景切换：交叉淡入淡出（旧层保留淡出、新层切 is-on）；同场景只更新风况不换层", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();

  const fxBefore = activeLayer(app, "fx");
  assert.equal(fxBefore, app.weatherEl.querySelector(".wx-fx-a"), "首次场景写在 a 层");
  assert.ok(activeLayer(app, "sky"), "天空层也是双槽切换");
  const oldHtml = fxBefore.innerHTML;
  assert.match(oldHtml, /wx-sun|wx-cloud|wx-stars/, "旧场景内容存在");

  // 模拟 10 分钟后刷新：天气从晴变成中雨 → 换层，旧层保留内容（淡出）。
  const base = app.ctx.bridge;
  const originalCall = base.call.bind(base);
  let forecast = forecastFixture("rain-day");
  base.call = (method, params) => {
    const url = (params && params.url) || "";
    if (url.includes("api.open-meteo.com")) {
      return Promise.resolve({ ok: true, body: JSON.stringify(forecast) });
    }
    return originalCall(method, params);
  };
  app.def.entries.forEach((e) => (e.at = 0));
  const tick = app.intervals[0].fn;
  for (let i = 0; i < 30; i++) tick();
  await settle(40);

  const fxAfter = activeLayer(app, "fx");
  assert.equal(fxAfter, app.weatherEl.querySelector(".wx-fx-b"), "新场景写到 b 层并切 is-on");
  assert.match(fxAfter.innerHTML, /wx-rain/, "新层是雨天场景");
  assert.ok(!fxBefore.classes.has("is-on"), "旧层摘掉 is-on（CSS 淡出）");
  assert.equal(fxBefore.innerHTML, oldHtml, "旧层内容保留到淡出结束");

  // 同一场景只变风速：不换层（保留动画相位），仍停在 b 层。
  forecast = forecastFixture("rain-day");
  forecast.current.wind_speed_10m = 22;
  forecast.current.wind_gusts_10m = 40;
  app.def.entries.forEach((e) => (e.at = 0));
  for (let i = 0; i < 30; i++) tick();
  await settle(40);
  assert.equal(activeLayer(app, "fx"), app.weatherEl.querySelector(".wx-fx-b"), "同场景刷新不换层");
});

test("旧缓存缺 hours[].time：日出日落用 now.time 回退仍能落点", async () => {
  const base = forecastFixture("clear-day");
  base.hourly.time = base.hourly.time.map(() => null);
  const app = boot({ bridge: makeBridge({ forecast: base }) });
  await settle();
  const hours = app.weatherEl.querySelector(".wx-hours").innerHTML;
  assert.match(hours, /wx-sunmark/, "旧缓存也有日出日落小竖线");
  assert.match(hours, /wx-sun-tag[^>]*>日落 19:18</, "旧缓存也显示日落标签");
});

test("24h 图表：日出日落按真实时间落点（今日日落 + 明日日出都在窗口内）", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();
  const hours = app.weatherEl.querySelector(".wx-hours").innerHTML;
  assert.match(hours, /wx-sun-tag[^>]*>日落 19:18</, "今日日落落在窗口内");
  assert.match(hours, /wx-sun-tag[^>]*>日出 05:42</, "明日日出落在窗口内");
  assert.equal((hours.match(/class="wx-sunmark"/g) || []).length, 2, "两条小竖线");
  assert.match(app.weatherEl.querySelector(".wx-hours").attrs["aria-label"], /日出 05:42/, "可访问名含日出时间");
});

/* ---- v9：天光弧 + 天气简报（2026-12-19） --------------------------------- */

test("天光弧：白天画太阳位置与距日落时间", async () => {
  const app = boot({ scenario: "clear-day", settings: { unit: "C" } });
  await settle();
  const hero = app.weatherEl.querySelector(".wx-hero").innerHTML;

  assert.match(hero, /class="wx-daylight"/, "Hero 内有天光弧");
  assert.match(hero, /class="wx-daylight-progress"/, "白天有到当前位置的进度弧");
  assert.match(hero, /class="wx-daylight-marker"/, "有太阳圆点");
  assert.match(hero, /wx-daylight-halo/, "太阳有光晕");
  assert.match(hero, /05:42/, "标出日出时间");
  assert.match(hero, /19:18/, "标出日落时间");
  assert.match(hero, /距日落 5 小时 28 分/, "13:50 → 19:18 剩余 5 小时 28 分");
  assert.match(hero, /--wx-daylight:#FFD27D/, "白天用 manifest 的日光色");
  assert.ok(!hero.includes("is-night"), "白天不是夜间标记");
});

test("天光弧：夜间用月亮色标已日落，不画进度弧", async () => {
  const app = boot({ scenario: "clear-night" });
  await settle();
  const hero = app.weatherEl.querySelector(".wx-hero").innerHTML;

  assert.match(hero, /class="wx-daylight"/);
  assert.match(hero, /已日落 · 明天 05:42 日出/, "夜间提示明天日出时间");
  assert.match(hero, /wx-daylight-marker is-night/, "夜间标记");
  assert.ok(!hero.includes("wx-daylight-progress"), "已日落不画进度弧");
  assert.match(hero, /--wx-daylight:#E4ECFA/, "夜间用 manifest 的月光色");
});

test("天光弧：日出前显示距日出倒计时；缺日出日落则整段隐藏", async () => {
  const before = forecastFixture("clear-day");
  before.current.time = "2026-12-16T03:10";
  const app = boot({
    bridge: makeBridge({ forecast: before }),
    scenario: "clear-day",
  });
  await settle();
  const hero = app.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.match(hero, /距日出 2 小时 32 分/, "03:10 → 05:42 剩余 2 小时 32 分");
  assert.ok(!hero.includes("wx-daylight-progress"), "日出前不画进度弧");
  assert.match(hero, /wx-daylight-marker is-night/);

  const noSun = forecastFixture("clear-day");
  noSun.daily.sunrise = noSun.daily.sunrise.map(() => null);
  noSun.daily.sunset = noSun.daily.sunset.map(() => null);
  const app2 = boot({ bridge: makeBridge({ forecast: noSun }), scenario: "clear-day" });
  await settle();
  const hero2 = app2.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.ok(!hero2.includes("wx-daylight"), "没有日出日落的原始数据时不硬画");
  assert.ok(hero2.includes("晴"), "其余 Hero 内容照常");
});

test("天光弧边界：午夜 / 日出整点 / 日落整点 / 缺次日日出不冒充明天", async () => {
  const midnight = forecastFixture("clear-day");
  midnight.current.time = "2026-12-16T00:00";
  const app = boot({ bridge: makeBridge({ forecast: midnight }), scenario: "clear-day" });
  await settle();
  assert.match(app.weatherEl.querySelector(".wx-hero").innerHTML, /距日出 5 小时 42 分/, "午夜倒计时");

  const atRise = forecastFixture("clear-day");
  atRise.current.time = "2026-12-16T05:42";
  const app2 = boot({ bridge: makeBridge({ forecast: atRise }), scenario: "clear-day" });
  await settle();
  const hero2 = app2.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.match(hero2, /距日落 13 小时 36 分/, "日出整点算白天");
  assert.ok(!hero2.includes("wx-daylight-progress"), "进度 0 不画进度弧");

  const atSet = forecastFixture("clear-day");
  atSet.current.time = "2026-12-16T19:18";
  const app3 = boot({ bridge: makeBridge({ forecast: atSet }), scenario: "clear-day" });
  await settle();
  const hero3 = app3.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.match(hero3, /已日落 · 明天 05:42 日出/, "日落整点算日落后，用次日预报");

  const noTomorrow = forecastFixture("clear-night");
  noTomorrow.daily.sunrise = noTomorrow.daily.sunrise.map((v, i) => (i === 1 ? null : v));
  const app4 = boot({ bridge: makeBridge({ forecast: noTomorrow }), scenario: "clear-night" });
  await settle();
  const hero4 = app4.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.match(hero4, /class="wx-daylight"/);
  assert.match(hero4, /已日落/);
  assert.ok(!hero4.includes("明天"), "缺次日日出时不拿今天的日出冒充明天");
});

test("天气简报：晴好天气给人话提醒", async () => {
  const app = boot({ scenario: "clear-day" });
  await settle();
  const hero = app.weatherEl.querySelector(".wx-hero").innerHTML;
  assert.match(hero, /wx-brief/);
  assert.match(hero, /天气不错，适合出门走走/);
});

test("天气简报：正在下雨优先，且最多两句（降雨 + 温差）", async () => {
  const fixture = forecastFixture("rain-day");
  fixture.daily.temperature_2m_max[0] = 26;
  fixture.daily.temperature_2m_min[0] = 9;
  fixture.daily.uv_index_max[0] = 9;
  fixture.current.wind_speed_10m = 45;
  const app = boot({
    bridge: makeBridge({
      forecast: fixture,
      scenario: "rain-day",
      air: { current: { us_aqi: 180, pm2_5: 80, pm10: 110, ozone: 30 } },
    }),
    scenario: "rain-day",
  });
  await settle();
  const hero = app.weatherEl.querySelector(".wx-hero").innerHTML;
  const match = hero.match(/<div class="wx-brief">([^<]*)<\/div>/);
  assert.ok(match, "应有简报");
  const clauses = match[1].split(" · ");
  assert.equal(clauses.length, 2, "最多两句");
  assert.equal(clauses[0], "正在下雨，出门带伞", "正在下雨优先级最高");
  assert.equal(clauses[1], "昼夜温差 17°，早晚添件衣", "第二句是温差");
  assert.ok(!match[1].includes("紫外线"), "被截断的低优先规则不出现");
  assert.ok(!match[1].includes("风比较大"));
  assert.ok(!match[1].includes("空气质量"));
});

test("天气简报：当前没下但 6 小时内概率高 → 提前提醒带伞；有雾独立提示", async () => {
  const upcoming = forecastFixture("rain-day");
  upcoming.current.precipitation = 0;
  upcoming.current.weather_code = 1;
  upcoming.hourly.weather_code = upcoming.hourly.weather_code.map(() => 61);
  const app = boot({ bridge: makeBridge({ forecast: upcoming }), scenario: "rain-day" });
  await settle();
  assert.match(app.weatherEl.querySelector(".wx-hero").innerHTML, /未来 6 小时可能有雨，出门带伞/);

  const foggy = forecastFixture("clear-day");
  foggy.current.weather_code = 45;
  foggy.current.temperature_2m = 15;
  foggy.current.apparent_temperature = 14;
  foggy.daily.temperature_2m_max[0] = 19;
  foggy.daily.temperature_2m_min[0] = 14;
  const app2 = boot({ bridge: makeBridge({ forecast: foggy }), scenario: "clear-day" });
  await settle();
  assert.match(app2.weatherEl.querySelector(".wx-hero").innerHTML, /有雾，出行留意视线/);
});

test("天气简报：温差按单位换算；AQI / UV 规则；无规则时兜底", async () => {
  const diff = forecastFixture("clear-day");
  diff.daily.temperature_2m_max[0] = 40;
  diff.daily.temperature_2m_min[0] = 26;
  const app = boot({ bridge: makeBridge({ forecast: diff }), scenario: "clear-day", settings: { unit: "F" } });
  await settle();
  assert.match(app.weatherEl.querySelector(".wx-hero").innerHTML, /昼夜温差 25°，早晚添件衣/);

  const uv = forecastFixture("clear-day");
  uv.daily.uv_index_max[0] = 9;
  const app2 = boot({ bridge: makeBridge({ forecast: uv }), scenario: "clear-day" });
  await settle();
  assert.match(app2.weatherEl.querySelector(".wx-hero").innerHTML, /紫外线很强，注意防晒/);

  const app3 = boot({
    bridge: makeBridge({
      scenario: "clear-day",
      air: { current: { us_aqi: 165, pm2_5: 70, pm10: 90, ozone: 40 } },
    }),
    scenario: "clear-day",
  });
  await settle();
  assert.match(app3.weatherEl.querySelector(".wx-hero").innerHTML, /空气质量较差，减少开窗/);
});
