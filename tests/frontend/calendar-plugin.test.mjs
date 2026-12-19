// 月历插件 v2（plugins/calendar）的渲染 / 日期边界回归测试：假 DOM + 可拨动的假时钟。
//
// 覆盖：整月网格 / 相邻月灰格 / 今日标记与 aria-current / 周起始日 / 闰年与月末 /
// 跨天与跨月刷新 / 同一天不重排 / 主题调色板注入 / 可见性恢复 / dispose /
// 节日与公休日（2025–2027 官方安排 + 未收录年份回退）/ 农历显示与独立开关。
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
    ".cal-hero-note",
    ".cal-hero-lunar",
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

/// 截取指定 aria-label 前缀所在的整个 cal-cell 片段（按下一个 cal-cell 起点切，避免嵌套 span 影响）。
function cellMarkup(html, label) {
  const idx = html.indexOf(`aria-label="${label}`);
  if (idx < 0) return "";
  const start = html.lastIndexOf('<span class="cal-cell', idx);
  const end = html.indexOf('<span class="cal-cell', idx);
  return html.slice(start, end < 0 ? html.length : end);
}

function todayMarkup(html) {
  const idx = html.indexOf('aria-current="date"');
  if (idx < 0) return "";
  const start = html.lastIndexOf('<span class="cal-cell', idx);
  const end = html.indexOf('<span class="cal-cell', idx);
  return html.slice(start, end < 0 ? html.length : end);
}

