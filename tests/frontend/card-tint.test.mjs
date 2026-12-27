// 智能卡片底色纯逻辑单测（docs/design/45-smart-card-color.md）。
import test from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const require = createRequire(import.meta.url);
const tint = require(path.join(root, "src/frontend/js/card-tint.js"));

const DEFAULT_FILL = "rgba(26, 26, 26, 0.9)";

function pixels(width, height, fn) {
  const data = new Uint8ClampedArray(width * height * 4);
  for (let i = 0; i < width * height; i++) {
    const c = fn(i, width, height);
    data[i * 4] = c[0];
    data[i * 4 + 1] = c[1];
    data[i * 4 + 2] = c[2];
    data[i * 4 + 3] = c.length > 3 ? c[3] : 255;
  }
  return { data, width, height };
}

function analyze(width, height, fn) {
  const p = pixels(width, height, fn);
  return tint.analyzePixels(p.data, p.width, p.height);
}

function hueDistance(a, b) {
  const d = Math.abs(((a - b) % 360 + 360) % 360);
  return Math.min(d, 360 - d);
}

function worstContrast(color, backgrounds) {
  return Math.min.apply(null, backgrounds.map((bg) => tint.contrastRatio(color, bg)));
}

// ---- 颜色工具 / 解析 --------------------------------------------------------

test("parseCssColor 解析 rgba 与 alphaPercentOf 兼容旧载荷", () => {
  const fill = tint.parseCssColor(DEFAULT_FILL);
  assert.deepEqual({ r: fill.r, g: fill.g, b: fill.b }, { r: 26, g: 26, b: 26 });
  assert.ok(Math.abs(fill.a - 0.9) < 1e-6);
  assert.equal(tint.alphaPercentOf(DEFAULT_FILL), 90);
  assert.equal(tint.alphaPercentOf("#FFFFFF"), 100);
  assert.equal(tint.alphaPercentOf("乱写的"), null);
});

test("luminanceTargetColor 命中目标亮度（不同色相明暗一致）", () => {
  for (const hue of [0, 60, 120, 180, 240, 300]) {
    const c = tint.luminanceTargetColor(hue, 0.5, 0.008);
    assert.ok(tint.relativeLuminance(c) <= 0.008 + 1e-9, `色相 ${hue} 超出目标亮度`);
    assert.ok(c.r !== c.g || c.g !== c.b, `色相 ${hue} 应该保留色相（不是纯灰）`);
  }
});

test("ensureContrast 调整到不低于下限", () => {
  const bg = { r: 240, g: 240, b: 240 };
  const raw = { r: 210, g: 210, b: 210 };
  const fixed = tint.ensureContrast(raw, bg, 4.5, false);
  assert.ok(tint.contrastRatio(fixed, bg) >= 4.5);
});

// ---- 壁纸取色 ----------------------------------------------------------------

test("彩色壁纸取出主色色相，次色与主色分开", () => {
  const palette = analyze(20, 20, () => [30, 80, 200]);
  assert.equal(palette.chromatic, true);
  assert.ok(hueDistance(palette.primary.h, 222) < 12, `主色相应是蓝色系，实际 ${palette.primary.h}`);
  assert.ok(hueDistance(palette.primary.h, palette.secondary.h) >= 10);
  assert.equal(palette.average.r, 30);
  assert.equal(palette.average.g, 80);
  assert.equal(palette.average.b, 200);
  assert.equal(palette.pixelCount, 400);
});

test("两种明显色块都能进调色板（次色是真实色相而不是硬凑）", () => {
  // 左半蓝、右半橙红：两个峰都够重。
  const palette = analyze(40, 20, (i, w) => (i % w < w / 2 ? [30, 80, 200] : [230, 90, 30]));
  assert.equal(palette.chromatic, true);
  const hues = [palette.primary.h, palette.secondary.h].map((h) => Math.round(h));
  const hasBlue = hues.some((h) => hueDistance(h, 222) < 15);
  const hasWarm = hues.some((h) => hueDistance(h, 14) < 20);
  assert.ok(hasBlue && hasWarm, `应同时识别蓝与橙红，实际 ${hues}`);
});

