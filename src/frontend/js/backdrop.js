// 卡片玻璃质感：预模糊壁纸纹理 + 壁纸取色（docs/research/10-scale-to-100-plugins.md §1、
// docs/design/45-smart-card-color.md）。
//
// 旧实现：每张卡片各自 backdrop-filter（N 张卡 = N 个模糊表面；换壁纸全部重算）。
// 新实现：壁纸变化时离线烤一张模糊图（1/4 分辨率 + blur + saturate → blob URL）写入
// --card-backdrop，卡片用 background-attachment: fixed 采样同一张纹理（视口对齐）。
// 同一次加载顺带把壁纸缩成 64px 采样，交给 CardTint.analyzePixels 取主色（智能卡片底色用）；
// 需要 CORS 允许读像素（WallpaperResourceServer 已加 Access-Control-Allow-Origin）。
// 生成失败（跨域污染 / 图片加载失败）时退化为纯色玻璃，不阻塞页面。
(function () {
  "use strict";

  let token = 0;
  let blobUrl = null;
  let lastUrl = null;
  let lastPalette = null;
  let paletteListener = null;

  function cssNumber(name, fallback) {
    const raw = getComputedStyle(document.documentElement).getPropertyValue(name);
    const value = parseFloat(raw);
    return isFinite(value) ? value : fallback;
  }

  function loadImage(url) {
    return new Promise(function (resolve, reject) {
      const img = new Image();
      img.crossOrigin = "anonymous";
      img.onload = function () {
        resolve(img);
      };
      img.onerror = function () {
        reject(new Error("壁纸加载失败"));
      };
      img.src = url;
    });
  }

  /// 缩到最长边 64px 读像素 → 纯算法模块取主色 / 次色（无 DOM 依赖，可单测）。
  function samplePalette(img) {
    if (!window.CardTint || !window.CardTint.analyzePixels) return null;
    const naturalWidth = img.naturalWidth || img.width || 0;
    const naturalHeight = img.naturalHeight || img.height || 0;
    if (naturalWidth <= 0 || naturalHeight <= 0) return null;

    // 按画面的 object-fit: cover 中心裁剪采样：屏外部分不该影响调色板。
    const viewAspect = window.innerWidth > 0 && window.innerHeight > 0
      ? window.innerWidth / window.innerHeight
      : naturalWidth / naturalHeight;
    const imgAspect = naturalWidth / naturalHeight;
    let sx = 0;
    let sy = 0;
    let sw = naturalWidth;
    let sh = naturalHeight;
    if (imgAspect > viewAspect) {
      sw = naturalHeight * viewAspect;
      sx = (naturalWidth - sw) / 2;
    } else if (imgAspect < viewAspect) {
      sh = naturalWidth / viewAspect;
      sy = (naturalHeight - sh) / 2;
    }

    const scale = Math.min(1, 64 / Math.max(sw, sh));
    const width = Math.max(1, Math.round(sw * scale));
    const height = Math.max(1, Math.round(sh * scale));

    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    if (!ctx) return null;
    ctx.drawImage(img, sx, sy, sw, sh, 0, 0, width, height);
    const data = ctx.getImageData(0, 0, width, height);
    return window.CardTint.analyzePixels(data.data, width, height);
  }

  function notifyPalette(palette) {
    lastPalette = palette || null;
    if (typeof paletteListener === "function") {
      try {
        paletteListener(lastPalette);
      } catch (err) {
        console.warn("壁纸取色回调失败", err);
      }
    }
  }

  function clearBackdrop() {
    const previous = blobUrl;
    blobUrl = null;
    document.documentElement.style.setProperty("--card-backdrop", "none");
    if (previous) {
      setTimeout(function () {
        URL.revokeObjectURL(previous);
      }, 1000);
    }
  }

  function bake(img, blurPx, saturation) {
    const naturalWidth = img.naturalWidth || 1600;
    const naturalHeight = img.naturalHeight || 900;
    const scale = Math.min(1, 640 / naturalWidth);
    const width = Math.max(1, Math.round(naturalWidth * scale));
    const height = Math.max(1, Math.round(naturalHeight * scale));

    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;
    const ctx = canvas.getContext("2d");
    if (!ctx) throw new Error("canvas 2d 不可用");

    ctx.filter = "blur(" + (blurPx * scale).toFixed(1) + "px) saturate(" + saturation + ")";

    // 外扩 6% 再画：模糊在边缘会采样到透明，外扩避免四周发暗。
    const bleedX = width * 0.06;
    const bleedY = height * 0.06;
    ctx.drawImage(img, -bleedX, -bleedY, width + bleedX * 2, height + bleedY * 2);

    return new Promise(function (resolve) {
      canvas.toBlob(resolve, "image/jpeg", 0.85);
    });
  }

  function apply(url) {
    lastUrl = url || null;
    if (!url) {
      clear();
      return Promise.resolve();
    }

    const mine = ++token;
    const blurPx = cssNumber("--glass-blur", 30);
    const needBlur = blurPx > 0;
    // 取色始终做：智能底色要用，关闭智能底色时的低不透明度前景保护（0% + 亮壁纸换深字）也要用。
    const needPalette = !!window.CardTint;

    if (!needBlur && !needPalette) {
      clearBackdrop();
      return Promise.resolve();
    }

    // --glass-saturation 是 1.4 这种比例值（不是 px）。
    const saturationRaw = getComputedStyle(document.documentElement).getPropertyValue("--glass-saturation");
    const saturation = parseFloat(saturationRaw);
    const sat = isFinite(saturation) ? saturation : 1.4;

    return loadImage(url)
      .then(function (img) {
        if (mine !== token) return;

        if (needPalette) {
          let palette = null;
          try {
            palette = samplePalette(img);
          } catch (err) {
            console.warn("壁纸取色失败，已退回默认玻璃底色", err);
          }
          if (mine !== token) return;
          notifyPalette(palette);
        }

        if (!needBlur) {
          clearBackdrop();
          return;
        }

        return bake(img, blurPx, sat)
          .then(function (blob) {
            if (mine !== token) return;
            if (!blob) throw new Error("模糊图生成失败");
            const next = URL.createObjectURL(blob);
            const previous = blobUrl;
            blobUrl = next;
            document.documentElement.style.setProperty("--card-backdrop", 'url("' + next + '")');
            if (previous) {
              setTimeout(function () {
                URL.revokeObjectURL(previous);
              }, 1000);
            }
          })
          .catch(function (err) {
            if (mine !== token) return;
            // 退化：纯色玻璃（与关闭模糊同一观感）。
            clearBackdrop();
            console.warn("卡片背景模糊生成失败，已退化为纯色玻璃", err);
          });
      })
      .catch(function (err) {
        if (mine !== token) return;
        clearBackdrop();
        if (needPalette) notifyPalette(null);
        console.warn("壁纸加载失败，卡片退回默认玻璃底色", err);
      });
  }

  function clear() {
    token++;
    lastUrl = null;
    if (blobUrl) {
      URL.revokeObjectURL(blobUrl);
      blobUrl = null;
    }
    document.documentElement.style.removeProperty("--card-backdrop");
    if (lastPalette) notifyPalette(null);
    lastPalette = null;
  }

  /// 模糊半径 / 智能底色开关 / 设置变了：用当前壁纸按新设置重烤 / 重取色（仍是一张图）。
  function reapply() {
    if (!lastUrl) return Promise.resolve();
    return apply(lastUrl);
  }

  function setPaletteListener(listener) {
    paletteListener = typeof listener === "function" ? listener : null;
  }

  function getPalette() {
    return lastPalette;
  }

  window.CardBackdrop = {
    apply: apply,
    reapply: reapply,
    clear: clear,
    setPaletteListener: setPaletteListener,
    getPalette: getPalette,
  };
})();
