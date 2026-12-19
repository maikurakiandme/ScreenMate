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
    settings: Object.assign({ format24h: true, showSeconds: true }, settings),
    size: size || { w: 620, h: 116 },
    plugin: { id: "clock", name: "时钟", version: "2.0.0" },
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
  app.def.onSettingsChanged({ format24h: true, showSeconds: true });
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
  app.def.onSettingsChanged({ format24h: true, showSeconds: false });
  assert.ok(app.clock.classes.has("ck-hide-sec"), "关闭秒窗");
  app.digits.forEach((d) => assert.ok(!d.classes.has("is-flip"), "设置切换不播翻页"));

  app.setNow(2026, 11, 18, 19, 8, 12);
  app.def.onSettingsChanged({ format24h: false, showSeconds: true });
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