test("灰阶壁纸退回中性调色板（chromatic = false）", () => {
  const palette = analyze(20, 20, (i) => {
    const v = 40 + (i % 180);
    return [v, v, v];
  });
  assert.equal(palette.chromatic, false);
  assert.equal(palette.average.r, palette.average.g);
});

test("小面积高饱和噪点不主导主色（暗 / 亮极端像素也不参与色相）", () => {
  // 95% 低饱和蓝 + 5% 鲜红：主色应是蓝色系。
  const palette = analyze(20, 20, (i) => (i % 20 === 0 ? [255, 0, 0] : [90, 110, 150]));
  assert.equal(palette.chromatic, true);
  assert.ok(hueDistance(palette.primary.h, 215) < 25, `主色相应是蓝色系，实际 ${palette.primary.h}`);

  // 大片纯黑 / 纯白 + 中间一条有彩色带：主色来自有彩色带，不被黑 / 白拖成灰。
  const palette2 = analyze(40, 20, (i, w) => {
    const col = i % w;
    if (col < 12) return [0, 0, 0];
    if (col >= 28) return [255, 255, 255];
    return [30, 80, 200];
  });
  assert.equal(palette2.chromatic, true);
  assert.ok(hueDistance(palette2.primary.h, 222) < 15);
});

test("空像素 / 透明像素不炸（返回中性调色板）", () => {
  assert.equal(tint.analyzePixels(null, 0, 0).chromatic, false);
  const empty = pixels(4, 4, () => [0, 0, 0, 0]);
  assert.equal(tint.analyzePixels(empty.data, 4, 4).chromatic, false);
});

// ---- 派生卡片主题 ------------------------------------------------------------

const samplePalettes = [
  analyze(20, 20, () => [30, 80, 200]), // 蓝
  analyze(20, 20, () => [40, 160, 80]), // 绿
  analyze(20, 20, () => [220, 40, 30]), // 红
  analyze(20, 20, () => [128, 128, 128]), // 灰阶
];

