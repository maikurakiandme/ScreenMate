// 卡片玻璃质感：预模糊壁纸纹理（docs/research/10-scale-to-100-plugins.md §1）。
//
// 旧实现：每张卡片各自 backdrop-filter（N 张卡 = N 个模糊表面；换壁纸全部重算）。
// 新实现：壁纸变化时离线烤一张模糊图（1/4 分辨率 + blur + saturate → blob URL）写入
// --card-backdrop，卡片用 background-attachment: fixed 采样同一张纹理（视口对齐）。
// 生成失败（跨域污染 / 图片加载失败）时退化为纯色玻璃，不阻塞页面。
(function () {
  "use strict";

  let token = 0;
  let blobUrl = null;
  let lastUrl = null;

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

    // 模糊程度 0 = 关闭（宿主设置 / 省电档）：不烘焙纹理，退化为纯色半透明玻璃。
    if (blurPx <= 0) {
      const previous = blobUrl;
      blobUrl = null;
      document.documentElement.style.setProperty("--card-backdrop", "none");
      if (previous) {
        setTimeout(function () {
          URL.revokeObjectURL(previous);
        }, 1000);
      }
      return Promise.resolve();
    }

    // --glass-saturation 是 1.4 这种比例值（不是 px）。
    const saturationRaw = getComputedStyle(document.documentElement).getPropertyValue("--glass-saturation");
    const saturation = parseFloat(saturationRaw);
    const sat = isFinite(saturation) ? saturation : 1.4;

    return loadImage(url)
      .then(function (img) {
        if (mine !== token) return null;
        return bake(img, blurPx, sat);
      })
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
        document.documentElement.style.setProperty("--card-backdrop", "none");
        console.warn("卡片背景模糊生成失败，已退化为纯色玻璃", err);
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
  }

  /// 模糊半径 / 设置变了：用当前壁纸按新的 --glass-blur 重烤一次（仍是一张图）。
  function reapply() {
    if (!lastUrl) return Promise.resolve();
    return apply(lastUrl);
  }

  window.CardBackdrop = { apply: apply, reapply: reapply, clear: clear };
})();
