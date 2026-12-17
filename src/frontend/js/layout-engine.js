// 布局引擎：网格线 / 吸附求解 / 对齐分布 / 撤销栈。
//
// 纯函数模块，不碰 DOM —— 算法回归网全在这里（单测：tests/frontend/layout-engine.test.mjs，
// 用 Node 内置 test runner 跑：node --test tests/frontend/）。DOM 胶水在 dashboard.js。
// 设计见 docs/design/23-layout-editor-grid-snap.md。
(function (root, factory) {
  if (typeof module === "object" && module.exports) {
    module.exports = factory();
  } else {
    root.LayoutEngine = factory();
  }
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";

  // 候选线来源优先级：距离并列时高者胜（卡片对齐 > 屏幕 > 网格）。
  var SOURCE_PRIORITY = { object: 3, screen: 2, grid: 1 };

  // 网格密度三档（列 × 行，比例网格：格子随屏幕自适应）。
  var DENSITY_PRESETS = {
    coarse: { columns: 12, rows: 6 },
    normal: { columns: 24, rows: 12 },
    fine: { columns: 48, rows: 24 },
  };

  var DEFAULT_THRESHOLD = 6;
  var DEFAULT_MIN_WIDTH = 80;
  var DEFAULT_MIN_HEIGHT = 60;

  function clamp(v, lo, hi) {
    return Math.min(Math.max(lo, v), hi);
  }

  function cloneRect(r) {
    return { x: r.x, y: r.y, w: r.w, h: r.h };
  }

  function bbox(rects) {
    var x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    rects.forEach(function (r) {
      x0 = Math.min(x0, r.x);
      y0 = Math.min(y0, r.y);
      x1 = Math.max(x1, r.x + r.w);
      y1 = Math.max(y1, r.y + r.h);
    });
    return { x: x0, y: y0, w: x1 - x0, h: y1 - y0 };
  }

  // ---- 网格线 ----------------------------------------------------------------

  /// 网格线端点：k/count * size（k = 0..count），含 0 与 size 两端。
  function gridLinePositions(count, size) {
    var out = [];
    var n = Math.max(1, Math.floor(count) || 1);
    for (var k = 0; k <= n; k++) {
      out.push((k * size) / n);
    }
    return out;
  }

  // ---- 候选线 ----------------------------------------------------------------

  function dedupe(list) {
    list.sort(function (a, b) {
      return a.value - b.value || SOURCE_PRIORITY[b.source] - SOURCE_PRIORITY[a.source];
    });
    var out = [];
    for (var i = 0; i < list.length; i++) {
      var prev = out[out.length - 1];
      if (prev && Math.abs(prev.value - list[i].value) < 0.5) continue;
      out.push(list[i]);
    }
    return out;
  }

  /// 收集吸附候选线：其它元素的左/中/右（与上/中/下）+ 屏幕边缘/中心 + 网格线。
  /// rects: 其它布局元素 [{x,y,w,h}]（不含移动组本身）；opts: { width, height, grid }，
  /// grid = { columns, rows } 或 null（null = 不吸网格线，如网格被隐藏时）。
  /// 近 0.5px 的重复线合并为一条（壁纸铺满时它的边缘 = 屏幕边缘，不产生额外干扰线）。
  function collectCandidates(rects, opts) {
    var x = [], y = [];
    (rects || []).forEach(function (r) {
      if (!(r.w > 0 && r.h > 0)) return;
      x.push({ value: r.x, source: "object" }, { value: r.x + r.w / 2, source: "object" }, { value: r.x + r.w, source: "object" });
      y.push({ value: r.y, source: "object" }, { value: r.y + r.h / 2, source: "object" }, { value: r.y + r.h, source: "object" });
    });
    x.push({ value: 0, source: "screen" }, { value: opts.width / 2, source: "screen" }, { value: opts.width, source: "screen" });
    y.push({ value: 0, source: "screen" }, { value: opts.height / 2, source: "screen" }, { value: opts.height, source: "screen" });
    if (opts.grid) {
      gridLinePositions(opts.grid.columns, opts.width).forEach(function (v) {
        x.push({ value: v, source: "grid" });
      });
      gridLinePositions(opts.grid.rows, opts.height).forEach(function (v) {
        y.push({ value: v, source: "grid" });
      });
    }
    return { x: dedupe(x), y: dedupe(y) };
  }

  // ---- 线吸附 ----------------------------------------------------------------

  /// 单轴线吸附：anchors（移动矩形在该轴上的锚点值）对候选线找阈值内距离最小者。
  /// 距离并列时按来源优先级（object > screen > grid）取胜。
  /// 返回 { delta, guide, source, anchor, distance } 或 null。
  function solveAxisSnap(anchors, candidates, threshold) {
    var best = null;
    for (var i = 0; i < anchors.length; i++) {
      var a = anchors[i];
      for (var j = 0; j < candidates.length; j++) {
        var c = candidates[j];
        var d = Math.abs(c.value - a);
        if (d > threshold) continue;
        if (
          !best ||
          d < best.distance - 0.001 ||
          (Math.abs(d - best.distance) <= 0.001 && SOURCE_PRIORITY[c.source] > SOURCE_PRIORITY[best.source])
        ) {
          best = { delta: c.value - a, guide: c.value, source: c.source, anchor: a, distance: d };
        }
      }
    }
    return best;
  }

  // ---- 等距吸附（仅移动） ------------------------------------------------------

  /// 单轴等距吸附：与紧邻前/后邻居的间距相等时，把矩形挪到等距位。
  /// 邻居 = 该轴上分居左右（上下）、且在垂直（水平）方向与移动矩形有重叠的元素。
  /// 返回 { delta, gapNear, gapFar, targetGap } 或 null。
  function solveSpacingAxis(moving, rects, threshold, axis) {
    var isX = axis === "x";
    var m0 = isX ? moving.x : moving.y;
    var m1 = isX ? moving.x + moving.w : moving.y + moving.h;
    var cross0 = isX ? moving.y : moving.x;
    var cross1 = isX ? moving.y + moving.h : moving.x + moving.w;

    var pred = null, pred1 = -Infinity;
    var succ = null, succ0 = Infinity;
    (rects || []).forEach(function (r) {
      if (!(r.w > 0 && r.h > 0)) return;
      var rCross0 = isX ? r.y : r.x;
      var rCross1 = isX ? r.y + r.h : r.x + r.w;
      if (rCross1 <= cross0 || rCross0 >= cross1) return; // 不同排/列，不是间距邻居
      var r0 = isX ? r.x : r.y;
      var r1 = isX ? r.x + r.w : r.y + r.h;
      if (r1 <= m0 + threshold && r1 > pred1) {
        pred = r;
        pred1 = r1;
      }
      if (r0 >= m1 - threshold && r0 < succ0) {
        succ = r;
        succ0 = r0;
      }
    });

    if (!pred || !succ) return null;
    var gapNear = m0 - pred1;
    var gapFar = succ0 - m1;
    var delta = (gapFar - gapNear) / 2;
    // 吸附判定与线吸附同一标准：离吸附目标（等距位）的距离 = |修正量| ≤ 阈值。
    if (Math.abs(delta) > threshold) return null;
    return {
      delta: delta,
      gapNear: gapNear,
      gapFar: gapFar,
      targetGap: (gapNear + gapFar) / 2,
    };
  }

  function withKind(info, kind) {
    if (!info) return null;
    var out = {};
    for (var k in info) out[k] = info[k];
    out.kind = kind;
    return out;
  }

  function chooseSnap(line, spacing) {
    if (!line) return withKind(spacing, "spacing");
    if (!spacing) return withKind(line, "line");
    return Math.abs(spacing.delta) < Math.abs(line.delta)
      ? withKind(spacing, "spacing")
      : withKind(line, "line");
  }

  /// 移动吸附：线吸附 + 等距吸附，每轴取 |修正量| 更小者（并列时线吸附优先）。
  /// 返回 { x: snapInfo|null, y: snapInfo|null }，snapInfo.kind = "line" | "spacing"。
  function snapMove(moving, rects, candidates, threshold) {
    return {
      x: chooseSnap(
        solveAxisSnap([moving.x, moving.x + moving.w / 2, moving.x + moving.w], candidates.x, threshold),
        solveSpacingAxis(moving, rects, threshold, "x")),
      y: chooseSnap(
        solveAxisSnap([moving.y, moving.y + moving.h / 2, moving.y + moving.h], candidates.y, threshold),
        solveSpacingAxis(moving, rects, threshold, "y")),
    };
  }

  /// 缩放吸附：只让被拖的边（右/下）贴线（等距对尺寸无意义，不做）。
  function snapResize(moving, candidates, threshold) {
    return {
      x: withKind(solveAxisSnap([moving.x + moving.w], candidates.x, threshold), "line"),
      y: withKind(solveAxisSnap([moving.y + moving.h], candidates.y, threshold), "line"),
    };
  }

  // ---- 约束与落点 --------------------------------------------------------------

  /// 自由布局缩放的最小尺寸（纯逻辑，有单测）。
  /// - manifest 声明了 minSize（>0）→ **声明就是下限**：插件自认「再小也能用」，
  ///   内容自适应的插件（如天气的降级阶梯）靠它解锁更小档位 ——
  ///   否则「内容自然高度」下限会把阶梯锁死在当前变体（拖不下去，2026-12-17 真机）；
  /// - 没声明 → 用「内容自然高度」兜底（内容固定尺寸的插件）；
  /// - 绝对下限（defaultMin）恒在最外。
  function resizeFloor(declaredMin, contentMin, defaultMin) {
    var floor = declaredMin > 0 ? declaredMin : (contentMin > 0 ? contentMin : 0);
    return Math.max(defaultMin, floor);
  }

  /// 移动约束：尺寸不变，位置夹在画布内。
  function constrainMove(rect, opts) {
    return {
      x: clamp(rect.x, 0, Math.max(0, opts.width - rect.w)),
      y: clamp(rect.y, 0, Math.max(0, opts.height - rect.h)),
      w: rect.w,
      h: rect.h,
    };
  }

  /// 缩放约束：左上不动，尺寸夹在 [最小尺寸, 画布剩余] 内。
  function constrainResize(rect, opts) {
    var minW = opts.minWidth || DEFAULT_MIN_WIDTH;
    var minH = opts.minHeight || DEFAULT_MIN_HEIGHT;
    return {
      x: rect.x,
      y: rect.y,
      w: clamp(rect.w, minW, Math.max(minW, opts.width - rect.x)),
      h: clamp(rect.h, minH, Math.max(minH, opts.height - rect.y)),
    };
  }

  /// 移动落点：先约束 → 吸附 → 再约束（吸附结果越界就否决该轴吸附）。
  /// opts: { width, height, minWidth?, minHeight?, threshold?, snapEnabled? }
  /// 返回 { rect, x: snapInfo|null, y: snapInfo|null }。
  function placeMove(rawRect, rects, candidates, opts) {
    var threshold = opts.threshold == null ? DEFAULT_THRESHOLD : opts.threshold;
    var rect = constrainMove(rawRect, opts);
    if (opts.snapEnabled === false) return { rect: rect, x: null, y: null };

    var snap = snapMove(rect, rects, candidates, threshold);
    var out = { rect: cloneRect(rect), x: null, y: null };
    if (snap.x) {
      var wantX = constrainMove({ x: rect.x + snap.x.delta, y: rect.y, w: rect.w, h: rect.h }, opts);
      if (Math.abs(wantX.x - (rect.x + snap.x.delta)) < 0.01) {
        out.rect.x = wantX.x;
        out.x = snap.x;
      }
    }
    if (snap.y) {
      var wantY = constrainMove({ x: out.rect.x, y: rect.y + snap.y.delta, w: rect.w, h: rect.h }, opts);
      if (Math.abs(wantY.y - (rect.y + snap.y.delta)) < 0.01) {
        out.rect.y = wantY.y;
        out.y = snap.y;
      }
    }
    return out;
  }

  /// 缩放落点：先约束（最小尺寸/画布）→ 被拖边贴线 → 吸收后仍须满足约束，否则否决。
  /// 返回 { rect, x: snapInfo|null, y: snapInfo|null }。
  function placeResize(rawRect, rects, candidates, opts) {
    var threshold = opts.threshold == null ? DEFAULT_THRESHOLD : opts.threshold;
    var rect = constrainResize(rawRect, opts);
    if (opts.snapEnabled === false) return { rect: rect, x: null, y: null };

    var snap = snapResize(rect, candidates, threshold);
    var minW = opts.minWidth || DEFAULT_MIN_WIDTH;
    var minH = opts.minHeight || DEFAULT_MIN_HEIGHT;
    var out = { rect: cloneRect(rect), x: null, y: null };
    if (snap.x) {
      var wantW = rect.w + snap.x.delta;
      if (wantW >= minW && rect.x + wantW <= opts.width + 0.01) {
        out.rect.w = wantW;
        out.x = snap.x;
      }
    }
    if (snap.y) {
      var wantH = rect.h + snap.y.delta;
      if (wantH >= minH && rect.y + wantH <= opts.height + 0.01) {
        out.rect.h = wantH;
        out.y = snap.y;
      }
    }
    return out;
  }

  // ---- 对齐 / 分布 -------------------------------------------------------------

  var ALIGN_MODES = ["left", "centerX", "right", "top", "centerY", "bottom"];

  /// 对齐：全体对齐到选区包围盒（x/y 变，w/h 不变）。
  function alignRects(rects, mode) {
    if (ALIGN_MODES.indexOf(mode) < 0) throw new Error("未知对齐模式：" + mode);
    var box = bbox(rects);
    return rects.map(function (r) {
      var out = cloneRect(r);
      if (mode === "left") out.x = box.x;
      else if (mode === "centerX") out.x = box.x + box.w / 2 - r.w / 2;
      else if (mode === "right") out.x = box.x + box.w - r.w;
      else if (mode === "top") out.y = box.y;
      else if (mode === "centerY") out.y = box.y + box.h / 2 - r.h / 2;
      else if (mode === "bottom") out.y = box.y + box.h - r.h;
      return out;
    });
  }

  /// 等宽/等高：全体 = key（下标）的值，各自中心不动。axis = "x"（等宽）| "y"（等高）。
  function matchSize(rects, keyIndex, axis) {
    var key = rects[keyIndex];
    return rects.map(function (r, i) {
      var out = cloneRect(r);
      if (i === keyIndex) return out;
      if (axis === "x") {
        out.x = r.x + r.w / 2 - key.w / 2;
        out.w = key.w;
      } else {
        out.y = r.y + r.h / 2 - key.h / 2;
        out.h = key.h;
      }
      return out;
    });
  }

  /// 等距分布：按轴排序，首尾不动，中间等间距铺开。axis = "x" | "y"。返回原顺序。
  function distributeRects(rects, axis) {
    if (rects.length < 3) return rects.map(cloneRect);
    var isX = axis === "x";
    var order = rects.map(function (r, i) {
      return { r: r, i: i };
    }).sort(function (a, b) {
      return (isX ? a.r.x - b.r.x : a.r.y - b.r.y) || a.i - b.i;
    });

    var span = isX
      ? order[order.length - 1].r.x + order[order.length - 1].r.w - order[0].r.x
      : order[order.length - 1].r.y + order[order.length - 1].r.h - order[0].r.y;
    var used = 0;
    order.forEach(function (item) {
      used += isX ? item.r.w : item.r.h;
    });
    var gap = (span - used) / (order.length - 1);

    var out = rects.map(cloneRect);
    var cursor = (isX ? order[0].r.x + order[0].r.w : order[0].r.y + order[0].r.h) + gap;
    for (var k = 1; k < order.length - 1; k++) {
      out[order[k].i].x = isX ? cursor : out[order[k].i].x;
      out[order[k].i].y = isX ? out[order[k].i].y : cursor;
      cursor += (isX ? order[k].r.w : order[k].r.h) + gap;
    }
    return out;
  }

  // ---- 自动整理（tidyLayout）--------------------------------------------------
  //
  // 解决「手动拖完布局后，外边距与卡片间距差几像素、看起来歪歪扭扭」（docs/design/23 §4.7）。
  // 设计取舍：
  // - **浮层不动**：与其它卡片明显重叠的元素（如台灯这种浮在网格上的卡片）保持原位；
  // - **只改位置尺寸，不改相对顺序**：按行分组，行内保持原顺序；
  // - **统一值**：外边距取当前均值（仅当布局铺满该轴）、间距取当前相邻间距中位数并取 4 的倍数；
  // - 铺满屏幕的行按统一间距撑满内容区（宽度按比例微调；幅度过大时不缩放、改为把余量摊进间距）；
  // - 纵向行高按可用空间等比微调（幅度过大时改为调整行间距）；
  // - 最后把跨行相近的左 / 右边缘对齐到同一条线。
  var TIDY_EDGE_TOL = 12;      // 同一条边的细微差异（≤12px）视为同一列 / 行内高度差
  var TIDY_OVERLAY_RATIO = 0.08; // 与其它卡片重叠超过较小卡片面积的 8% → 浮层
  var TIDY_FILL_RATIO = 0.75;  // 该轴占用达到 75% 才算「铺满」，会统一外边距并撑满
  var TIDY_MIN_GAP = 4;
  var TIDY_GAP_STEP = 4;

  function intersectionArea(a, b) {
    var x0 = Math.max(a.x, b.x);
    var y0 = Math.max(a.y, b.y);
    var x1 = Math.min(a.x + a.w, b.x + b.w);
    var y1 = Math.min(a.y + a.h, b.y + b.h);
    if (x1 <= x0 || y1 <= y0) return 0;
    return (x1 - x0) * (y1 - y0);
  }

  function median(values) {
    var sorted = values.slice().sort(function (a, b) { return a - b; });
    var mid = Math.floor(sorted.length / 2);
    return sorted.length % 2 === 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
  }

  /// 找出浮层：反复把「与最多卡片重叠（并列时被覆盖比例最高）」的那张排除。
  function pickOverlayIndexes(rects, active) {
    var excluded = {};
    var areas = {};
    active.forEach(function (i) { areas[i] = rects[i].w * rects[i].h; });
    var remaining = active.slice();
    while (remaining.length > 1) {
      var counts = {};
      var fracs = {};
      var any = false;
      for (var a = 0; a < remaining.length; a++) {
        for (var b = a + 1; b < remaining.length; b++) {
          var i = remaining[a];
          var j = remaining[b];
          var inter = intersectionArea(rects[i], rects[j]);
          if (inter > TIDY_OVERLAY_RATIO * Math.min(areas[i], areas[j])) {
            any = true;
            counts[i] = (counts[i] || 0) + 1;
            counts[j] = (counts[j] || 0) + 1;
            fracs[i] = (fracs[i] || 0) + inter / areas[i];
            fracs[j] = (fracs[j] || 0) + inter / areas[j];
          }
        }
      }
      if (!any) break;
      var best = null;
      remaining.forEach(function (i) {
        if (counts[i] == null) return;
        if (
          best == null ||
          counts[i] > counts[best] ||
          (counts[i] === counts[best] && (fracs[i] || 0) > (fracs[best] || 0) + 1e-9)
        ) {
          best = i;
        }
      });
      if (best == null) break;
      excluded[best] = true;
      remaining = remaining.filter(function (i) { return i !== best; });
    }
    return { excluded: excluded, remaining: remaining };
  }

  /// 按「纵向重叠且横向不重叠」把卡片分到各行（行内按 x 排序、行间按 y 排序）。
  function groupRows(cards) {
    var sorted = cards.slice().sort(function (a, b) {
      return a.r.y - b.r.y || a.r.x - b.r.x;
    });
    var rows = [];
    sorted.forEach(function (card) {
      var target = null;
      for (var k = 0; k < rows.length && !target; k++) {
        var row = rows[k];
        var vOk = false;
        var xClear = true;
        for (var m = 0; m < row.members.length; m++) {
          var o = row.members[m].r;
          var vOverlap = Math.min(card.r.y + card.r.h, o.y + o.h) - Math.max(card.r.y, o.y);
          if (vOverlap >= 0.5 * Math.min(card.r.h, o.h)) vOk = true;
          var xOverlap = Math.min(card.r.x + card.r.w, o.x + o.w) - Math.max(card.r.x, o.x);
          if (xOverlap > 0.25 * Math.min(card.r.w, o.w)) xClear = false;
        }
        if (vOk && xClear) target = row;
      }
      if (!target) {
        target = { members: [] };
        rows.push(target);
      }
      target.members.push(card);
    });

    rows.forEach(function (row) {
      row.members.sort(function (a, b) { return a.r.x - b.r.x; });
      var b = bbox(row.members.map(function (m) { return m.r; }));
      row.x0 = b.x;
      row.y0 = b.y;
      row.x1 = b.x + b.w;
      row.y1 = b.y + b.h;
      row.w = b.w;
      row.h = b.h;
    });
    rows.sort(function (a, b) { return a.y0 - b.y0 || a.x0 - b.x0; });
    return rows;
  }

  /// 把两条轴上一组相近的边（差值 ≤ tol、至少两条）对齐到它们的中位数。
  function snapEdgeClusters(edges, tol) {
    edges.sort(function (a, b) { return a.value - b.value; });
    var clusters = [];
    edges.forEach(function (edge) {
      var last = clusters[clusters.length - 1];
      if (last && edge.value - last.max <= tol) {
        last.items.push(edge);
        last.max = Math.max(last.max, edge.value);
      } else {
        clusters.push({ items: [edge], max: edge.value });
      }
    });
    clusters.forEach(function (cluster) {
      if (cluster.items.length < 2) return;
      var med = median(cluster.items.map(function (e) { return e.value; }));
      cluster.items.forEach(function (e) { e.apply(med - e.value); });
    });
  }

  /// 自动整理：统一外边距 / 卡片间距 / 行列对齐；浮层与少于 2 张可整理卡片时原样返回。
  /// rects: [{x,y,w,h}]；opts: { width, height, margin?, gap? }。
  /// 返回与输入同序的新数组（不修改输入）。
  function tidyLayout(rects, opts) {
    opts = opts || {};
    var W = Number(opts.width) || 0;
    var H = Number(opts.height) || 0;
    var out = (rects || []).map(cloneRect);
    if (!(W > 0) || !(H > 0) || out.length < 2) return out;

    var active = [];
    for (var i = 0; i < out.length; i++) {
      if (out[i].w > 0 && out[i].h > 0) active.push(i);
    }
    if (active.length < 2) return out;

    var picked = pickOverlayIndexes(out, active);
    var cards = picked.remaining.map(function (idx) {
      return { i: idx, r: cloneRect(out[idx]) };
    });
    if (cards.length < 2) return out;

    var rows = groupRows(cards);
    var TOL = opts.edgeTol == null ? TIDY_EDGE_TOL : opts.edgeTol;

    // ---- 测当前外边距与间距 → 推断统一值 --------------------------------------
    var allBox = bbox(cards.map(function (c) { return c.r; }));
    var mL = allBox.x;
    var mR = W - (allBox.x + allBox.w);
    var mT = allBox.y;
    var mB = H - (allBox.y + allBox.h);

    var mx = null, my = null;
    if (typeof opts.margin === "number") {
      mx = Math.max(0, opts.margin);
      my = Math.max(0, opts.margin);
    } else {
      var fullX = allBox.w >= TIDY_FILL_RATIO * W && Math.abs(mL - mR) <= Math.max(32, 0.08 * W);
      var fullY = allBox.h >= TIDY_FILL_RATIO * H && Math.abs(mT - mB) <= Math.max(32, 0.08 * H);
      if (fullX) mx = Math.max(0, Math.round((mL + mR) / 2));
      if (fullY) my = Math.max(0, Math.round((mT + mB) / 2));
    }

    var observedGaps = [];
    rows.forEach(function (row) {
      for (var k = 1; k < row.members.length; k++) {
        var g = row.members[k].r.x - (row.members[k - 1].r.x + row.members[k - 1].r.w);
        if (g >= 0 && g <= 0.2 * W) observedGaps.push(g);
      }
    });
    for (var ri = 1; ri < rows.length; ri++) {
      var vg = rows[ri].y0 - rows[ri - 1].y1;
      if (vg >= 0 && vg <= 0.2 * H) observedGaps.push(vg);
    }

    var G = typeof opts.gap === "number" ? Math.max(0, opts.gap) : null;
    if (G == null) {
      if (observedGaps.length) {
        var med = median(observedGaps);
        G = Math.max(TIDY_MIN_GAP, Math.round(med / TIDY_GAP_STEP) * TIDY_GAP_STEP);
      } else {
        G = 16;
      }
    }

    // ---- 行内水平：统一间距 / 铺满时撑满内容区 ---------------------------------
    rows.forEach(function (row) {
      var members = row.members;
      var n = members.length;
      var sumW = 0;
      members.forEach(function (m) { sumW += m.r.w; });

      var contentW = W - 2 * (mx == null ? 0 : mx);
      var justify = mx != null && row.w >= 0.6 * contentW;
      var gap = G;
      var widths = members.map(function (m) { return m.r.w; });

      if (justify) {
        var targetSum = contentW - (n - 1) * G;
        var factor = sumW > 0 ? targetSum / sumW : 1;
        if (factor >= 0.8 && factor <= 1.25) {
          widths = widths.map(function (w) { return w * factor; });
        } else if (n > 1) {
          // 不缩放太多：保持卡片宽度，把余量摊进间距。
          gap = Math.max(0, (contentW - sumW) / (n - 1));
        }
        var cursor = mx;
        members.forEach(function (m, k) {
          m.r.x = cursor;
          m.r.w = widths[k];
          cursor += widths[k] + gap;
        });
      } else if (n > 1) {
        // 未铺满的行：保持本行占用范围，只把行内间距拉平。
        gap = Math.max(0, (row.w - sumW) / (n - 1));
        var start = row.x0;
        members.forEach(function (m) {
          m.r.x = start;
          start += m.r.w + gap;
        });
      }

      // 行内高度差很小（≤ 容差）→ 统一到最高者，避免底边参差。
      var maxH = -Infinity, minH = Infinity;
      members.forEach(function (m) {
        maxH = Math.max(maxH, m.r.h);
        minH = Math.min(minH, m.r.h);
      });
      if (maxH - minH <= TOL) {
        members.forEach(function (m) { m.r.h = maxH; });
      }
      row.height = maxH;
    });

    // ---- 纵向：统一行间距 / 外边距；行高按可用空间微调 -------------------------
    var totalH = 0;
    rows.forEach(function (row) { totalH += row.height; });
    var rowCount = rows.length;
    var gapY = G;

    if (my != null) {
      var avail = H - 2 * my - (rowCount - 1) * G;
      var fac = totalH > 0 ? avail / totalH : 1;
      if (fac >= 0.8 && fac <= 1.25) {
        rows.forEach(function (row) {
          row.height *= fac;
          row.members.forEach(function (m) { m.r.h *= fac; });
        });
      } else {
        gapY = rowCount > 1 ? (H - 2 * my - totalH) / (rowCount - 1) : 0;
        if (gapY < TIDY_MIN_GAP) {
          gapY = Math.min(G, TIDY_MIN_GAP);
          var avail2 = H - 2 * my - (rowCount - 1) * gapY;
          var fac2 = totalH > 0 ? avail2 / totalH : 1;
          if (fac2 > 0 && fac2 < Infinity) {
            rows.forEach(function (row) {
              row.height *= fac2;
              row.members.forEach(function (m) { m.r.h *= fac2; });
            });
          }
        }
      }

      var y = my;
      rows.forEach(function (row) {
        row.members.forEach(function (m) { m.r.y = y; });
        y += row.height + gapY;
      });
    } else {
      var top = Infinity, bottom = -Infinity;
      rows.forEach(function (row) {
        top = Math.min(top, row.y0);
        bottom = Math.max(bottom, row.y1);
      });
      gapY = rowCount > 1 ? Math.max(0, (bottom - top - totalH) / (rowCount - 1)) : 0;
      var cy = top;
      rows.forEach(function (row) {
        row.members.forEach(function (m) { m.r.y = cy; });
        cy += row.height + gapY;
      });
    }

    // ---- 跨行边缘对齐（相近的左 / 右边缘并到同一条线）--------------------------
    var edgeTol = Math.min(TOL, Math.max(2, G / 2));
    snapEdgeClusters(
      cards.map(function (c) {
        return { value: c.r.x, apply: function (d) { c.r.x += d; } };
      }),
      edgeTol
    );
    snapEdgeClusters(
      cards.map(function (c) {
        return { value: c.r.x + c.r.w, apply: function (d) { c.r.w += d; } };
      }),
      edgeTol
    );

    // ---- 落回画布内 ------------------------------------------------------------
    cards.forEach(function (c) {
      c.r.w = Math.min(Math.max(1, c.r.w), W);
      c.r.h = Math.min(Math.max(1, c.r.h), H);
      c.r.x = clamp(c.r.x, 0, Math.max(0, W - c.r.w));
      c.r.y = clamp(c.r.y, 0, Math.max(0, H - c.r.h));
      out[c.i] = c.r;
    });

    return out;
  }

  // ---- 撤销栈 ----------------------------------------------------------------

  /// 快照式撤销栈：entries[index] = 当前状态；commit 追加（或按 coalesceKey 合并）。
  /// 合并语义：同一 coalesceKey 在窗口时间内连续 commit → 只留最后一份（连续微调 = 一步撤销）。
  function UndoStack(limit, coalesceWindowMs) {
    this.limit = limit || 100;
    this.coalesceWindowMs = coalesceWindowMs == null ? 500 : coalesceWindowMs;
    this.entries = [];
    this.index = -1;
    this.lastKey = null;
    this.lastTime = 0;
  }

  UndoStack.prototype.init = function (state) {
    this.entries = [state];
    this.index = 0;
    this.lastKey = null;
    this.lastTime = 0;
  };

  UndoStack.prototype.commit = function (state, coalesceKey, now) {
    now = now == null ? Date.now() : now;
    if (coalesceKey && coalesceKey === this.lastKey && this.index >= 0 && now - this.lastTime <= this.coalesceWindowMs) {
      this.entries[this.index] = state;
      this.lastTime = now;
      return;
    }
    this.entries = this.entries.slice(0, this.index + 1); // 新操作截断 redo 分支
    this.entries.push(state);
    if (this.entries.length > this.limit) this.entries.shift();
    this.index = this.entries.length - 1;
    this.lastKey = coalesceKey || null;
    this.lastTime = now;
  };

  UndoStack.prototype.undo = function () {
    if (this.index <= 0) return null;
    this.index--;
    this.lastKey = null;
    return this.entries[this.index];
  };

  UndoStack.prototype.redo = function () {
    if (this.index >= this.entries.length - 1) return null;
    this.index++;
    this.lastKey = null;
    return this.entries[this.index];
  };

  UndoStack.prototype.canUndo = function () {
    return this.index > 0;
  };

  UndoStack.prototype.canRedo = function () {
    return this.index >= 0 && this.index < this.entries.length - 1;
  };

  // 网格列数「自动」：按卡片数量与副屏尺寸挑列数（docs/research/10 的「网格自动密度」）。
  // 目标：单元格比例接近 3:2 的「卡片感」，同时**装得下**（每格不小于最小可读尺寸，
  // 否则 100 张卡在 4 列下会拉成一条条细带 / 溢出屏幕）。
  // 上限 16（与宿主 URL 参数的钳制一致）。纯函数：dashboard.js 只负责把结果写进 --columns。
  var AUTO_MAX_COLUMNS = 16;
  var AUTO_GAP = 16;        // 与 dashboard.css 的 .grid gap 一致
  var AUTO_PADDING = 24;    // 与 .grid padding 一致
  var AUTO_MIN_WIDTH = 96;  // 迷你卡片最小可读宽度（CSS px）
  var AUTO_MIN_HEIGHT = 64; // 迷你卡片最小可读高度（CSS px，含紧凑外壳）
  var AUTO_IDEAL_ASPECT = 1.5;

  function autoColumns(count, width, height, maxColumns) {
    var max = clamp(Math.floor(maxColumns || AUTO_MAX_COLUMNS), 1, AUTO_MAX_COLUMNS);
    var n = Math.floor(count || 0);
    if (n <= 0) return 1;
    if (!(width > 0) || !(height > 0)) return clamp(n, 1, max);

    var best = 1;
    var bestScore = Infinity;
    for (var c = 1; c <= Math.min(max, n); c++) {
      var rows = Math.ceil(n / c);
      var cellW = (width - AUTO_PADDING * 2 - AUTO_GAP * (c - 1)) / c;
      var cellH = (height - AUTO_PADDING * 2 - AUTO_GAP * (rows - 1)) / rows;
      if (cellW <= 1 || cellH <= 1) continue;

      var score = Math.abs(Math.log((cellW / cellH) / AUTO_IDEAL_ASPECT));
      if (cellW < AUTO_MIN_WIDTH) {
        score += ((AUTO_MIN_WIDTH - cellW) / AUTO_MIN_WIDTH) * 2;
      }
      if (cellH < AUTO_MIN_HEIGHT) {
        score += ((AUTO_MIN_HEIGHT - cellH) / AUTO_MIN_HEIGHT) * 2;
      }

      if (score < bestScore - 1e-9) {
        best = c;
        bestScore = score;
      }
    }

    return best;
  }

  /// 编辑模式「添加插件」：为新增卡片在自由布局画布上找一个不遮挡现有卡片的初始矩形（CSS px）。
  /// 优先从左上角按步长扫描第一个零重叠位置；画布已满时退化为重叠面积最小的位置。
  function placeNewCard(existingRects, options) {
    var opts = options || {};
    var canvasW = Math.max(1, Number(opts.width) || 1);
    var canvasH = Math.max(1, Number(opts.height) || 1);
    var minW = clamp(Number(opts.minW) || DEFAULT_MIN_WIDTH, 1, canvasW);
    var minH = clamp(Number(opts.minH) || DEFAULT_MIN_HEIGHT, 1, canvasH);
    var margin = Math.max(0, Number(opts.margin) || 0);
    var gap = Math.max(0, Number(opts.gap) || 0);

    var w = clamp(Number(opts.desiredW) || Math.round(canvasW * 0.25), minW, canvasW);
    var h = clamp(Number(opts.desiredH) || Math.round(canvasH * 0.25), minH, canvasH);
    var maxX = Math.max(0, canvasW - w);
    var maxY = Math.max(0, canvasH - h);
    var startX = clamp(margin, 0, maxX);
    var startY = clamp(margin, 0, maxY);

    var rects = (existingRects || []).filter(function (r) {
      return r && r.w > 0 && r.h > 0;
    });

    function overlapArea(x, y) {
      var area = 0;
      for (var i = 0; i < rects.length; i++) {
        var r = rects[i];
        var ox = Math.max(0, Math.min(x + w, r.x + r.w) - Math.max(x, r.x));
        var oy = Math.max(0, Math.min(y + h, r.y + r.h) - Math.max(y, r.y));
        area += ox * oy;
      }
      return area;
    }

    var stepX = Math.max(16, Math.round((w + gap) / 4));
    var stepY = Math.max(16, Math.round((h + gap) / 4));
    var xs = [];
    var ys = [];
    for (var x = startX; x < maxX; x += stepX) xs.push(x);
    if (!xs.length || xs[xs.length - 1] < maxX) xs.push(maxX);
    for (var y = startY; y < maxY; y += stepY) ys.push(y);
    if (!ys.length || ys[ys.length - 1] < maxY) ys.push(maxY);

    var best = { x: startX, y: startY, w: w, h: h };
    var bestOverlap = Infinity;
    for (var yi = 0; yi < ys.length; yi++) {
      for (var xi = 0; xi < xs.length; xi++) {
        var area = overlapArea(xs[xi], ys[yi]);
        if (area === 0) {
          return { x: xs[xi], y: ys[yi], w: w, h: h };
        }
        if (area < bestOverlap) {
          bestOverlap = area;
          best = { x: xs[xi], y: ys[yi], w: w, h: h };
        }
      }
    }

    return best;
  }

  return {
    SOURCE_PRIORITY: SOURCE_PRIORITY,
    DENSITY_PRESETS: DENSITY_PRESETS,
    DEFAULT_THRESHOLD: DEFAULT_THRESHOLD,
    DEFAULT_MIN_WIDTH: DEFAULT_MIN_WIDTH,
    DEFAULT_MIN_HEIGHT: DEFAULT_MIN_HEIGHT,
    ALIGN_MODES: ALIGN_MODES,
    clamp: clamp,
    bbox: bbox,
    gridLinePositions: gridLinePositions,
    collectCandidates: collectCandidates,
    solveAxisSnap: solveAxisSnap,
    solveSpacingAxis: solveSpacingAxis,
    snapMove: snapMove,
    snapResize: snapResize,
    constrainMove: constrainMove,
    constrainResize: constrainResize,
    resizeFloor: resizeFloor,
    placeMove: placeMove,
    placeResize: placeResize,
    placeNewCard: placeNewCard,
    alignRects: alignRects,
    matchSize: matchSize,
    distributeRects: distributeRects,
    autoColumns: autoColumns,
    tidyLayout: tidyLayout,
    UndoStack: UndoStack,
  };
});
