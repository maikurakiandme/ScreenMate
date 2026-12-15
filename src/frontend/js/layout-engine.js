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
    placeMove: placeMove,
    placeResize: placeResize,
    alignRects: alignRects,
    matchSize: matchSize,
    distributeRects: distributeRects,
    autoColumns: autoColumns,
    UndoStack: UndoStack,
  };
});
