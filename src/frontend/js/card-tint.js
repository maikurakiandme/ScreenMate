// 智能卡片底色：壁纸取色 → 深色玻璃色调 + 文字 / 描边适配（docs/design/45-smart-card-color.md）。
//
// 纯函数模块（无 DOM 依赖，有 node 单测）：backdrop.js 负责把壁纸缩成 64px 读像素，
// dashboard.js 负责把派生出来的 CSS 变量写到根元素并中继进插件 iframe。
(function () {
  "use strict";

  const HUE_BINS = 36; // 每格 10°
  const TEXT_FLOOR = 4.5; // WCAG AA 正文对比度
  const SECONDARY_FLOOR = 5.2; // 次于主文字，但仍明显高于下限（保留主 / 次 / 弱层级）
  const PRIMARY_FLOOR = 7.0; // 主文字尽量更清晰（到不了就退到 ≥4.5）
  const SHADOW_BELOW = 70; // 不透明度低于 70% 开始加文字阴影

  // 语义色（数据 / 状态）在低不透明度亮背景上也要保住可读性：只调明暗、保留色相（不改变语义）。
  // 下限与 ThemeTokensTests 的玻璃层对比度门禁一致（图形 3:1，当文字用的 4.5:1）。
  const SEMANTIC_FLOORS = {
    "--data-cpu": 3.0,
    "--data-mem": 3.0,
    "--data-gpu": 3.0,
    "--data-hot": 4.5,
    "--warning": 4.5,
    "--danger": 4.5,
    "--success": 4.5,
    "--info": 3.0,
  };

  function clamp(value, min, max) {
    return Math.max(min, Math.min(max, value));
  }

  function clamp01(value) {
    return clamp(value, 0, 1);
  }

  function toByte(value) {
    return Math.round(clamp(Number(value) || 0, 0, 255));
  }

  function color(r, g, b) {
    return { r: toByte(r), g: toByte(g), b: toByte(b) };
  }

  function rgbToHsv(c) {
    const r = c.r / 255;
    const g = c.g / 255;
    const b = c.b / 255;
    const max = Math.max(r, Math.max(g, b));
    const min = Math.min(r, Math.min(g, b));
    const delta = max - min;

    let h;
    if (delta <= 0) {
      h = 0;
    } else if (max === r) {
      h = 60 * ((((g - b) / delta) % 6 + 6) % 6);
    } else if (max === g) {
      h = 60 * ((b - r) / delta + 2);
    } else {
      h = 60 * ((r - g) / delta + 4);
    }

    h = ((h % 360) + 360) % 360;
    return { h: h, s: max <= 0 ? 0 : delta / max, v: max };
  }

  function hsvToRgb(h, s, v) {
    const hue = ((((Number(h) || 0) % 360) + 360) % 360) / 60;
    const sat = clamp01(Number(s) || 0);
    const val = clamp01(Number(v) || 0);
    const c = val * sat;
    const x = c * (1 - Math.abs((hue % 2) - 1));
    const m = val - c;

    let r = 0;
    let g = 0;
    let b = 0;
    if (hue < 1) {
      r = c; g = x; b = 0;
    } else if (hue < 2) {
      r = x; g = c; b = 0;
    } else if (hue < 3) {
      r = 0; g = c; b = x;
    } else if (hue < 4) {
      r = 0; g = x; b = c;
    } else if (hue < 5) {
      r = x; g = 0; b = c;
    } else {
      r = c; g = 0; b = x;
    }

    return color((r + m) * 255, (g + m) * 255, (b + m) * 255);
  }

  // WCAG 2.x 相对亮度。
  function relativeLuminance(c) {
    function channel(value) {
      const x = value / 255;
      return x <= 0.03928 ? x / 12.92 : Math.pow((x + 0.055) / 1.055, 2.4);
    }

    return 0.2126 * channel(c.r) + 0.7152 * channel(c.g) + 0.0722 * channel(c.b);
  }

  function contrastRatio(a, b) {
    const la = relativeLuminance(a);
    const lb = relativeLuminance(b);
    const lighter = Math.max(la, lb);
    const darker = Math.min(la, lb);
    return (lighter + 0.05) / (darker + 0.05);
  }

  /// 把前景按 alpha 叠在不透明背景上（sRGB 通道插值，与浏览器的 rgba 合成一致）。
  function composite(foreground, background, alpha) {
    const a = clamp01(Number(alpha) || 0);
    return color(
      foreground.r * a + background.r * (1 - a),
      foreground.g * a + background.g * (1 - a),
      foreground.b * a + background.b * (1 - a)
    );
  }

  function mix(a, b, t) {
    const amount = clamp01(Number(t) || 0);
    return color(
      a.r + (b.r - a.r) * amount,
      a.g + (b.g - a.g) * amount,
      a.b + (b.b - a.b) * amount
    );
  }

  function rgbHex(c) {
    function hex(value) {
      return toByte(value).toString(16).padStart(2, "0");
    }

    return "#" + hex(c.r) + hex(c.g) + hex(c.b);
  }

  function rgbaString(c, alpha) {
    const a = clamp01(Number(alpha) || 0);
    const text = Math.round(a * 1000) / 1000;
    return "rgba(" + toByte(c.r) + ", " + toByte(c.g) + ", " + toByte(c.b) + ", " + text + ")";
  }

  /// 解析 #RGB / #RRGGBB / rgb() / rgba()（也认空格写法），失败返回 null。
  function parseCssColor(text) {
    if (typeof text !== "string") return null;
    const s = text.trim();
    if (!s) return null;

    if (s[0] === "#") {
      let hex = s.slice(1);
      if (/^[0-9a-f]{3}$/i.test(hex)) {
        hex = hex[0] + hex[0] + hex[1] + hex[1] + hex[2] + hex[2];
      }
      if (!/^[0-9a-f]{6}$/i.test(hex)) return null;
      return {
        r: parseInt(hex.slice(0, 2), 16),
        g: parseInt(hex.slice(2, 4), 16),
        b: parseInt(hex.slice(4, 6), 16),
        a: 1,
      };
    }

    const match = /^rgba?\(([^)]+)\)$/i.exec(s);
    if (!match) return null;
    const parts = match[1].trim().split(/[\s,\/]+/).filter(Boolean);
    if (parts.length < 3) return null;
    const r = Number(parts[0]);
    const g = Number(parts[1]);
    const b = Number(parts[2]);
    if (!isFinite(r) || !isFinite(g) || !isFinite(b)) return null;
    let a = 1;
    if (parts.length >= 4) {
      const raw = parts[3].endsWith("%") ? parseFloat(parts[3]) / 100 : Number(parts[3]);
      if (isFinite(raw)) a = clamp01(raw);
    }
    return { r: toByte(r), g: toByte(g), b: toByte(b), a: a };
  }

  function alphaPercentOf(css) {
    const parsed = parseCssColor(css);
    if (!parsed) return null;
    return Math.round(clamp01(parsed.a) * 100);
  }

  /// 固定色相 / 饱和度，二分找恰好命中目标相对亮度的 v（用亮度定“深浅”，不同色相才不会亮暗不一）。
  function luminanceTargetColor(hue, saturation, targetLuminance) {
    const target = Math.max(0, Number(targetLuminance) || 0);
    const sat = clamp01(saturation);

    let lo = 0;
    let hi = 1;
    for (let i = 0; i < 24; i++) {
      const mid = (lo + hi) / 2;
      if (relativeLuminance(hsvToRgb(hue, sat, mid)) <= target) lo = mid;
      else hi = mid;
    }

    // 字节取整可能让亮度略微抬高：往回退到不超过目标为止。
    let v = lo;
    let rgb = hsvToRgb(hue, sat, v);
    let guard = 0;
    while (relativeLuminance(rgb) > target && guard < 32 && v > 0) {
      v = Math.max(0, v - 0.004);
      rgb = hsvToRgb(hue, sat, v);
      guard++;
    }

    return rgb;
  }

  /// 沿远离背景的方向调整亮度，直到对**所有**给定背景的对比度都达标（到不了返回对比度最好的那个）。
  function ensureContrastMany(c, backgrounds, floor, lighten) {
    const list = Array.isArray(backgrounds) ? backgrounds : [backgrounds];
    const has = (candidate) => list.every(function (bg) {
      return contrastRatio(candidate, bg) >= floor;
    });
    const worst = (candidate) => Math.min.apply(null, list.map(function (bg) {
      return contrastRatio(candidate, bg);
    }));

    if (has(c)) return color(c.r, c.g, c.b);

    const target = lighten ? color(255, 255, 255) : color(0, 0, 0);
    let best = color(c.r, c.g, c.b);
    let bestRatio = worst(best);

    for (let i = 1; i <= 40; i++) {
      const candidate = mix(c, target, i / 40);
      const ratio = worst(candidate);
      if (ratio > bestRatio) {
        best = candidate;
        bestRatio = ratio;
      }
      if (has(candidate)) return candidate;
    }

    return best;
  }

  function ensureContrast(c, background, floor, lighten) {
    return ensureContrastMany(c, [background], floor, lighten);
  }

  function worstContrast(c, backgrounds) {
    return Math.min.apply(null, backgrounds.map(function (bg) {
      return contrastRatio(c, bg);
    }));
  }

  /// 语义色适配：优先跟文字极性同向调（浅字配浅色语义色 / 深字配深色语义色），
  /// 同向达不到下限时反过来试一次，取对比度高的那个（色相仍在，语义不变）。
  function adaptSemanticColor(base, backgrounds, floor, preferLighten) {
    const preferred = ensureContrastMany(base, backgrounds, floor, preferLighten);
    if (worstContrast(preferred, backgrounds) >= floor) return preferred;
    const opposite = ensureContrastMany(base, backgrounds, floor, !preferLighten);
    return worstContrast(opposite, backgrounds) > worstContrast(preferred, backgrounds) ? opposite : preferred;
  }

  function neutralPalette() {
    return {
      chromatic: false,
      primary: { h: 0, s: 0, v: 0.12 },
      secondary: { h: 0, s: 0, v: 0.12 },
      average: { r: 64, g: 64, b: 64 },
      averageLuminance: 0.05,
      pixelCount: 0,
    };
  }

  function hueDistance(a, b) {
    const d = Math.abs(((a - b) % 360 + 360) % 360);
    return Math.min(d, 360 - d);
  }

  function normalizePalette(palette) {
    if (!palette || typeof palette !== "object") return neutralPalette();
    const base = neutralPalette();
    const average = palette.average && typeof palette.average === "object"
      ? color(palette.average.r, palette.average.g, palette.average.b)
      : base.average;
    const primary = palette.primary && typeof palette.primary === "object" ? palette.primary : base.primary;
    const secondary = palette.secondary && typeof palette.secondary === "object" ? palette.secondary : base.secondary;

    return {
      chromatic: !!palette.chromatic,
      primary: {
        h: ((Number(primary.h) || 0) % 360 + 360) % 360,
        s: clamp01(Number(primary.s) || 0),
        v: clamp01(Number(primary.v) || 0),
      },
      secondary: {
        h: ((Number(secondary.h) || 0) % 360 + 360) % 360,
        s: clamp01(Number(secondary.s) || 0),
        v: clamp01(Number(secondary.v) || 0),
      },
      average: average,
      averageLuminance: Number(palette.averageLuminance) || 0,
      pixelCount: Number(palette.pixelCount) || 0,
    };
  }

  /// 壁纸像素数组（RGBA / Uint8ClampedArray）→ 主色 / 次色 / 平均色（docs/design/45 §二）。
  function analyzePixels(data, width, height) {
    const count = Math.min(
      Math.max(0, Number(width) * Number(height) || 0),
      data && data.length ? Math.floor(data.length / 4) : 0
    );

    if (!data || count <= 0) return neutralPalette();

    const bins = new Float64Array(HUE_BINS);
    const binCos = new Float64Array(HUE_BINS);
    const binSin = new Float64Array(HUE_BINS);
    const binS = new Float64Array(HUE_BINS);
    const binV = new Float64Array(HUE_BINS);

    let sampled = 0;
    let sumR = 0;
    let sumG = 0;
    let sumB = 0;
    let sumLum = 0;
    let chromaticPixels = 0;
    let hueWeightTotal = 0;

    for (let i = 0; i < count; i++) {
      const off = i * 4;
      if (data[off + 3] < 8) continue;

      const r = data[off];
      const g = data[off + 1];
      const b = data[off + 2];
      const c = color(r, g, b);
      sampled++;
      sumR += r;
      sumG += g;
      sumB += b;
      sumLum += relativeLuminance(c);

      const hsv = rgbToHsv(c);
      // 过暗 / 过亮 / 灰阶不参与色相统计（防止黑边、白底、无彩噪点主导主色）。
      if (hsv.s < 0.08 || hsv.v < 0.10 || hsv.v > 0.98) continue;

      const weight = hsv.s * (0.35 + 0.65 * hsv.v);
      if (weight <= 0) continue;
      const idx = Math.min(HUE_BINS - 1, Math.floor(hsv.h / (360 / HUE_BINS)));
      bins[idx] += weight;
      binCos[idx] += weight * Math.cos(hsv.h * Math.PI / 180);
      binSin[idx] += weight * Math.sin(hsv.h * Math.PI / 180);
      binS[idx] += weight * hsv.s;
      binV[idx] += weight * hsv.v;
      hueWeightTotal += weight;
      chromaticPixels++;
    }

    if (sampled <= 0) return neutralPalette();

    const average = color(sumR / sampled, sumG / sampled, sumB / sampled);
    const averageLuminance = sumLum / sampled;
    const neutral = {
      chromatic: false,
      primary: { h: 0, s: 0, v: 0.12 },
      secondary: { h: 0, s: 0, v: 0.12 },
      average: average,
      averageLuminance: averageLuminance,
      pixelCount: sampled,
    };

    // 彩色像素不到 3%（按权重）→ 当作灰阶壁纸（智能底色退回中性深灰玻璃）。
    if (hueWeightTotal <= 0 || hueWeightTotal < sampled * 0.03 || chromaticPixels < 1) {
      return neutral;
    }

    const smooth = new Float64Array(HUE_BINS);
    for (let i = 0; i < HUE_BINS; i++) {
      smooth[i] = bins[i] * 0.5 + bins[(i + HUE_BINS - 1) % HUE_BINS] * 0.25 + bins[(i + 1) % HUE_BINS] * 0.25;
    }

    function averageAround(centerIdx) {
      let w = 0;
      let cos = 0;
      let sin = 0;
      let sSum = 0;
      let vSum = 0;
      for (let d = -2; d <= 2; d++) {
        const k = (centerIdx + d + HUE_BINS * 2) % HUE_BINS;
        w += bins[k];
        cos += binCos[k];
        sin += binSin[k];
        sSum += binS[k];
        vSum += binV[k];
      }
      if (w <= 0) return { h: centerIdx * (360 / HUE_BINS), s: 0.2, v: 0.5 };
      let h = Math.atan2(sin, cos) * 180 / Math.PI;
      h = ((h % 360) + 360) % 360;
      return { h: h, s: clamp01(sSum / w), v: clamp01(vSum / w) };
    }

    let peak = 0;
    for (let i = 1; i < HUE_BINS; i++) {
      if (smooth[i] > smooth[peak]) peak = i;
    }
    if (smooth[peak] < sampled * 0.01) return neutral;

    const primary = averageAround(peak);

    // 次色：与主色相距 > 30° 的次高峰；权重不到主峰 25% 就不算明显 → 用邻近色兜底。
    let secondPeak = -1;
    for (let i = 0; i < HUE_BINS; i++) {
      const dist = Math.min((i - peak + HUE_BINS) % HUE_BINS, (peak - i + HUE_BINS) % HUE_BINS);
      if (dist <= 3) continue;
      if (secondPeak < 0 || smooth[i] > smooth[secondPeak]) secondPeak = i;
    }

    let secondary;
    if (secondPeak >= 0 && smooth[secondPeak] >= smooth[peak] * 0.25) {
      secondary = averageAround(secondPeak);
      // 防御：极端分布下平均值仍可能落回主色附近 → 也退回邻近色。
      if (hueDistance(primary.h, secondary.h) < 25) {
        secondary = null;
      }
    } else {
      secondary = null;
    }
    if (!secondary) {
      secondary = {
        h: (primary.h + 18) % 360,
        s: primary.s * 0.72,
        v: primary.v,
      };
    }

    return {
      chromatic: true,
      primary: primary,
      secondary: secondary,
      average: average,
      averageLuminance: averageLuminance,
      pixelCount: sampled,
    };
  }

  function shadowStrength(opacityPercent) {
    if (opacityPercent >= SHADOW_BELOW) return 0;
    return (SHADOW_BELOW - opacityPercent) / SHADOW_BELOW;
  }

  function buildShadow(opacityPercent, lightText, hue, darkSurface) {
    const strength = shadowStrength(opacityPercent);
    if (strength <= 0) return null;

    // 浅字配深色阴影（用卡片底色同色系，阴影不脏）；深字配浅色阴影（从深色细节里托出来）。
    const shadowColor = lightText
      ? rgbaString(darkSurface, 0.35 + 0.45 * strength)
      : rgbaString(hsvToRgb(hue, 0.05, 1.0), 0.3 + 0.45 * strength);
    const first = "0 1px 2px " + shadowColor;
    if (strength >= 0.6) return first + ", 0 0 8px " + shadowColor;
    return first;
  }

  /// 关闭智能底色时也给低不透明度加中性文字阴影（90% 默认值不加，保持原观感）。
  /// lightText=false（亮背景选深色字）时改用浅色阴影（深色阴影托不住深字）。
  function neutralTextShadow(opacityPercent, lightText) {
    const value = Number(opacityPercent);
    const opacity = isFinite(value) ? clamp(value, 0, 100) : 90;
    const strength = shadowStrength(opacity);
    if (strength <= 0) return null;
    const darkText = lightText === false;
    const shadowColor = darkText
      ? rgbaString(color(255, 255, 255), 0.3 + 0.45 * strength)
      : "var(--surface-overlay)";
    const first = "0 1px 2px " + shadowColor;
    if (strength >= 0.6) return first + ", 0 0 8px " + shadowColor;
    return first;
  }

  /// 关闭智能底色时的前景保护：卡片填充不变，只在默认 token 对实际合成背景不达标时
  /// 调整文字 / 语义色 / 描边（比如 0% 透明 + 亮壁纸 → 浅色字不达标 → 换深色字）。
  /// options: { opacityPercent, defaultFill, baseColors, semanticColors }。
  function buildNeutralCardTheme(palette, options) {
    const opts = options && typeof options === "object" ? options : {};
    const rawOpacity = Number(opts.opacityPercent);
    const opacityPercent = isFinite(rawOpacity) ? Math.round(clamp(rawOpacity, 0, 100)) : 90;
    const alpha = opacityPercent / 100;
    const pal = normalizePalette(palette);
    const fill = parseCssColor(opts.defaultFill) || { r: 26, g: 26, b: 26, a: 0.902 };
    const average = pal.average || color(128, 128, 128);
    const bg = composite(color(fill.r, fill.g, fill.b), average, alpha);
    const backgrounds = [bg];

    const white = color(255, 255, 255);
    const black = color(0, 0, 0);
    const lightText = contrastRatio(white, bg) >= contrastRatio(black, bg);
    const vars = {};

    const baseColors = opts.baseColors && typeof opts.baseColors === "object" ? opts.baseColors : {};
    const textTokens = [
      { name: "--text-primary", floor: PRIMARY_FLOOR },
      { name: "--text-secondary", floor: TEXT_FLOOR },
      { name: "--text-tertiary", floor: TEXT_FLOOR },
    ];
    let adjustedPrimary = null;
    textTokens.forEach(function (item) {
      const parsed = parseCssColor(baseColors[item.name]);
      if (!parsed) return;
      const base = color(parsed.r, parsed.g, parsed.b);
      let chosen = base;
      if (contrastRatio(base, bg) < item.floor) {
        chosen = adaptSemanticColor(base, backgrounds, item.floor, lightText);
        vars[item.name] = rgbHex(chosen);
      }
      if (item.name === "--text-primary") adjustedPrimary = chosen;
    });

    const semantic = opts.semanticColors && typeof opts.semanticColors === "object" ? opts.semanticColors : null;
    if (semantic) {
      Object.keys(SEMANTIC_FLOORS).forEach(function (name) {
        const parsed = parseCssColor(semantic[name]);
        if (!parsed) return;
        const base = color(parsed.r, parsed.g, parsed.b);
        if (contrastRatio(base, bg) >= SEMANTIC_FLOORS[name]) return;
        const adjusted = adaptSemanticColor(base, backgrounds, SEMANTIC_FLOORS[name], lightText);
        vars[name] = rgbHex(adjusted);
      });
    }

    // 亮背景选深字时，默认的白色描边 / 高光会看不见 → 换成深墨色描边；
    // 插件里的暗色遮罩 / 天气场景也要一起翻成浅底（否则深字压在暗场景上看不清）。
    if (!lightText) {
      const ink = adjustedPrimary || color(20, 20, 20);
      vars["--glass-stroke"] = rgbaString(ink, 0.3);
      vars["--glass-stroke-hover"] = rgbaString(ink, 0.48);
      vars["--glass-highlight"] = rgbaString(ink, 0.14);
      vars["--surface-overlay"] = rgbaString(color(255, 255, 255), 0.55);
      vars["--wx-scene-opacity"] = SCENE_OPACITY_LIGHT_TEXT;
    }

    return {
      vars: vars,
      lightText: lightText,
      background: bg,
      opacityPercent: opacityPercent,
    };
  }

  /// 亮底深字极性下的天气场景不透明度：天气场景（v11）只是一层会消散的天光洗染，
  /// 不再是整块深色天空，所以只需压到 0.6（深字仍然可读，天气动画 / 日月还看得见）。
  const SCENE_OPACITY_LIGHT_TEXT = "0.6";

  /// 从壁纸调色板派生卡片主题。
  /// options: { opacityPercent, defaultFill }；返回 { vars, lightText, surface, backgrounds, text, opacityPercent }。
  function buildSmartTheme(palette, options) {
    const opts = options && typeof options === "object" ? options : {};
    const rawOpacity = Number(opts.opacityPercent);
    const opacityPercent = isFinite(rawOpacity) ? Math.round(clamp(rawOpacity, 0, 100)) : 90;
    const alpha = opacityPercent / 100;

    const pal = normalizePalette(palette);
    const fallbackFill = parseCssColor(opts.defaultFill) || { r: 26, g: 26, b: 26, a: 0.902 };
    // 亮度上限 = 默认玻璃填充色的亮度 × 0.75 安全余量：
    // 保证智能底色压在任何壁纸上都不比默认玻璃亮（既有文字 / 数据色 token 的对比度约束继续成立）。
    const defaultLuminance = Math.max(0.002, relativeLuminance(fallbackFill));
    const ceiling = defaultLuminance * 0.75;

    const hue1 = pal.chromatic ? pal.primary.h : 0;
    const hue2 = pal.chromatic ? pal.secondary.h : 0;
    const sat1 = pal.chromatic ? clamp(0.18 + 0.6 * pal.primary.s, 0.20, 0.62) : 0;
    const sat2 = pal.chromatic ? clamp(0.16 + 0.55 * pal.secondary.s, 0.18, 0.56) : 0;

    // 灰阶壁纸：智能底色与默认玻璃一致（不把中性壁纸变暗）。
    const surface1 = pal.chromatic
      ? luminanceTargetColor(hue1, sat1, ceiling * 0.82)
      : color(fallbackFill.r, fallbackFill.g, fallbackFill.b);
    const surface2 = pal.chromatic
      ? luminanceTargetColor(hue2, sat2, ceiling)
      : surface1;

    // 实际等效背景 = 玻璃色按用户不透明度叠在壁纸平均色上（用于选文字极性）。
    const average = pal.average || color(128, 128, 128);
    const bg1 = composite(surface1, average, alpha);
    const bg2 = composite(surface2, average, alpha);
    const backgrounds = [bg1, bg2];

    // 选浅字 / 深字：看哪一套在最差端点上的对比度更高（中间调平手时浅字优先，贴合玻璃观感）。
    const white = color(255, 255, 255);
    const black = color(0, 0, 0);
    const whiteWorst = Math.min(contrastRatio(white, bg1), contrastRatio(white, bg2));
    const blackWorst = Math.min(contrastRatio(black, bg1), contrastRatio(black, bg2));
    const lightText = whiteWorst >= blackWorst;
    const lighten = lightText;

    const hue = pal.chromatic ? pal.primary.h : 0;
    // 灰阶壁纸只调明暗、不带任何色相（否则会莫名其妙偏红）。
    const tint = pal.chromatic ? 1 : 0;
    let primaryBase;
    let secondaryBase;
    let tertiaryBase;
    if (lightText) {
      primaryBase = hsvToRgb(hue, 0.04 * tint, 0.99);
      secondaryBase = hsvToRgb(hue, 0.08 * tint, 0.86);
      tertiaryBase = hsvToRgb(hue, 0.10 * tint, 0.72);
    } else {
      primaryBase = hsvToRgb(hue, 0.35 * tint, 0.14);
      secondaryBase = hsvToRgb(hue, 0.28 * tint, 0.26);
      tertiaryBase = hsvToRgb(hue, 0.22 * tint, 0.38);
    }

    const textPrimary = ensureContrastMany(primaryBase, backgrounds, PRIMARY_FLOOR, lighten);
    const textSecondary = ensureContrastMany(secondaryBase, backgrounds, SECONDARY_FLOOR, lighten);
    const textTertiary = ensureContrastMany(tertiaryBase, backgrounds, TEXT_FLOOR, lighten);

    const strokeBase = lightText
      ? hsvToRgb(hue, 0.08 * tint, 1.0)
      : hsvToRgb(hue, 0.35 * tint, 0.10);
    const strokeAlpha = lightText ? [0.2, 0.4, 0.1] : [0.3, 0.48, 0.14];

    const vars = {
      "--glass-fill": rgbaString(surface1, alpha),
      "--card-tint": "linear-gradient(135deg, " + rgbaString(surface1, alpha) + " 0%, " + rgbaString(surface2, alpha) + " 100%)",
      "--text-primary": rgbHex(textPrimary),
      "--text-secondary": rgbHex(textSecondary),
      "--text-tertiary": rgbHex(textTertiary),
      "--glass-stroke": rgbaString(strokeBase, strokeAlpha[0]),
      "--glass-stroke-hover": rgbaString(strokeBase, strokeAlpha[1]),
      "--glass-highlight": rgbaString(strokeBase, strokeAlpha[2]),
    };

    // 数据 / 状态色：默认在高不透明度下已达标就不改；低不透明度亮背景上按需调明暗保底。
    const semantic = opts.semanticColors && typeof opts.semanticColors === "object" ? opts.semanticColors : null;
    if (semantic) {
      Object.keys(SEMANTIC_FLOORS).forEach(function (name) {
        const parsed = parseCssColor(semantic[name]);
        if (!parsed) return;
        const base = color(parsed.r, parsed.g, parsed.b);
        const adjusted = adaptSemanticColor(base, backgrounds, SEMANTIC_FLOORS[name], lighten);
        if (adjusted.r !== base.r || adjusted.g !== base.g || adjusted.b !== base.b) {
          vars[name] = rgbHex(adjusted);
        }
      });
    }

    // 亮底深字极性：插件里自带暗色场景 / 半透明遮罩的（天气）需要一起翻转——
    // 遮罩换成浅色半透明、场景层降不透明度（见 activeSceneOpacity），
    // 否则深字压在插件自己的深色天空上看不清。
    if (!lightText) {
      const lightOverlay = hsvToRgb(hue, 0.05 * tint, 1.0);
      vars["--surface-overlay"] = rgbaString(lightOverlay, 0.55);
      vars["--wx-scene-opacity"] = SCENE_OPACITY_LIGHT_TEXT;
    }

    const shadow = buildShadow(opacityPercent, lightText, hue, surface1);
    if (shadow) vars["--glass-text-shadow"] = shadow;

    return {
      vars: vars,
      lightText: lightText,
      surface: [surface1, surface2],
      backgrounds: backgrounds,
      text: { primary: textPrimary, secondary: textSecondary, tertiary: textTertiary },
      opacityPercent: opacityPercent,
    };
  }

  const api = {
    HUE_BINS: HUE_BINS,
    TEXT_FLOOR: TEXT_FLOOR,
    SECONDARY_FLOOR: SECONDARY_FLOOR,
    PRIMARY_FLOOR: PRIMARY_FLOOR,
    SHADOW_BELOW: SHADOW_BELOW,
    rgbToHsv: rgbToHsv,
    hsvToRgb: hsvToRgb,
    relativeLuminance: relativeLuminance,
    contrastRatio: contrastRatio,
    composite: composite,
    mix: mix,
    rgbHex: rgbHex,
    rgbaString: rgbaString,
    parseCssColor: parseCssColor,
    alphaPercentOf: alphaPercentOf,
    luminanceTargetColor: luminanceTargetColor,
    ensureContrast: ensureContrast,
    ensureContrastMany: ensureContrastMany,
    adaptSemanticColor: adaptSemanticColor,
    SEMANTIC_FLOORS: SEMANTIC_FLOORS,
    analyzePixels: analyzePixels,
    neutralPalette: neutralPalette,
    neutralTextShadow: neutralTextShadow,
    buildNeutralCardTheme: buildNeutralCardTheme,
    buildSmartTheme: buildSmartTheme,
  };

  if (typeof window !== "undefined") {
    window.CardTint = api;
  }

  if (typeof module !== "undefined" && module.exports) {
    module.exports = api;
  }
})();
