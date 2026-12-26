// 时钟插件 v2（plugins/clock）的渲染 / 行为回归测试：假 DOM + 可拨动的假时钟。
//
// 覆盖：24h / 12h（含午夜 12 与上午下午）/ 秒窗开关 / 分钟翻页与收尾 /
// 减少动效跳过翻页 / 主题调色板注入 / 尺寸紧凑态 / dispose 清理。
//
// 跑法：node --test tests/frontend/clock-plugin.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const pluginPath = path.join(repoRoot, "plugins", "clock", "index.js");
const stylePath = path.join(repoRoot, "plugins", "clock", "style.css");
const manifest = JSON.parse(fs.readFileSync(path.join(repoRoot, "plugins", "clock", "manifest.json"), "utf8"));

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
    get offsetWidth() {
      return 100;
    },
  };
  return el;
}

function makeClockRoot() {
  const root = fakeEl("root");
  const clock = fakeEl("clock");
  const named = {
    ".clock": clock,
    ".ck-date": fakeEl("ck-date"),
    ".ck-week": fakeEl("ck-week"),
    ".ck-ampm": fakeEl("ck-ampm"),
    ".ck-sec-num": fakeEl("ck-sec-num"),
    ".ck-min-hh": fakeEl("ck-min-hh"),
    ".ck-min-mm": fakeEl("ck-min-mm"),
    ".ck-min-date": fakeEl("ck-min-date"),
    ".ck-min-week": fakeEl("ck-min-week"),
    ".ck-min-sec-num": fakeEl("ck-min-sec-num"),
    ".ck-min-ampm": fakeEl("ck-min-ampm"),
    ".ck-po-month": fakeEl("ck-po-month"),
    ".ck-po-year": fakeEl("ck-po-year"),
    ".ck-po-week": fakeEl("ck-po-week"),
    ".ck-po-day": fakeEl("ck-po-day"),
    ".ck-po-hh": fakeEl("ck-po-hh"),
    ".ck-po-mm": fakeEl("ck-po-mm"),
    ".ck-po-sec-num": fakeEl("ck-po-sec-num"),
    ".ck-po-ampm": fakeEl("ck-po-ampm"),
    ".ck-po-fest": fakeEl("ck-po-fest"),
    ".ck-po-lunar": fakeEl("ck-po-lunar"),
    ".ck-po-progress-text": fakeEl("ck-po-progress-text"),
    ".ck-po-fill": fakeEl("ck-po-fill"),
  };

  const digits = [];
  for (let i = 0; i < 4; i++) {
    const digit = fakeEl("digit-" + i);
    digit.glyphs = {
      top: fakeEl("top"),
      bottom: fakeEl("bottom"),
      flipTop: fakeEl("flipTop"),
      flipBottom: fakeEl("flipBottom"),
    };
    digit.querySelector = (selector) => {
      if (selector === ".ck-top .ck-glyph") return digit.glyphs.top;
      if (selector === ".ck-bottom .ck-glyph") return digit.glyphs.bottom;
      if (selector === ".ck-flap-top .ck-glyph") return digit.glyphs.flipTop;
      if (selector === ".ck-flap-bottom .ck-glyph") return digit.glyphs.flipBottom;
      return fakeEl(selector);
    };
    digits.push(digit);
  }

  root.querySelector = (selector) => {
    if (selector in named) return named[selector];
    return fakeEl(selector);
  };
  root.querySelectorAll = (selector) => (selector === ".ck-digit" ? digits : []);
  return { root, clock, digits, named };
}

/* ---- 装配 --------------------------------------------------------------- */