const HAS_LUNAR_TEXT = /<span class="cal-lunar">[^<]+<\/span>/;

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
  assert.equal(app.named[".cal-hero-note"].textContent, "");
  assert.equal(app.named[".cal-hero-lunar"].textContent, "冬月初十");
  assert.equal(app.named[".cal-hero-year"].textContent, "2026年");
  assert.equal(app.week.innerHTML, "<span>日</span><span>一</span><span>二</span><span>三</span><span>四</span><span>五</span><span>六</span>");
  assert.equal(app.grid.attrs["aria-label"], "2026年12月");
  assert.match(app.calendar.attrs["aria-label"], /2026年12月18日 星期五/);

  const today = todayMarkup(html);
  assert.match(today, /<span class="cal-num">18<\/span>/, "今日格是 18");
  assert.match(today, /<span class="cal-lunar">初十<\/span>/, "今日格同时显示农历");
  assert.match(html, /aria-label="11月29日 /, "首格是上月末（周日开始，12/1 周二）");
  assert.match(html, /aria-label="1月2日 /, "末格是次月 1/2（补满第 5 行）");

  // 11/29 与 11/30 是相邻月灰格
  assert.match(html, /class="cal-cell[^"]*is-out[^"]*"[^>]*aria-label="11月29日 /);
  assert.match(html, /class="cal-cell[^"]*is-out[^"]*"[^>]*aria-label="11月30日 /);
  // 今日不是灰格
  assert.ok(!today.includes("is-out"), "今日格不能同时是相邻月灰格");
});

test("周起始日设置：改成周一开始后表头与偏移一起变", () => {
  const app = boot({ settings: { weekStart: "一" } });
  const html = cellsHtml(app);
  assert.equal(app.week.innerHTML, "<span>一</span><span>二</span><span>三</span><span>四</span><span>五</span><span>六</span><span>日</span>");
  assert.match(html, /aria-label="11月30日 /, "周一开始时首格是 11/30 周一");
  assert.match(html, /class="cal-cell[^"]*is-out[^"]*"[^>]*aria-label="11月30日 /);
  assert.equal(countMatches(html, /is-today/g), 1, "今日仍是 18 日");

  app.def.onSettingsChanged({ weekStart: "日" });
  assert.match(cellsHtml(app), /aria-label="11月29日 /, "改回周日后重新渲染");
});

test("月初 / 月末 / 闰年：日期计算用本地日历，不越界", () => {
  // 2026-03-01 周日：3 月 1 日正好在首格
  const march = boot({ now: new Date(2026, 2, 1, 8, 0, 0) });
  const marHtml = cellsHtml(march);
  // 3/1/2026 是周日：周日起始时偏移 0 → 首格就是 3/1。
  assert.match(marHtml, /class="[^"]*cal-cell[^"]*is-today[^"]*"[^>]*aria-label="3月1日 /, "3/1 是今日");
  assert.ok(!marHtml.includes('aria-label="2月28日'), "首格就是 3/1，没有上月补位");
  assert.equal(countMatches(marHtml, /class="cal-cell/g), 35, "31 天 = 5 行 35 格");
  assert.equal(countMatches(marHtml, /is-out/g), 4, "补 4 个次月灰格");
  assert.match(marHtml, /aria-label="4月4日 /, "末格 4/4");

  // 2028-02-29 闰年
  const leap = boot({ now: new Date(2028, 1, 29, 9, 0, 0) });
  const leapHtml = cellsHtml(leap);
  assert.match(todayMarkup(leapHtml), /29/, "闰年 2 月 29 日是今日");
  assert.match(leapHtml, /aria-label="2月29日 /);
  assert.equal(leap.named[".cal-hero-num"].textContent, "29");

  // 2026 非闰年 2 月没有 29 日
  const plain = boot({ now: new Date(2026, 1, 28, 9, 0, 0) });
  const plainHtml = cellsHtml(plain);
  assert.ok(!plainHtml.includes('aria-label="2月29日'), "非闰年 2 月不出现 2/29");
  assert.match(plainHtml, /class="[^"]*cal-cell[^"]*is-today[^"]*"[^>]*aria-label="2月28日 /);
  assert.equal(countMatches(plainHtml, /class="cal-cell/g), 35, "2 月至少 5 行保持版面饱满");
});

test("需要 6 周的月份：2026-08 渲染 42 格", () => {
  const app = boot({ now: new Date(2026, 7, 5, 9, 0, 0) });
  const html = cellsHtml(app);
  assert.equal(countMatches(html, /class="cal-cell/g), 42, "8/1 是周六 → 6+31 天需要 6 行");
  assert.match(html, /aria-label="7月26日 /, "首格 7/26（周日起始）");
  assert.match(html, /aria-label="9月5日 /, "末格 9/5");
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
  assert.match(cellsHtml(app), /aria-label="12月27日 /, "新月份网格前补位是 2026 年 12 月末");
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

test("节日与公休日：2026-02 春节假期 / 除夕 / 调休上班日（节日与休 / 班同时显示）", () => {
  const app = boot({ now: new Date(2026, 1, 17, 9, 0, 0) }); // 2026-02-17 春节（周二）
  const html = cellsHtml(app);

  const chunjie = cellMarkup(html, "2月17日");
  assert.match(chunjie, /class="[^"]*is-festival[^"]*is-rest[^"]*"/);
  assert.match(chunjie, /title="春节 · 休 农历正月初一"/);
  assert.match(chunjie, /aria-label="2月17日 春节 · 休 农历正月初一"/);
  assert.match(chunjie, /<span class="cal-fest">春节<\/span><span class="cal-state is-rest">休<\/span>/, "节日与休一起显示");
  assert.match(chunjie, /<span class="cal-lunar">正月<\/span>/, "双开时节日当天仍显示农历");

  const chuxi = cellMarkup(html, "2月16日");
  assert.match(chuxi, /class="[^"]*is-festival[^"]*is-rest[^"]*"/);
  assert.match(chuxi, /title="除夕 · 休 农历/);
  assert.match(chuxi, /aria-label="2月16日 除夕 · 休 农历/);
  assert.match(chuxi, HAS_LUNAR_TEXT, "除夕当天也显示农历日");

  const valentine = cellMarkup(html, "2月14日");
  assert.match(valentine, /class="[^"]*is-festival[^"]*is-work[^"]*"/, "2/14 调休上班（也是情人节）");
  assert.match(valentine, /title="情人节 · 班 农历/);
  assert.match(valentine, /<span class="cal-fest">情人<\/span><span class="cal-state is-work">班<\/span>/);
  assert.match(valentine, HAS_LUNAR_TEXT, "调休上班日也显示农历");

  const workday = cellMarkup(html, "2月28日");
  assert.match(workday, /class="[^"]*is-work[^"]*"/, "2/28 调休上班");
  assert.match(workday, /title="班 农历/);
  assert.match(workday, /<span class="cal-state is-work">班<\/span>/);
  assert.match(workday, HAS_LUNAR_TEXT, "普通调休上班日也显示农历");

  const restday = cellMarkup(html, "2月15日");
  assert.match(restday, /class="[^"]*is-rest[^"]*has-event[^"]*has-tag[^"]*"/, "假期里的普通日子标休");
  assert.match(restday, /title="休 农历/);
  assert.match(restday, /<span class="cal-state is-rest">休<\/span>/);
  assert.match(restday, HAS_LUNAR_TEXT, "放假日也显示农历");

  assert.equal(app.named[".cal-hero-note"].textContent, "春节 · 休", "今日大号日期下方显示节日 / 假期");
  assert.equal(app.named[".cal-hero-lunar"].textContent, "正月初一", "今日大号日期下方同时显示完整农历");
  assert.match(app.calendar.attrs["aria-label"], /2026年2月17日 星期二 春节 · 休 正月初一/);
  assert.ok(!app.calendar.classes.has("is-plain"), "默认显示节日");
});

test("节日与公休日：公历 / 农历 / 清明 / 闰月；2027 短腊月除夕与调休", () => {
  const sep = boot({ now: new Date(2026, 8, 25, 9, 0, 0) }); // 2026-09-25 中秋（周五）
  const sepCell = cellMarkup(cellsHtml(sep), "9月25日");
  assert.match(sepCell, /title="中秋节 · 休 农历八月十五"/);
  assert.match(sepCell, /aria-label="9月25日 中秋节 · 休 农历八月十五"/);
  assert.match(sepCell, /<span class="cal-lunar">十五<\/span>/, "中秋也显示农历十五");
  assert.equal(sep.named[".cal-hero-note"].textContent, "中秋节 · 休");
  assert.equal(sep.named[".cal-hero-lunar"].textContent, "八月十五");

  const duanwu = boot({ now: new Date(2026, 5, 19, 9, 0, 0) }); // 2026-06-19 端午节（周五）
  const duanwuCell = cellMarkup(cellsHtml(duanwu), "6月19日");
  assert.match(duanwuCell, /title="端午节 · 休 农历五月初五"/);
  assert.match(duanwuCell, /<span class="cal-fest">端午<\/span><span class="cal-state is-rest">休<\/span>/);
  assert.match(duanwuCell, /<span class="cal-lunar">初五<\/span>/, "端午当天也显示农历初五");
  assert.equal(duanwu.named[".cal-hero-lunar"].textContent, "五月初五");

  const qingming = boot({ now: new Date(2026, 3, 5, 9, 0, 0) }); // 2026-04-05 清明节（周六）
  assert.match(cellMarkup(cellsHtml(qingming), "4月5日"), /class="[^"]*is-festival[^"]*is-rest[^"]*"/);
  assert.match(cellMarkup(cellsHtml(qingming), "4月5日"), /title="清明节 · 休 农历/);
  assert.match(cellMarkup(cellsHtml(qingming), "4月6日"), /class="[^"]*is-rest[^"]*has-event[^"]*"/, "清明假期最后一天仍是休");

  const labor = boot({ now: new Date(2026, 4, 1, 9, 0, 0) });
  assert.match(cellMarkup(cellsHtml(labor), "5月1日"), /aria-label="5月1日 劳动节 · 休 农历/);
  assert.match(cellMarkup(cellsHtml(labor), "5月9日"), /class="[^"]*is-work[^"]*"/, "劳动节后的调休上班日");

  // 2025-07-25 是农历闰六月初一：闰月不当作六月节日，但农历显示闰六月
  const leapMonth = boot({ now: new Date(2025, 6, 25, 9, 0, 0) });
  const leapCell = cellMarkup(cellsHtml(leapMonth), "7月25日");
  assert.ok(leapCell, "7/25 在当月网格里");
  assert.ok(!/is-festival|has-event/.test(leapCell), "闰六月初一不当节日");
  assert.match(leapCell, /<span class="cal-lunar">闰六月<\/span>/, "初一显示月份（带闰）");
  assert.equal(leapMonth.named[".cal-hero-note"].textContent, "");
  assert.equal(leapMonth.named[".cal-hero-lunar"].textContent, "闰六月初一");

  // 清明节气公式只用于 2000–2099；范围外不标清明（避免套错世纪常数）
  const q2000 = boot({ now: new Date(2000, 3, 4, 9, 0, 0) });
  assert.match(cellMarkup(cellsHtml(q2000), "4月4日"), /title="清明节 · 休 农历/);
  const q1999 = boot({ now: new Date(1999, 3, 5, 9, 0, 0) });
  assert.ok(!/清明节/.test(cellsHtml(q1999)), "1999 年不套 21 世纪常数");
  const q2100 = boot({ now: new Date(2100, 3, 5, 9, 0, 0) });
  assert.ok(!/清明节/.test(cellsHtml(q2100)), "2100 年不套 21 世纪常数");

  // 2027 春节 2/6，2/5 是腊月廿九（短腊月）除夕；官方安排 2/5–2/13 放假，1/31 与 2/14 上班
  const cny2027 = boot({ now: new Date(2027, 1, 5, 9, 0, 0) });
  const html2027 = cellsHtml(cny2027);
  assert.match(cellMarkup(html2027, "2月5日"), /title="除夕 · 休 农历腊月廿九"/, "短腊月也有除夕");
  assert.match(cellMarkup(html2027, "2月5日"), /<span class="cal-fest">除夕<\/span><span class="cal-state is-rest">休<\/span>/);
  assert.match(cellMarkup(html2027, "2月5日"), /<span class="cal-lunar">廿九<\/span>/);
  assert.match(cellMarkup(html2027, "2月6日"), /title="春节 · 休 农历正月初一"/);
  assert.match(cellMarkup(html2027, "2月14日"), /class="[^"]*is-work[^"]*"/, "2027 春节后调休上班");
  assert.equal(cny2027.named[".cal-hero-note"].textContent, "除夕 · 休");
  assert.equal(cny2027.named[".cal-hero-lunar"].textContent, "腊月廿九");
});

test("2025–2027 官方放假安排全量对照：每一天的休 / 班都与通知一致", () => {
  // 与 plugins/calendar/index.js 的 HOLIDAY_SCHEDULES 同源（2025/2026/2027 国务院办公厅通知原文）
  const official = {
    2025: {
      rest: ["1-1", "1-28~2-4", "4-4~4-6", "5-1~5-5", "5-31~6-2", "10-1~10-8"],
      work: ["1-26", "2-8", "4-27", "9-28", "10-11"],
    },
    2026: {
      rest: ["1-1~1-3", "2-15~2-23", "4-4~4-6", "5-1~5-5", "6-19~6-21", "9-25~9-27", "10-1~10-7"],
      work: ["1-4", "2-14", "2-28", "5-9", "9-20", "10-10"],
    },
    2027: {
      rest: ["1-1~1-3", "2-5~2-13", "4-3~4-5", "5-1~5-5", "6-9", "9-15", "10-1~10-7"],
      work: ["1-31", "2-14", "5-8", "9-26", "10-9"],
    },
  };
  const expand = (year, ranges) => {
    const set = new Set();
    for (const range of ranges) {
      const [a, b] = range.split("~");
      const [sm, sd] = a.split("-").map(Number);
      const [em, ed] = (b || a).split("-").map(Number);
      const cur = new Date(year, sm - 1, sd, 12, 0, 0);
      const end = new Date(year, em - 1, ed, 12, 0, 0);
      while (cur.getTime() <= end.getTime()) {
        set.add(cur.getMonth() + 1 + "-" + cur.getDate());
        cur.setDate(cur.getDate() + 1);
      }
    }
    return set;
  };

  for (const year of [2025, 2026, 2027]) {
    const rest = expand(year, official[year].rest);
    const work = expand(year, official[year].work);
    const app = boot({ now: new Date(year, 0, 15, 9, 0, 0) });
    for (let month = 1; month <= 12; month++) {
      app.setNow(year, month - 1, 15, 9, 0, 0);
      app.tick();
      const html = cellsHtml(app);
      const days = new Date(year, month, 0).getDate();
      for (let day = 1; day <= days; day++) {
        const markup = cellMarkup(html, `${month}月${day}日`);
        assert.ok(markup, `${year}-${month}-${day} 应在当月网格里`);
        const m = markup.match(/class="(cal-cell[^"]*)"/);
        const classes = m ? m[1].split(/\s+/) : [];
        const key = `${month}-${day}`;
        assert.equal(classes.includes("is-rest"), rest.has(key), `${year}-${key} 休标记`);
        assert.equal(classes.includes("is-work"), work.has(key), `${year}-${key} 班标记`);
      }
    }
  }
});

test("农历显示：普通日显示农历日、初一显示月份、今日大标题带完整农历", () => {
  const app = boot(); // 2026-12-18 农历冬月初十
  const html = cellsHtml(app);
  const today = cellMarkup(html, "12月18日");
  assert.match(today, /<span class="cal-lunar">初十<\/span>/);
  assert.match(today, /title="农历冬月初十"/);
  assert.equal(app.named[".cal-hero-note"].textContent, "");
  assert.equal(app.named[".cal-hero-lunar"].textContent, "冬月初十");

  const firstDay = cellMarkup(html, "12月9日"); // 2026-12-09 冬月初一
  assert.match(firstDay, /<span class="cal-lunar">冬月<\/span>/, "农历初一显示月份");
  assert.match(firstDay, /title="农历冬月初一"/);

  // 超出农历年表范围（1901–2100）不渲染农历也不报错
  const old = boot({ now: new Date(1900, 0, 15, 9, 0, 0) });
  assert.ok(!HAS_LUNAR_TEXT.test(cellsHtml(old)), "超出年表范围不显示农历");
  assert.ok(!/title="农历/.test(cellsHtml(old)), "超出年表范围的可访问名也不带农历");
  assert.equal(old.named[".cal-hero-note"].textContent, "");
  assert.equal(old.named[".cal-hero-lunar"].textContent, "");
});

test("开关：节日与农历都关掉后不渲染标签与今日说明，打开后恢复", () => {
  const app = boot({ settings: { showHolidays: false, showLunar: false }, now: new Date(2026, 1, 17, 9, 0, 0) });
  assert.ok(app.calendar.classes.has("is-plain"), "关掉节日时加 is-plain");
  assert.ok(app.calendar.classes.has("is-no-lunar"), "关掉农历时加 is-no-lunar");
  assert.ok(!app.calendar.classes.has("has-notes"), "两个都关时不保留标签行高度");
  assert.ok(!/has-tag/.test(cellsHtml(app)), "没有标签标记");
  assert.ok(!/cal-lunar/.test(cellsHtml(app)), "没有农历标记");
  assert.ok(!/>春节</.test(cellsHtml(app)), "网格里不出现节日名");
  assert.equal(app.named[".cal-hero-note"].textContent, "");
  assert.equal(app.named[".cal-hero-lunar"].textContent, "");
  assert.ok(!app.calendar.attrs["aria-label"].includes("春节"), "可访问名也不带节日");
  assert.ok(!app.calendar.attrs["aria-label"].includes("正月初一"), "可访问名也不带农历");

  app.def.onSettingsChanged({ weekStart: "日", showHolidays: true, showLunar: true });
  assert.ok(!app.calendar.classes.has("is-plain"));
  assert.ok(!app.calendar.classes.has("is-no-lunar"));
  assert.ok(app.calendar.classes.has("has-notes"));
  assert.match(cellsHtml(app), />春节</);
  assert.match(cellsHtml(app), HAS_LUNAR_TEXT, "打开后农历也恢复");
  assert.equal(app.named[".cal-hero-note"].textContent, "春节 · 休");
  assert.equal(app.named[".cal-hero-lunar"].textContent, "正月初一");
});

test("开关：节日与农历互相独立", () => {
  // 只关节日：节日 / 休 不显示，农历照常显示（2/17 显示「正月」而非「春节」）
  const lunarOnly = boot({ settings: { showHolidays: false }, now: new Date(2026, 1, 17, 9, 0, 0) });
  const lunarHtml = cellsHtml(lunarOnly);
  assert.ok(lunarOnly.calendar.classes.has("is-plain"));
  assert.ok(!/is-festival|is-rest|is-work|has-event/.test(lunarHtml), "不显示节日与公休标记");
  assert.ok(!/春节|title="休"/.test(lunarHtml));
  assert.ok(!/cal-tag/.test(lunarHtml), "关掉节日后不生成节日标签行");
  assert.match(cellMarkup(lunarHtml, "2月17日"), /<span class="cal-lunar">正月<\/span>/);
  assert.equal(lunarOnly.named[".cal-hero-note"].textContent, "");
  assert.equal(lunarOnly.named[".cal-hero-lunar"].textContent, "正月初一");
  assert.match(lunarOnly.calendar.attrs["aria-label"], /2026年2月17日 星期二 正月初一/);

  // 只关农历：节日 / 休 照常，不出现农历标签
  const holidayOnly = boot({ settings: { showLunar: false }, now: new Date(2026, 1, 17, 9, 0, 0) });
  const holidayHtml = cellsHtml(holidayOnly);
  assert.ok(holidayOnly.calendar.classes.has("is-no-lunar"));
  assert.ok(holidayOnly.calendar.classes.has("has-notes"));
  assert.ok(!/cal-lunar/.test(holidayHtml), "不显示农历标签");
  assert.ok(!/农历/.test(holidayHtml), "可访问名里也不带农历");
  assert.match(cellMarkup(holidayHtml, "2月17日"), /title="春节 · 休"/);
  assert.equal(holidayOnly.named[".cal-hero-note"].textContent, "春节 · 休");
  assert.equal(holidayOnly.named[".cal-hero-lunar"].textContent, "");
  assert.ok(!holidayOnly.calendar.attrs["aria-label"].includes("正月初一"));

  // 无节日的普通日只关农历：今日说明为空、普通日格子没有标签（当月平安夜 / 圣诞节仍照常标）
  const plainDay = boot({ settings: { showLunar: false } }); // 2026-12-18 周五，无节日
  assert.ok(!/cal-lunar/.test(cellsHtml(plainDay)));
  assert.ok(!/has-tag/.test(cellMarkup(cellsHtml(plainDay), "12月18日")));
  assert.ok(!/has-tag/.test(cellMarkup(cellsHtml(plainDay), "12月15日")));
  assert.equal(plainDay.named[".cal-hero-note"].textContent, "");
  assert.equal(plainDay.named[".cal-hero-lunar"].textContent, "");
});

test("未收录年份：回退到法定节假日当天标休（无调休上班日）", () => {
  // 2030-02-03 是农历正月初一（春节）
  const app = boot({ now: new Date(2030, 1, 3, 9, 0, 0) });
  const html = cellsHtml(app);
  const cny = cellMarkup(html, "2月3日");
  assert.match(cny, /class="[^"]*is-festival[^"]*is-rest[^"]*"/, "春节当天是休");
  assert.match(cny, /title="春节 · 休 农历正月初一"/);
  assert.equal(app.named[".cal-hero-lunar"].textContent, "正月初一");
  assert.match(cellMarkup(html, "2月4日"), /class="[^"]*is-rest[^"]*has-event[^"]*"/, "初二也是休");
  assert.match(cellMarkup(html, "2月5日"), /class="[^"]*is-rest[^"]*has-event[^"]*"/, "初三也是休");
  const fourth = cellMarkup(html, "2月6日");
  assert.ok(!/is-rest|is-work/.test(fourth), "初四不标休");
  assert.match(fourth, /<span class="cal-lunar">初四<\/span>/);
  assert.ok(!/is-work/.test(html), "未收录年份不猜调休上班日");
});

test("dispose 清理托管定时器", () => {
  const app = boot();
  app.def.dispose();
  assert.deepEqual(app.cleared, [1]);
});
