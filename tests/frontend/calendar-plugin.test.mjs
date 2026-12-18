// 月历插件 v2（plugins/calendar）的渲染 / 日期边界回归测试：假 DOM + 可拨动的假时钟。
//
// 覆盖：固定 42 格整月网格 / 相邻月灰格 / 今日标记与 aria-current / 周起始日 /
// 闰年与月末 / 跨天与跨月刷新 / 同一天不重排 / 主题调色板注入 / 可见性恢复 / dispose。
//
// 跑法：node --test tests/frontend/calendar-plugin.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const pluginPath = path.join(repoRoot, "plugins", "calendar", "index.js");
const manifest = JSON.parse(fs.readFileSync(path.join(repoRoot, "plugins", "calendar", "manifest.json"), "utf8"));

/* ---- 假 DOM -------------------------------------------------------------- */

function fakeEl(name) {
  const el = {
    name,
    innerHTML: "",
    textContent: "",
    attrs: {},
    vars: {},
    classes: new Set(),
    children: new Map(),
    style: {
      setProperty: (key, value) => {
        el.vars[key] = value;
      },
      removeProperty: (key) => {
        delete el.vars[key];
      },
    },
    classList: {
      add: (...names) => names.forEach((n) => el.classes.add(n)),
      remove: (...names) => names.forEach((n) => el.classes.delete(n)),
      toggle: (name, on) => {
        if (on === undefined) {
          if (el.classes.has(name)) el.classes.delete(name);
          else el.classes.add(name);
        } else if (on) el.classes.add(name);
        else el.classes.delete(name);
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
    querySelector(selector) {
      if (!el.children.has(selector)) el.children.set(selector, fakeEl(selector));
      return el.children.get(selector);
    },
    querySelectorAll: () => [],
  };
  return el;
}

function makeRoot() {
  const root = fakeEl("root");
  const named = {};
  for (const selector of [
    ".calendar",
    ".cal-sheet",
    ".cal-hero-num",
    ".cal-hero-month",
    ".cal-hero-week",
    ".cal-hero-year",
    ".cal-week",
    ".cal-grid",
  ]) {
    named[selector] = fakeEl(selector);
  }
  root.querySelector = (selector) => {
    if (selector in named) return named[selector];
    return fakeEl(selector);
  };
  return { root, named };
}

/* ---- 装配 --------------------------------------------------------------- */

function boot({ settings, appearance, now } = {}) {
  const dom = makeRoot();
  let nowMs = (now || new Date(2026, 11, 18, 10, 0, 0)).getTime(); // 默认 2026-12-18 周五
  const RealDate = Date;
  class FakeDate extends RealDate {
    constructor(...args) {
      if (args.length === 0) super(nowMs);
      else super(...args);
    }
    static now() {
      return nowMs;
    }
  }

  let definition = null;
  const sandbox = {
    ScreenMate: {
      register: (def) => {
        definition = def;
      },
    },
    Date: FakeDate,
    setTimeout: (fn) => 1,
    clearTimeout: () => {},
    console: { log() {}, error() {} },
  };
  vm.runInNewContext(fs.readFileSync(pluginPath, "utf8"), sandbox, { filename: "calendar-index.js" });

  const intervals = [];
  const cleared = [];
  const ctx = {
    root: dom.root,
    settings: Object.assign({ weekStart: "日" }, settings),
    size: { w: 620, h: 340 },
    plugin: { id: "calendar", name: "月历", version: "2.0.0" },
    theme: { providers: manifest.theme.providers },
    appearance: Object.assign(
      { performanceTier: "balanced", reducedMotion: false, highContrast: false, colorScheme: "dark" },
      appearance
    ),
    bridge: { call: () => Promise.resolve() },
    storage: { get: () => Promise.resolve(null), set: () => Promise.resolve(true), remove: () => Promise.resolve() },
    setInterval: (fn, ms) => {
      intervals.push({ fn, ms });
      return intervals.length;
    },
    clearInterval: (handle) => {
      cleared.push(handle);
    },
    light: { set() {}, clear() {} },
  };

  definition.init(ctx);
  definition.start();

  function setNow(...args) {
    nowMs = new RealDate(...args).getTime();
  }
  function tick() {
    intervals[0].fn();
  }

  return {
    def: definition,
    ctx,
    named: dom.named,
    calendar: dom.named[".calendar"],
    grid: dom.named[".cal-grid"],
    week: dom.named[".cal-week"],
    intervals,
    cleared,
    setNow,
    tick,
  };
}

function cellsHtml(app) {
  return app.grid.innerHTML;
}

function countMatches(text, re) {
  return (text.match(re) || []).length;
}

function todayMarkup(html) {
  const m = html.match(/<span class="cal-cell[^"]*is-today[^"]*"[^>]*>.*?<\/span><\/span>/);
  return m ? m[0] : "";
}

/* ---- 用例 --------------------------------------------------------------- */

test("2026-12 月：5 行 35 格 / 相邻月灰格 / 今日标记与 aria-current", () => {
  const app = boot();
  const html = cellsHtml(app);

  assert.equal(countMatches(html, /class="cal-cell/g), 35, "12 月只需 5 行（35 格），不渲染多余的第 6 行");
  assert.equal(countMatches(html, /is-today/g), 1, "只有一个今日");
  assert.equal(countMatches(html, /aria-current="date"/g), 1, "今日带 aria-current=date");
  assert.equal(countMatches(html, /is-out/g), 4, "前后相邻月补位 4 格（11/29、11/30 + 次年 1/1、1/2）");

  assert.equal(app.named[".cal-hero-num"].textContent, "18");
  assert.equal(app.named[".cal-hero-month"].textContent, "12月");
  assert.equal(app.named[".cal-hero-week"].textContent, "星期五");
  assert.equal(app.named[".cal-hero-year"].textContent, "2026年");
  assert.equal(app.week.innerHTML, "<span>日</span><span>一</span><span>二</span><span>三</span><span>四</span><span>五</span><span>六</span>");
  assert.equal(app.grid.attrs["aria-label"], "2026年12月");
  assert.match(app.calendar.attrs["aria-label"], /2026年12月18日 星期五/);

  const today = todayMarkup(html);
  assert.match(today, /<span class="cal-num">18<\/span>/, "今日格是 18");
  assert.match(html, /aria-label="11月29日"/, "首格是上月末（周日开始，12/1 周二）");
  assert.match(html, /aria-label="1月2日"/, "末格是次月 1/2（补满第 5 行）");

  // 11/29 与 11/30 是相邻月灰格
  assert.match(html, /class="cal-cell is-out"[^>]*aria-label="11月29日"/);
  assert.match(html, /class="cal-cell is-out"[^>]*aria-label="11月30日"/);
  // 今日不是灰格
  assert.ok(!today.includes("is-out"), "今日格不能同时是相邻月灰格");
});

test("周起始日设置：改成周一开始后表头与偏移一起变", () => {
  const app = boot({ settings: { weekStart: "一" } });
  const html = cellsHtml(app);
  assert.equal(app.week.innerHTML, "<span>一</span><span>二</span><span>三</span><span>四</span><span>五</span><span>六</span><span>日</span>");
  assert.match(html, /aria-label="11月30日"/, "周一开始时首格是 11/30 周一");
  assert.match(html, /class="cal-cell is-out"[^>]*aria-label="11月30日"/);
  assert.equal(countMatches(html, /is-today/g), 1, "今日仍是 18 日");

  app.def.onSettingsChanged({ weekStart: "日" });
  assert.match(cellsHtml(app), /aria-label="11月29日"/, "改回周日后重新渲染");
});

test("月初 / 月末 / 闰年：日期计算用本地日历，不越界", () => {
  // 2026-03-01 周日：3 月 1 日正好在首格
  const march = boot({ now: new Date(2026, 2, 1, 8, 0, 0) });
  const marHtml = cellsHtml(march);
  // 3/1/2026 是周日：周日起始时偏移 0 → 首格就是 3/1。
  assert.match(marHtml, /class="cal-cell is-today"[^>]*aria-label="3月1日"/, "3/1 是今日");
  assert.ok(!marHtml.includes('aria-label="2月28日"'), "首格就是 3/1，没有上月补位");
  assert.equal(countMatches(marHtml, /class="cal-cell/g), 35, "31 天 = 5 行 35 格");
  assert.equal(countMatches(marHtml, /is-out/g), 4, "补 4 个次月灰格");
  assert.match(marHtml, /aria-label="4月4日"/, "末格 4/4");

  // 2028-02-29 闰年
  const leap = boot({ now: new Date(2028, 1, 29, 9, 0, 0) });
  const leapHtml = cellsHtml(leap);
  assert.match(todayMarkup(leapHtml), /29/, "闰年 2 月 29 日是今日");
  assert.match(leapHtml, /aria-label="2月29日"/);
  assert.equal(leap.named[".cal-hero-num"].textContent, "29");

  // 2026 非闰年 2 月没有 29 日
  const plain = boot({ now: new Date(2026, 1, 28, 9, 0, 0) });
  const plainHtml = cellsHtml(plain);
  assert.ok(!plainHtml.includes('aria-label="2月29日"'), "非闰年 2 月不出现 2/29");
  assert.match(plainHtml, /class="cal-cell is-today"[^>]*aria-label="2月28日"/);
  assert.equal(countMatches(plainHtml, /class="cal-cell/g), 35, "2 月至少 5 行保持版面饱满");
});

test("需要 6 周的月份：2026-08 渲染 42 格", () => {
  const app = boot({ now: new Date(2026, 7, 5, 9, 0, 0) });
  const html = cellsHtml(app);
  assert.equal(countMatches(html, /class="cal-cell/g), 42, "8/1 是周六 → 6+31 天需要 6 行");
  assert.match(html, /aria-label="7月26日"/, "首格 7/26（周日起始）");
  assert.match(html, /aria-label="9月5日"/, "末格 9/5");
  assert.equal(countMatches(html, /is-today/g), 1);
});

test("跨天刷新：30 秒定时器只在日期变化时重排；同一天不重排", () => {
  const app = boot();
  assert.equal(app.intervals[0].ms, 30000, "30 秒检查一次");
  app.grid.innerHTML = "SENTINEL";
  app.tick();
  assert.equal(app.grid.innerHTML, "SENTINEL", "同一天不重排网格");

  // 23:59:50 → 次日 00:00:20
  const rollover = boot({ now: new Date(2026, 11, 18, 23, 59, 50) });
  rollover.setNow(2026, 11, 19, 0, 0, 20);
  rollover.tick();
  assert.equal(rollover.named[".cal-hero-num"].textContent, "19", "今日数字更新为 19");
  assert.equal(rollover.named[".cal-hero-week"].textContent, "星期六", "星期同步更新");
  assert.equal(countMatches(cellsHtml(rollover), /is-today/g), 1);
  assert.match(todayMarkup(cellsHtml(rollover)), />19</, "今日格移到 19");
  assert.match(rollover.calendar.attrs["aria-label"], /12月19日 星期六/);
});

test("跨月 / 跨年刷新：月份标题与网格一起翻页", () => {
  const app = boot({ now: new Date(2026, 11, 31, 23, 59, 30) });
  app.setNow(2027, 0, 1, 0, 0, 5);
  app.tick();

  assert.equal(app.named[".cal-hero-month"].textContent, "1月");
  assert.equal(app.named[".cal-hero-year"].textContent, "2027年");
  assert.equal(app.named[".cal-hero-num"].textContent, "1");
  assert.equal(app.named[".cal-hero-week"].textContent, "星期五");
  assert.equal(app.grid.attrs["aria-label"], "2027年1月");
  assert.match(todayMarkup(cellsHtml(app)), />1</);
  assert.match(cellsHtml(app), /aria-label="12月27日"/, "新月份网格前补位是 2026 年 12 月末");
});

test("可见性恢复立即检查日期；高对比度类切换", () => {
  const app = boot();
  app.setNow(2026, 11, 20, 9, 0, 0);
  app.def.onVisibilityChanged(true);
  assert.equal(app.named[".cal-hero-num"].textContent, "20", "恢复可见立即刷新到新日期");

  app.def.onAppearanceChanged({
    performanceTier: "balanced",
    reducedMotion: false,
    highContrast: true,
    colorScheme: "dark",
  });
  assert.ok(app.calendar.classes.has("is-hc"));
});

test("主题调色板来自 manifest theme.providers（注入 CSS 变量）", () => {
  const app = boot();
  const providers = manifest.theme.providers;
  assert.equal(app.calendar.vars["--cal-paper"], providers.paper.accent);
  assert.equal(app.calendar.vars["--cal-ink"], providers.ink.accent);
  assert.equal(app.calendar.vars["--cal-accent"], providers.accent.accent);
  assert.equal(app.calendar.vars["--cal-on-accent"], providers["on-accent"].accent);
  assert.equal(app.calendar.vars["--cal-metal"], providers.metal.accent);

  app.ctx.theme = null;
  app.def.onAppearanceChanged(app.ctx.appearance);
  assert.equal(app.calendar.vars["--cal-paper"], undefined, "缺 theme 时回落 CSS token");
});

test("dispose 清理托管定时器", () => {
  const app = boot();
  app.def.dispose();
  assert.deepEqual(app.cleared, [1]);
});