function boot({ settings, appearance, size } = {}) {
  const dom = makeClockRoot();
  let nowMs = new Date(2026, 11, 18, 14, 5, 42).getTime(); // 2026-12-18 周五 14:05:42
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
  const timeouts = new Map();
  let nextTimerId = 1;
  const sandbox = {
    ScreenMate: {
      register: (def) => {
        definition = def;
      },
    },
    Date: FakeDate,
    setTimeout: (fn) => {
      const id = nextTimerId++;
      timeouts.set(id, fn);
      return id;
    },
    clearTimeout: (id) => {
      timeouts.delete(id);
    },
    console: { log() {}, error() {} },
  };
  vm.runInNewContext(fs.readFileSync(pluginPath, "utf8"), sandbox, { filename: "clock-index.js" });

  const intervals = [];
  const cleared = [];
  const ctx = {
    root: dom.root,
    settings: Object.assign({ style: "flip", format24h: true, showSeconds: true }, settings),
    size: size || { w: 620, h: 116 },
    plugin: { id: "clock", name: "时间", version: "3.1.0" },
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
  function flushTimeouts() {
    const pending = [...timeouts.values()];
    timeouts.clear();
    pending.forEach((fn) => fn());
  }

  return {
    def: definition,
    ctx,
    dom,
    clock: dom.clock,
    named: dom.named,
    digits: dom.digits,
    intervals,
    cleared,
    timeouts,
    setNow,
    tick,
    flushTimeouts,
  };
}

function digitTexts(digit) {
  return {
    top: digit.glyphs.top.textContent,
    bottom: digit.glyphs.bottom.textContent,
    flipTop: digit.glyphs.flipTop.textContent,
    flipBottom: digit.glyphs.flipBottom.textContent,
  };
}

function shownDigits(app) {
  return app.digits.map((d) => d.glyphs.bottom.textContent).join("");
}

function topDigits(app) {
  return app.digits.map((d) => d.glyphs.top.textContent).join("");
}

/* ---- 用例 --------------------------------------------------------------- */

test("24 小时制：四位数字 / 日期星期 / 秒窗 / 可访问名", () => {
  const app = boot();
  assert.equal(shownDigits(app), "1405", "14:05");
  assert.equal(app.named[".ck-date"].textContent, "12月18日");
  assert.equal(app.named[".ck-week"].textContent, "星期五");
  assert.equal(app.named[".ck-sec-num"].textContent, "42");
  assert.ok(app.named[".ck-ampm"].classes.has("ck-off"), "24 小时制隐藏上午下午");
  assert.match(app.clock.attrs["aria-label"], /14:05:42/);
  assert.match(app.clock.attrs["aria-label"], /星期五/);
  assert.equal(app.intervals[0].ms, 500, "500ms 节拍保证分钟边界准点");
  assert.equal(app.clock.classes.has("ck-hide-sec"), false, "默认显示秒窗");
});

test("分钟变化：只翻变动的页片，收尾后静止层落定", () => {
  const app = boot();
  app.setNow(2026, 11, 18, 14, 6, 1);
  app.tick();

  assert.equal(topDigits(app), "1406", "静止上半立即显示新数字 14:06");
  assert.equal(shownDigits(app), "1405", "静止下半要等翻页结束才落定");
  const minuteOnes = app.digits[3];
  assert.ok(minuteOnes.classes.has("is-flip"), "变动的页片触发翻页");
  assert.ok(!app.digits[0].classes.has("is-flip"), "未变动的页片不翻");
  assert.ok(!app.digits[1].classes.has("is-flip"));
  assert.ok(!app.digits[2].classes.has("is-flip"));

  const texts = digitTexts(minuteOnes);
  assert.equal(texts.top, "6", "静止上半立即是新数字（被旧翻页盖住）");
  assert.equal(texts.bottom, "5", "静止下半暂时保持旧数字");
  assert.equal(texts.flipTop, "5", "翻下去的页片是旧数字");
  assert.equal(texts.flipBottom, "6", "翻上来的页片是新数字");
  assert.equal(app.named[".ck-sec-num"].textContent, "01", "秒窗同步更新");

  assert.equal(app.timeouts.size, 1, "翻页收尾用一次性定时器");
  app.flushTimeouts();
  assert.equal(minuteOnes.classes.has("is-flip"), false, "收尾后摘掉翻页类");
  assert.equal(digitTexts(minuteOnes).bottom, "6", "静止下半换成新数字");
  assert.equal(digitTexts(minuteOnes).top, "6");
});

test("跨日 / 跨小时：全部页片齐翻，日期与星期一起更新", () => {
  const app = boot();
  app.setNow(2026, 11, 18, 23, 59, 59);
  app.def.onSettingsChanged({ style: "flip", format24h: true, showSeconds: true });
  app.flushTimeouts();
  assert.equal(shownDigits(app), "2359");

  app.setNow(2026, 11, 19, 0, 0, 0);
  app.tick();
  assert.equal(topDigits(app), "0000", "静止上半立即换到 00:00");
  app.digits.forEach((d, i) => assert.ok(d.classes.has("is-flip"), "第 " + i + " 位数字变化要翻页"));
  app.flushTimeouts();
  assert.equal(shownDigits(app), "0000");
  assert.equal(app.named[".ck-date"].textContent, "12月19日");
  assert.equal(app.named[".ck-week"].textContent, "星期六");
  assert.match(app.clock.attrs["aria-label"], /00:00:00/);
});

test("秒级刷新不触发翻页（只有数字变了才翻）", () => {
  const app = boot();
  app.setNow(2026, 11, 18, 14, 5, 43);
  app.tick();
  assert.equal(shownDigits(app), "1405");
  app.digits.forEach((d) => assert.ok(!d.classes.has("is-flip"), "秒变化不翻页片"));
  assert.equal(app.named[".ck-sec-num"].textContent, "43");
});

test("12 小时制：午夜显示 12 上午，下午转换正确，根节点可访问名带上午下午", () => {
  const app = boot({ settings: { format24h: false, showSeconds: true } });
  // 14:05 → 02:05 下午
  assert.equal(shownDigits(app), "0205", "14:05 → 02:05");
  assert.equal(app.named[".ck-ampm"].textContent, "下午");
  assert.ok(!app.named[".ck-ampm"].classes.has("ck-off"), "12 小时制显示上午下午");
  assert.match(app.clock.attrs["aria-label"], /下午 02:05:42/);

  // 午夜 00:07 → 12:07 上午
  app.setNow(2026, 11, 19, 0, 7, 5);
  app.tick();
  app.flushTimeouts();
  assert.equal(shownDigits(app), "1207", "午夜显示 12:07");
  assert.equal(app.named[".ck-ampm"].textContent, "上午");
  assert.match(app.clock.attrs["aria-label"], /上午 12:07:05/);
  app.flushTimeouts();

  // 正午 12:00 → 12:00 下午
  app.setNow(2026, 11, 19, 12, 0, 0);
  app.tick();
  app.flushTimeouts();
  assert.equal(shownDigits(app), "1200", "正午仍是 12:00");
  assert.equal(app.named[".ck-ampm"].textContent, "下午");
});

test("设置切换：关闭秒窗、切回 24 小时制不触发翻页（直接写终值）", () => {
  const app = boot();
  app.def.onSettingsChanged({ style: "flip", format24h: true, showSeconds: false });
  assert.ok(app.clock.classes.has("ck-hide-sec"), "关闭秒窗");
  app.digits.forEach((d) => assert.ok(!d.classes.has("is-flip"), "设置切换不播翻页"));

  app.setNow(2026, 11, 18, 19, 8, 12);
  app.def.onSettingsChanged({ style: "flip", format24h: false, showSeconds: true });
  assert.equal(shownDigits(app), "0708", "19:08 → 07:08");
  assert.equal(app.named[".ck-ampm"].textContent, "下午");
  assert.equal(app.clock.classes.has("ck-hide-sec"), false, "秒窗恢复显示");
  assert.equal(app.timeouts.size, 0, "设置切换没有挂起翻页收尾");
});

test("减少动效：跳过翻页直接落定；翻页中途关掉动效会立即收尾", () => {
  const app = boot({ appearance: { reducedMotion: true } });
  app.setNow(2026, 11, 18, 14, 6, 0);
  app.tick();
  app.flushTimeouts();
  assert.equal(shownDigits(app), "1406");
  app.digits.forEach((d) => {
    assert.ok(!d.classes.has("is-flip"), "减少动效不翻页");
    assert.equal(d.glyphs.top.textContent, d.glyphs.bottom.textContent, "上下半直接一致");
  });
  assert.equal(app.timeouts.size, 0, "没有翻页收尾定时器");

  // 普通模式下翻页到一半，宿主通知减少动效 → 立即落定
  const normal = boot();
  normal.setNow(2026, 11, 18, 14, 6, 0);
  normal.tick();
  assert.ok(normal.digits[3].classes.has("is-flip"));
  normal.def.onAppearanceChanged({
    performanceTier: "balanced",
    reducedMotion: true,
    highContrast: false,
    colorScheme: "dark",
  });
  assert.ok(!normal.digits[3].classes.has("is-flip"), "中途落定");
  assert.equal(digitTexts(normal.digits[3]).bottom, "6");
  assert.equal(normal.timeouts.size, 0, "收尾定时器已清理");
});

test("极简大字样式：根节点类名 / 大号时间与附注 / 24 与 12 小时制", () => {
  const app = boot({ settings: { style: "minimal", format24h: true, showSeconds: true } });
  assert.ok(app.clock.classes.has("is-minimal"));
  assert.equal(app.named[".ck-min-hh"].textContent, "14");
  assert.equal(app.named[".ck-min-mm"].textContent, "05");
  assert.equal(app.named[".ck-min-date"].textContent, "12月18日");
  assert.equal(app.named[".ck-min-week"].textContent, "星期五");
  assert.equal(app.named[".ck-min-sec-num"].textContent, "42");
  assert.ok(app.named[".ck-min-ampm"].classes.has("ck-off"), "24 小时制隐藏上午下午");
  assert.match(app.clock.attrs["aria-label"], /14:05:42/);

  // 分钟变化：极简样式不触发翻页动画，文本直接更新
  app.setNow(2026, 11, 18, 14, 6, 7);
  app.tick();
  assert.equal(app.named[".ck-min-mm"].textContent, "06");
  assert.equal(app.named[".ck-min-sec-num"].textContent, "07");
  app.digits.forEach((d) => assert.ok(!d.classes.has("is-flip"), "极简样式不翻页"));
  assert.equal(app.timeouts.size, 0, "没有翻页收尾定时器");

  // 12 小时制：极简样式同步上下午
  app.setNow(2026, 11, 18, 19, 8, 12);
  app.def.onSettingsChanged({ style: "minimal", format24h: false, showSeconds: true });
  assert.equal(app.named[".ck-min-hh"].textContent, "07");
  assert.equal(app.named[".ck-min-mm"].textContent, "08");
  assert.equal(app.named[".ck-min-ampm"].textContent, "下午");
  assert.ok(!app.named[".ck-min-ampm"].classes.has("ck-off"));

  // 关闭秒窗：根节点类名同时控制翻页秒窗与极简秒段
  app.def.onSettingsChanged({ style: "minimal", format24h: false, showSeconds: false });
  assert.ok(app.clock.classes.has("ck-hide-sec"));
});

test("样式切换：极简 → 翻页直接显示当前时间（不补翻页）", () => {
  const app = boot({ settings: { style: "minimal" } });
  app.setNow(2026, 11, 18, 15, 9, 20);
  app.tick();
  assert.equal(app.named[".ck-min-hh"].textContent, "15");
  assert.equal(app.named[".ck-min-mm"].textContent, "09");

  app.def.onSettingsChanged({ style: "flip", format24h: true, showSeconds: true });
  assert.ok(!app.clock.classes.has("is-minimal"));
  assert.equal(shownDigits(app), "1509", "切回翻页后直接落定到当前时间");
  app.digits.forEach((d) => assert.ok(!d.classes.has("is-flip")));
  assert.equal(app.timeouts.size, 0);
});

test("极简字号：宽 / 高两套档位分别声明并用 min() 取较小值（窄而矮不溢出）", () => {
  const css = fs.readFileSync(stylePath, "utf8");
  assert.match(css, /--ck-min-size:\s*min\(var\(--ck-min-w-size\),\s*var\(--ck-min-h-size\)\)/);
  assert.match(css, /--ck-min-lh:\s*min\(var\(--ck-min-w-lh\),\s*var\(--ck-min-h-lh\)\)/);
  assert.match(css, /@container[\s\S]*?--ck-min-w-size:/, "宽度档写 --ck-min-w-*");
  assert.match(css, /\.clock\.is-low\s*\{[\s\S]*?--ck-min-h-size:/, "高度档写 --ck-min-h-*");
  assert.equal((css.match(/--ck-min-size:/g) || []).length, 1, "档位规则不直接覆盖最终 --ck-min-size");
  assert.equal((css.match(/--ck-min-lh:/g) || []).length, 1, "档位规则不直接覆盖最终 --ck-min-lh");
});

test("主题调色板来自 manifest theme.providers（注入 CSS 变量）", () => {
  const app = boot();
  const providers = manifest.theme.providers;
  assert.equal(app.clock.vars["--ck-ink"], providers.ink.accent);
  assert.equal(app.clock.vars["--ck-flap-top"], providers["flap-top"].accent);
  assert.equal(app.clock.vars["--ck-accent"], providers.accent.accent);
  assert.equal(app.clock.vars["--ck-on-accent"], providers["on-accent"].accent);
  assert.equal(app.clock.vars["--ck-case"], providers.case.accent);

  // theme 缺失时清掉已注入变量（回落 CSS token）
  app.ctx.theme = null;
  app.def.onAppearanceChanged(ctxAppearance(app));
  assert.equal(app.clock.vars["--ck-ink"], undefined, "缺 theme 时清掉注入变量");
});

function ctxAppearance(app) {
  return app.ctx.appearance;
}

test("尺寸紧凑态：高度过矮加 is-short；高对比度切换 is-hc", () => {
  const app = boot();
  app.def.onSizeChanged({ w: 620, h: 80 });
  assert.ok(app.clock.classes.has("is-short"), "矮卡片收紧");
  app.def.onSizeChanged({ w: 620, h: 130 });
  assert.ok(!app.clock.classes.has("is-short"));
  assert.ok(app.clock.classes.has("is-low"), "矮于 140 时极简字号降一档");
  assert.ok(!app.clock.classes.has("is-tight"));
  app.def.onSizeChanged({ w: 620, h: 110 });
  assert.ok(app.clock.classes.has("is-tight"), "矮于 120 时再降一档");
  app.def.onSizeChanged({ w: 620, h: 180 });
  assert.ok(!app.clock.classes.has("is-short"));
  assert.ok(!app.clock.classes.has("is-low"));
  assert.ok(!app.clock.classes.has("is-tight"));
  assert.ok(app.clock.classes.has("is-mid"), "矮于 260 的宽卡启用紧凑海报排布");
  app.def.onSizeChanged({ w: 620, h: 584 });
  assert.ok(!app.clock.classes.has("is-mid"));
  assert.ok(app.clock.classes.has("is-tall"), "高卡启用大号海报");
  app.def.onSizeChanged({ w: 620, h: 800 });
  assert.ok(app.clock.classes.has("is-xtall"), "超高卡再放大一档");

  app.def.onAppearanceChanged({
    performanceTier: "balanced",
    reducedMotion: false,
    highContrast: true,
    colorScheme: "dark",
  });
  assert.ok(app.clock.classes.has("is-hc"), "高对比度类");
});

test("可见性恢复立即重绘；dispose 清理托管定时器与翻页收尾", () => {
  const app = boot();
  app.setNow(2026, 11, 18, 14, 7, 0);
  app.def.onVisibilityChanged(true);
  app.flushTimeouts();
  assert.equal(shownDigits(app), "1407", "恢复可见立即刷新");

  // 制造一个在途翻页，再 dispose
  app.setNow(2026, 11, 18, 14, 8, 0);
  app.tick();
  assert.equal(app.timeouts.size, 1);
  app.def.dispose();
  assert.deepEqual(app.cleared, [1], "清掉托管定时器");
  assert.equal(app.timeouts.size, 0, "清掉翻页收尾定时器");
});


/* ---- v3：日期海报（默认样式）与合并进来的日期 / 农历 / 节日能力 ---- */

function posterBoot(settings, now) {
  const app = boot({ settings: Object.assign({ style: "poster" }, settings) });
  if (now) {
    app.setNow(now[0], now[1], now[2], now[3] || 14, now[4] || 5, now[5] || 42);
    app.tick();
  }
  return app;
}

test("manifest：默认样式 poster、已迁入农历 / 节日开关、无 weekStart", () => {
  const style = manifest.settings.find((s) => s.key === "style");
  assert.equal(style.default, "poster");
  assert.deepEqual(style.options, ["poster", "flip", "minimal"]);
  const keys = manifest.settings.map((s) => s.key);
  assert.ok(keys.includes("showHolidays") && keys.includes("showLunar"));
  assert.ok(!keys.includes("weekStart"), "整月网格删除后 weekStart 不再存在");
  assert.equal(manifest.name, "时间");
});

test("海报样式：超大日号 / 月份年份星期 / 时间秒 / 农历 / 年度进度 / 可访问名", () => {
  const app = posterBoot();
  assert.ok(app.clock.classes.has("is-poster"));
  assert.ok(!app.clock.classes.has("is-minimal"));
  assert.equal(app.named[".ck-po-day"].textContent, "18");
  assert.equal(app.named[".ck-po-month"].textContent, "12月");
  assert.equal(app.named[".ck-po-year"].textContent, "2026");
  assert.equal(app.named[".ck-po-week"].textContent, "星期五");
  assert.equal(app.named[".ck-po-hh"].textContent, "14");
  assert.equal(app.named[".ck-po-mm"].textContent, "05");
  assert.equal(app.named[".ck-po-sec-num"].textContent, "42");
  assert.ok(app.named[".ck-po-ampm"].classes.has("ck-off"), "24 小时制隐藏上午下午");
  assert.equal(app.named[".ck-po-lunar"].textContent, "冬月初十");
  assert.equal(app.named[".ck-po-fest"].textContent, "");
  assert.equal(app.named[".ck-po-progress-text"].textContent, "第 352 天 · 已过 96%");
  assert.equal(app.named[".ck-po-fill"].style.width, "96.44%");
  assert.match(app.clock.attrs["aria-label"], /2026年12月18日 星期五 14:05:42 冬月初十 第 352 天/);
  assert.match(app.clock.attrs["aria-label"], /已过 96%/);
  app.digits.forEach((d) => assert.ok(!d.classes.has("is-flip"), "海报样式不跑翻页"));
});

test("海报样式：12 小时制 / 关秒 / 未知 style 回落海报", () => {
  const app = posterBoot({ format24h: false, showSeconds: false });
  assert.equal(app.named[".ck-po-hh"].textContent, "02");
  assert.equal(app.named[".ck-po-ampm"].textContent, "下午");
  assert.ok(!app.named[".ck-po-ampm"].classes.has("ck-off"));
  assert.ok(app.clock.classes.has("ck-hide-sec"));

  const fallback = boot({ settings: { style: "nope" } });
  assert.ok(fallback.clock.classes.has("is-poster"), "未知 style 回落日期海报");
});

test("海报样式：跨天刷新更新日号 / 星期 / 农历 / 年度进度", () => {
  const app = posterBoot();
  app.setNow(2026, 11, 19, 0, 0, 5);
  app.tick();
  assert.equal(app.named[".ck-po-day"].textContent, "19");
  assert.equal(app.named[".ck-po-week"].textContent, "星期六");
  assert.equal(app.named[".ck-po-lunar"].textContent, "冬月十一");
  assert.equal(app.named[".ck-po-progress-text"].textContent, "第 353 天 · 已过 97%");
  assert.doesNotMatch(app.clock.attrs["aria-label"], /星期五/);
});

test("海报样式：节日与公休日（春节 / 除夕 / 调休 / 普通休假日）", () => {
  const cny = posterBoot({}, [2026, 1, 17, 9, 0, 0]);
  assert.equal(cny.named[".ck-po-fest"].textContent, "春节 · 休");
  assert.equal(cny.named[".ck-po-lunar"].textContent, "正月初一");
  assert.ok(!cny.clock.classes.has("is-plain"));
  assert.match(cny.clock.attrs["aria-label"], /春节 · 休 正月初一/);

  const chuxi = posterBoot({}, [2026, 1, 16, 9, 0, 0]);
  assert.equal(chuxi.named[".ck-po-fest"].textContent, "除夕 · 休");
  assert.equal(chuxi.named[".ck-po-lunar"].textContent, "腊月廿九");

  const work = posterBoot({}, [2026, 1, 14, 9, 0, 0]);
  assert.equal(work.named[".ck-po-fest"].textContent, "情人节 · 班");

  const restday = posterBoot({}, [2026, 1, 15, 9, 0, 0]);
  assert.equal(restday.named[".ck-po-fest"].textContent, "休");
  assert.equal(restday.named[".ck-po-lunar"].textContent, "腊月廿八");
});

test("海报样式：农历 / 节日开关互相独立", () => {
  const lunarOnly = posterBoot({ showHolidays: false }, [2026, 1, 17, 9, 0, 0]);
  assert.ok(lunarOnly.clock.classes.has("is-plain"));
  assert.ok(!lunarOnly.clock.classes.has("is-no-lunar"));
  assert.equal(lunarOnly.named[".ck-po-fest"].textContent, "");
  assert.equal(lunarOnly.named[".ck-po-lunar"].textContent, "正月初一");
  assert.ok(!lunarOnly.clock.attrs["aria-label"].includes("春节"));
  assert.match(lunarOnly.clock.attrs["aria-label"], /正月初一/);

  const holidayOnly = posterBoot({ showLunar: false }, [2026, 1, 17, 9, 0, 0]);
  assert.ok(holidayOnly.clock.classes.has("is-no-lunar"));
  assert.equal(holidayOnly.named[".ck-po-fest"].textContent, "春节 · 休");
  assert.equal(holidayOnly.named[".ck-po-lunar"].textContent, "");
  assert.ok(!holidayOnly.clock.attrs["aria-label"].includes("正月初一"));

  const none = posterBoot({ showHolidays: false, showLunar: false }, [2026, 1, 17, 9, 0, 0]);
  assert.ok(none.clock.classes.has("is-plain"));
  assert.ok(none.clock.classes.has("is-no-lunar"));
  assert.ok(!none.clock.classes.has("has-notes"));
  assert.equal(none.named[".ck-po-fest"].textContent, "");
  assert.equal(none.named[".ck-po-lunar"].textContent, "");
});

test("农历边界：闰月 / 清明 / 超出年表退化 / 2030 未收录年份回退", () => {
  const leap = posterBoot({}, [2025, 6, 25, 9, 0, 0]);
  assert.equal(leap.named[".ck-po-lunar"].textContent, "闰六月初一");

  const q2000 = posterBoot({}, [2000, 3, 4, 9, 0, 0]);
  assert.equal(q2000.named[".ck-po-fest"].textContent, "清明节 · 休");
  const q1999 = posterBoot({}, [1999, 3, 5, 9, 0, 0]);
  assert.ok(!q1999.named[".ck-po-fest"].textContent.includes("清明"));

  const old = posterBoot({}, [1900, 0, 15, 9, 0, 0]);
  assert.equal(old.named[".ck-po-lunar"].textContent, "", "超出年表范围不显示农历");

  // 2030-02-03 春节（未收录年份 → 回退法定节假日当天标休）
  const fallback = posterBoot({}, [2030, 1, 3, 9, 0, 0]);
  assert.equal(fallback.named[".ck-po-fest"].textContent, "春节 · 休");
  const day4 = posterBoot({}, [2030, 1, 4, 9, 0, 0]);
  assert.equal(day4.named[".ck-po-fest"].textContent, "休");
  const day6 = posterBoot({}, [2030, 1, 6, 9, 0, 0]);
  assert.ok(!day6.named[".ck-po-fest"].textContent.includes("休"));
  assert.ok(!day6.named[".ck-po-fest"].textContent.includes("班"), "未收录年份不猜调休上班日");
});

test("2025–2027 官方放假安排全量对照：每天的休 / 班都与通知一致", () => {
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
    const app = posterBoot({}, [year, 0, 15, 9, 0, 0]);
    for (let month = 1; month <= 12; month++) {
      const days = new Date(year, month, 0).getDate();
      for (let day = 1; day <= days; day++) {
        app.setNow(year, month - 1, day, 9, 0, 0);
        app.tick();
        const note = app.named[".ck-po-fest"].textContent;
        const key = `${month}-${day}`;
        const isRest = /休$/.test(note);
        const isWork = /班$/.test(note);
        assert.equal(isRest, rest.has(key), `${year}-${key} 休标记（${note}）`);
        assert.equal(isWork, work.has(key), `${year}-${key} 班标记（${note}）`);
      }
    }
  }
});

test("日期海报样式：CSS 有海报结构 / 默认字号以 display 为基准 / 高对比度兜底", () => {
  const css = fs.readFileSync(stylePath, "utf8");
  assert.match(css, /\.ck-poster\s*\{/);
  assert.match(css, /\.ck-po-day\s*\{[\s\S]*?font-size:\s*calc\(var\(--font-size-display\) \* 2\.2\)/);
  assert.match(css, /\.clock\.is-hc \.ck-poster\s*\{/);
  assert.match(css, /\.clock:not\(\.is-poster\) \.ck-poster/);
});

test("日期海报样式：去掉自有底板与斜纹，文字用宿主 token + 可读性阴影", () => {
  const css = fs.readFileSync(stylePath, "utf8");
  const block = (css.match(/\n\.ck-poster\s*\{[\s\S]*?\n\}/) || [""])[0];
  assert.ok(block, "找到 .ck-poster 规则块");
  assert.ok(!/\bbackground\s*:/.test(block), "海报不再画自己的底板背景");
  assert.ok(!/\bborder\s*:/.test(block), "海报不再画自己的边框（只有高对比度才有）");
  assert.ok(!/\.ck-poster::before/.test(css), "斜纹底纹已移除");
  assert.ok(!/var\(--ck-ink\)/.test(block), "海报文字用宿主文字 token（亮壁纸自动翻深色字）");
  assert.match(block, /--ck-po-ink:\s*var\(--text-primary\)/);
  assert.match(block, /--ck-po-muted:\s*var\(--text-secondary\)/);
  assert.match(block, /text-shadow:\s*var\(\s*--glass-text-shadow/, "可读性阴影走宿主 --glass-text-shadow");
});