test("智能底色亮度不超过默认玻璃（既有 token 对比度约束继续成立）", () => {
  const defaultLum = tint.relativeLuminance(tint.parseCssColor(DEFAULT_FILL));
  for (const palette of samplePalettes) {
    const theme = tint.buildSmartTheme(palette, { opacityPercent: 90, defaultFill: DEFAULT_FILL });
    for (const surface of theme.surface) {
      assert.ok(
        tint.relativeLuminance(surface) <= defaultLum + 1e-9,
        `底色亮度 ${tint.relativeLuminance(surface)} 超过默认玻璃 ${defaultLum}`
      );
    }
    assert.match(theme.vars["--card-tint"], /^linear-gradient\(135deg, /);
    assert.match(theme.vars["--glass-fill"], /^rgba\(/);
    assert.match(theme.vars["--text-primary"], /^#[0-9a-f]{6}$/);
  }
});

test("彩色壁纸的智能底色保留色相（不是纯灰）", () => {
  const blue = tint.buildSmartTheme(samplePalettes[0], { opacityPercent: 90, defaultFill: DEFAULT_FILL });
  const [c1] = blue.surface;
  assert.ok(c1.b > c1.r && c1.b > c1.g, `蓝色壁纸应得到偏蓝底色，实际 ${JSON.stringify(c1)}`);
});

test("智能底色文字三级对比度都 ≥ 4.5（高不透明度）", () => {
  for (const palette of samplePalettes) {
    const theme = tint.buildSmartTheme(palette, { opacityPercent: 90, defaultFill: DEFAULT_FILL });
    assert.equal(theme.lightText, true);
    for (const [name, color] of Object.entries(theme.text)) {
      const ratio = worstContrast(color, theme.backgrounds);
      assert.ok(ratio >= 4.5, `${name} 对比度只有 ${ratio}`);
    }
    const primaryRatio = worstContrast(theme.text.primary, theme.backgrounds);
    assert.ok(primaryRatio >= 7.0, `主文字对比度应尽量 ≥ 7，实际 ${primaryRatio}`);
  }
});

test("智能底色描边 / 高光与文字同极性（浅字配浅描边）", () => {
  const darkBgTheme = tint.buildSmartTheme(samplePalettes[0], { opacityPercent: 90, defaultFill: DEFAULT_FILL });
  assert.equal(darkBgTheme.lightText, true);
  assert.match(darkBgTheme.vars["--glass-stroke"], /^rgba\(2[0-9]{2}, 2[0-9]{2}, 2[0-9]{2}/);
  assert.equal(darkBgTheme.vars["--glass-text-shadow"], undefined);

  const brightPalette = {
    chromatic: false,
    primary: { h: 0, s: 0, v: 0.1 },
    secondary: { h: 0, s: 0, v: 0.1 },
    average: { r: 245, g: 245, b: 245 },
    averageLuminance: 0.92,
    pixelCount: 100,
  };
  const lightBgTheme = tint.buildSmartTheme(brightPalette, { opacityPercent: 0, defaultFill: DEFAULT_FILL });
  assert.equal(lightBgTheme.lightText, false);
  assert.match(lightBgTheme.vars["--glass-stroke"], /^rgba\(\d{1,2}, \d{1,2}, \d{1,2}/);
});

test("不透明度 0%：渐变 alpha = 0、文字按实际背景选极性、加两层保护阴影", () => {
  const brightPalette = {
    chromatic: false,
    primary: { h: 0, s: 0, v: 0.1 },
    secondary: { h: 0, s: 0, v: 0.1 },
    average: { r: 245, g: 245, b: 245 },
    averageLuminance: 0.92,
    pixelCount: 100,
  };
  const theme = tint.buildSmartTheme(brightPalette, { opacityPercent: 0, defaultFill: DEFAULT_FILL });
  assert.equal(theme.lightText, false);
  assert.match(theme.vars["--glass-fill"], /, 0\)$/);
  assert.match(theme.vars["--card-tint"], /, 0\)/);
  assert.match(theme.vars["--glass-text-shadow"], /0 0 8px/);
  for (const [name, color] of Object.entries(theme.text)) {
    const ratio = worstContrast(color, theme.backgrounds);
    assert.ok(ratio >= 4.5, `亮壁纸 + 0% 不透明度时 ${name} 对比度只有 ${ratio}`);
  }

  const darkTheme = tint.buildSmartTheme(
    { ...brightPalette, average: { r: 8, g: 8, b: 8 }, averageLuminance: 0.01 },
    { opacityPercent: 0, defaultFill: DEFAULT_FILL }
  );
  assert.equal(darkTheme.lightText, true);
  assert.match(darkTheme.vars["--glass-text-shadow"], /0 0 8px/);
});

test("不透明度 70% 及以上不加文字阴影；低于 70% 阴影逐渐出现", () => {
  const palette = samplePalettes[0];
  assert.equal(tint.buildSmartTheme(palette, { opacityPercent: 90, defaultFill: DEFAULT_FILL }).vars["--glass-text-shadow"], undefined);
  assert.equal(tint.buildSmartTheme(palette, { opacityPercent: 70, defaultFill: DEFAULT_FILL }).vars["--glass-text-shadow"], undefined);
  const low = tint.buildSmartTheme(palette, { opacityPercent: 40, defaultFill: DEFAULT_FILL });
  assert.ok(typeof low.vars["--glass-text-shadow"] === "string" && low.vars["--glass-text-shadow"].length > 0);
});

test("低不透明度 + 亮壁纸也能保住文字对比度（深色字）", () => {
  const bright = {
    chromatic: true,
    primary: { h: 45, s: 0.4, v: 0.9 },
    secondary: { h: 60, s: 0.3, v: 0.8 },
    average: { r: 235, g: 220, b: 190 },
    averageLuminance: 0.72,
    pixelCount: 100,
  };
  for (const opacityPercent of [0, 20, 40]) {
    const theme = tint.buildSmartTheme(bright, { opacityPercent, defaultFill: DEFAULT_FILL });
    for (const [name, color] of Object.entries(theme.text)) {
      const ratio = worstContrast(color, theme.backgrounds);
      assert.ok(ratio >= 4.5, `${opacityPercent}% 时 ${name} 对比度只有 ${ratio}`);
    }
  }
});

test("关闭智能底色时的中性文字阴影：默认 90% 不出现、低不透明度渐进", () => {
  assert.equal(tint.neutralTextShadow(90), null);
  assert.equal(tint.neutralTextShadow(70), null);
  assert.match(tint.neutralTextShadow(50), /^0 1px 2px var\(--surface-overlay\)$/);
  assert.match(tint.neutralTextShadow(0), /0 0 8px var\(--surface-overlay\)/);
  assert.equal(tint.neutralTextShadow("坏值"), null);
});

test("旧载荷没有 opacity 时能从 fill 的 alpha 兜底（alphaPercentOf）", () => {
  assert.equal(tint.alphaPercentOf("rgba(26, 26, 26, 0.4)"), 40);
  assert.equal(tint.alphaPercentOf("rgba(26, 26, 26, 1)"), 100);
  assert.equal(tint.alphaPercentOf("rgba(26, 26, 26, 0)"), 0);
});

test("语义色（数据 / 状态）在低不透明度亮背景上保底可读，高不透明度深底不改色", () => {
  const semantic = {
    "--data-cpu": "#5CAAE5",
    "--data-mem": "#F2C661",
    "--data-gpu": "#5AE0A0",
    "--data-hot": "#E37D80",
    "--warning": "#FAA06B",
    "--danger": "#DC626D",
    "--success": "#54B054",
    "--info": "#5CAAE5",
  };

  // 深色智能底 + 90%：原语义色已达标，不应出现在覆盖变量里。
  const dark = tint.buildSmartTheme(samplePalettes[0], {
    opacityPercent: 90,
    defaultFill: DEFAULT_FILL,
    semanticColors: semantic,
  });
  for (const name of Object.keys(tint.SEMANTIC_FLOORS)) {
    assert.equal(dark.vars[name], undefined, `${name} 在深色底上不应被改写`);
  }

  // 亮壁纸 + 0% 不透明度（深色字）：语义色必须被调暗到对应下限之上。
  const bright = {
    chromatic: false,
    primary: { h: 0, s: 0, v: 0.1 },
    secondary: { h: 0, s: 0, v: 0.1 },
    average: { r: 245, g: 245, b: 245 },
    averageLuminance: 0.92,
    pixelCount: 100,
  };
  const light = tint.buildSmartTheme(bright, {
    opacityPercent: 0,
    defaultFill: DEFAULT_FILL,
    semanticColors: semantic,
  });
  for (const [name, floor] of Object.entries(tint.SEMANTIC_FLOORS)) {
    assert.ok(light.vars[name], `亮底上 ${name} 应被改写`);
    const adjusted = tint.parseCssColor(light.vars[name]);
    const ratio = worstContrast(adjusted, light.backgrounds);
    assert.ok(ratio >= floor - 0.01, `${name} 在亮底上对比度只有 ${ratio}（需要 ${floor}）`);
    // 只调明暗，色相方向不变（红仍是红、蓝仍是蓝）。
    const original = tint.parseCssColor(semantic[name]);
    const adjustedHue = tint.rgbToHsv(adjusted).h;
    const originalHue = tint.rgbToHsv(original).h;
    assert.ok(hueDistance(adjustedHue, originalHue) < 35, `${name} 色相跑偏太多（${originalHue} → ${adjustedHue}）`);
  }
});


test("关闭智能底色时的前景保护：亮壁纸 + 0% 切成深色字并加深色描边，90% 深底不改默认 token", () => {
  const baseColors = {
    "--text-primary": "#FFFFFF",
    "--text-secondary": "#D6D6D6",
    "--text-tertiary": "#ADADAD",
  };
  const semantic = { "--warning": "#FAA06B", "--data-hot": "#E37D80" };
  const bright = {
    chromatic: false,
    primary: { h: 0, s: 0, v: 0.1 },
    secondary: { h: 0, s: 0, v: 0.1 },
    average: { r: 245, g: 245, b: 245 },
    averageLuminance: 0.92,
    pixelCount: 100,
  };

  // 0% + 亮壁纸：默认白字对比度不达标 → 改成深色字；文字阴影配浅色。
  const zero = tint.buildNeutralCardTheme(bright, {
    opacityPercent: 0,
    defaultFill: "rgba(26, 26, 26, 0)",
    baseColors,
    semanticColors: semantic,
  });
  assert.equal(zero.lightText, false);
  for (const name of Object.keys(baseColors)) {
    assert.ok(zero.vars[name], `${name} 应被改写`);
    assert.ok(tint.contrastRatio(tint.parseCssColor(zero.vars[name]), zero.background) >= 4.5);
  }
  assert.match(zero.vars["--glass-stroke"], /^rgba\(\d{1,3}, /);
  assert.ok(zero.vars["--warning"], "亮底上 warning 语义色也要调暗保可读");
  assert.match(tint.neutralTextShadow(0, zero.lightText), /^0 1px 2px rgba\(255/);

  // 90% 深色玻璃：默认白字已达标，不改写任何文字 token。
  const dark = tint.buildNeutralCardTheme(samplePalettes[0], {
    opacityPercent: 90,
    defaultFill: DEFAULT_FILL,
    baseColors,
    semanticColors: semantic,
  });
  assert.equal(dark.lightText, true);
  assert.deepEqual(dark.vars, {});
});


test("亮底深字极性：插件暗色遮罩换成浅色（避免深字压在暗遮罩上）", () => {
  const bright = {
    chromatic: false,
    primary: { h: 0, s: 0, v: 0.1 },
    secondary: { h: 0, s: 0, v: 0.1 },
    average: { r: 245, g: 245, b: 245 },
    averageLuminance: 0.92,
    pixelCount: 100,
  };
  const smart = tint.buildSmartTheme(bright, { opacityPercent: 0, defaultFill: DEFAULT_FILL });
  assert.equal(smart.lightText, false);
  assert.match(smart.vars["--surface-overlay"], /^rgba\(255, 255, 255/);
  assert.equal(smart.vars["--wx-scene-opacity"], undefined, "天气场景已删（v13）→ 不再下发场景透明度变量");

  const neutral = tint.buildNeutralCardTheme(bright, {
    opacityPercent: 0,
    defaultFill: "rgba(26, 26, 26, 0)",
    baseColors: { "--text-primary": "#FFFFFF", "--text-secondary": "#D6D6D6", "--text-tertiary": "#ADADAD" },
  });
  assert.equal(neutral.lightText, false);
  assert.match(neutral.vars["--surface-overlay"], /^rgba\(255, 255, 255/);
  assert.equal(neutral.vars["--wx-scene-opacity"], undefined);

  const dark = tint.buildSmartTheme(samplePalettes[0], { opacityPercent: 90, defaultFill: DEFAULT_FILL });
  assert.equal(dark.lightText, true);
  assert.equal(dark.vars["--surface-overlay"], undefined);
  assert.equal(dark.vars["--wx-scene-opacity"], undefined);
});
