// 布局引擎单测（Node 内置 test runner）：node --test tests/frontend/
import { test } from "node:test";
import assert from "node:assert/strict";
import engine from "../../src/frontend/js/layout-engine.js";

const W = 1920;
const H = 1080;

function rect(x, y, w, h) {
  return { x, y, w, h };
}

// ---- 网格线 ----------------------------------------------------------------

test("gridLinePositions 含 0 与满幅两端，均分", () => {
  assert.deepEqual(engine.gridLinePositions(4, 1000), [0, 250, 500, 750, 1000]);
  assert.deepEqual(engine.gridLinePositions(24, 1920), [
    0, 80, 160, 240, 320, 400, 480, 560, 640, 720, 800, 880,
    960, 1040, 1120, 1200, 1280, 1360, 1440, 1520, 1600, 1680, 1760, 1840, 1920,
  ]);
});

test("gridLinePositions 容错：0/负数/小数列数", () => {
  assert.equal(engine.gridLinePositions(0, 100).length, 2); // 至少 0 与 100 两端
  assert.equal(engine.gridLinePositions(-3, 100).length, 2);
  assert.equal(engine.gridLinePositions(2.7, 90).length, 3); // floor(2.7)=2 → 2 段 3 线
});

// ---- 候选线 ----------------------------------------------------------------

test("collectCandidates：对象锚点 + 屏幕 + 网格，重复线合并", () => {
  // 第二张卡片与屏幕右缘重合（模拟壁纸铺满的边缘），应合并成一条（object 优先保留）
  const rects = [rect(100, 100, 200, 100), rect(1700, 100, 220, 100)];
  const cands = engine.collectCandidates(rects, {
    width: W,
    height: H,
    grid: { columns: 4, rows: 2 },
  });

  const xs = cands.x.map((c) => c.value);
  // 对象锚点：100/200/300、1700/1810/1920；屏幕：0/960/1920；网格：0/480/960/1440/1920
  assert.ok(xs.includes(100) && xs.includes(200) && xs.includes(300));
  assert.ok(xs.includes(1700) && xs.includes(1810));
  assert.ok(xs.includes(960) && xs.includes(480) && xs.includes(1440));
  // 1920 出现三次（对象右缘 + 屏幕 + 网格），只留一条
  const at1920 = cands.x.filter((c) => Math.abs(c.value - 1920) < 0.5);
  assert.equal(at1920.length, 1);
  assert.equal(at1920[0].source, "object"); // 来源优先级 object > screen > grid
});

test("collectCandidates：grid 为 null 时不产网格线", () => {
  const cands = engine.collectCandidates([], { width: W, height: H, grid: null });
  assert.ok(cands.x.every((c) => c.source !== "grid"));
  assert.equal(cands.x.length, 3); // 只有屏幕 0 / 960 / 1920
});

test("collectCandidates：零尺寸元素不产生候选", () => {
  const cands = engine.collectCandidates([rect(50, 50, 0, 100)], { width: W, height: H, grid: null });
  assert.ok(cands.x.every((c) => c.value !== 50));
});

// ---- 线吸附 ----------------------------------------------------------------

test("solveAxisSnap：阈值内命中最小距离", () => {
  const cand = [{ value: 100, source: "grid" }, { value: 200, source: "grid" }];
  const hit = engine.solveAxisSnap([195, 250, 300], cand, 6);
  assert.equal(hit.guide, 200); // 锚点 195 距 200 是 5px，在阈值内
  assert.equal(hit.delta, 5);
  assert.equal(hit.distance, 5);
});

test("solveAxisSnap：阈值外不命中", () => {
  const cand = [{ value: 100, source: "grid" }];
  assert.equal(engine.solveAxisSnap([195, 250, 300], cand, 6), null);
});

test("solveAxisSnap：距离并列时来源优先级 object > screen > grid", () => {
  const cand = [
    { value: 98, source: "grid" },
    { value: 102, source: "object" },
    { value: 98, source: "screen" }, // 与 grid 同距离（都是 2px），screen 胜
  ];
  const hit = engine.solveAxisSnap([100], cand, 6);
  assert.equal(hit.source, "object"); // 102 距 100 也是 2px，并列 → object 最高
});

test("solveAxisSnap：距离更小者胜过来源优先级", () => {
  const cand = [
    { value: 104, source: "object" },
    { value: 101, source: "grid" },
  ];
  const hit = engine.solveAxisSnap([100], cand, 6);
  assert.equal(hit.source, "grid"); // 1px < 4px
});

test("snapMove 两轴独立求解：x 命中 y 不命中", () => {
  // x：左缘 95 距对象左缘 100 是 5px → 命中；y：锚点 400/450/500 附近无线 → 不命中
  const moving = rect(95, 400, 200, 100);
  const rects = [rect(100, 900, 100, 100)];
  const cands = engine.collectCandidates(rects, { width: W, height: H, grid: null });
  const snap = engine.snapMove(moving, rects, cands, 6);
  assert.equal(snap.x.guide, 100);
  assert.equal(snap.x.delta, 5);
  assert.equal(snap.y, null);
});

// ---- 等距吸附 ----------------------------------------------------------------

test("solveSpacingAxis：左右邻居几乎等距时吸附", () => {
  // [pred 右缘 200] gap 50 [moving 250..350] gap 58 [succ 左缘 408] → 修正 +4 → 两边都是 54
  const moving = rect(250, 100, 100, 100);
  const rects = [rect(100, 100, 100, 100), rect(408, 100, 100, 100)];
  const s = engine.solveSpacingAxis(moving, rects, 6, "x");
  assert.ok(s);
  assert.ok(Math.abs(s.delta - 4) < 0.001);
  assert.ok(Math.abs(s.targetGap - 54) < 0.001);
});

test("solveSpacingAxis：修正量超阈值不吸（间距差 = 2×修正量）", () => {
  // gap 50 vs 64 → delta 7 > 6 → 不吸
  const moving = rect(250, 100, 100, 100);
  const rects = [rect(100, 100, 100, 100), rect(414, 100, 100, 100)];
  assert.equal(engine.solveSpacingAxis(moving, rects, 6, "x"), null);
});

test("solveSpacingAxis：间距差超阈值不吸", () => {
  const moving = rect(250, 100, 100, 100);
  const rects = [rect(100, 100, 100, 100), rect(500, 100, 100, 100)]; // gap 50 vs 150
  assert.equal(engine.solveSpacingAxis(moving, rects, 6, "x"), null);
});

test("solveSpacingAxis：无邻居/单侧邻居不吸", () => {
  const moving = rect(250, 100, 100, 100);
  assert.equal(engine.solveSpacingAxis(moving, [], 6, "x"), null);
  assert.equal(engine.solveSpacingAxis(moving, [rect(100, 100, 100, 100)], 6, "x"), null);
});

test("solveSpacingAxis：不同排（垂直不重叠）的元素不算邻居", () => {
  const moving = rect(250, 100, 100, 100);
  const rects = [rect(100, 500, 100, 100), rect(384, 500, 100, 100)];
  assert.equal(engine.solveSpacingAxis(moving, rects, 6, "x"), null);
});

test("snapMove：等距修正量小于线吸附时等距取胜", () => {
  // pred 右缘 148 / succ 左缘 450（gap 100 / 102 → 等距修正 +1）；
  // 另一下排卡片给出 x 候选线 244（左缘距 moving 左缘 248 是 4px → 线吸附修正 -4）。
  // |+1| < |-4| → 等距胜。
  const moving = rect(248, 100, 100, 100);
  const rects = [rect(48, 100, 100, 100), rect(450, 100, 100, 100), rect(244, 500, 100, 100)];
  const cands = engine.collectCandidates(rects, { width: W, height: H, grid: null });
  const snap = engine.snapMove(moving, rects, cands, 6);
  assert.equal(snap.x.kind, "spacing");
  assert.equal(snap.x.delta, 1);
});

test("snapMove：线吸附修正量更小时线取胜", () => {
  // 同上但下排卡片候选线 246（距离 2px → 修正 -2）；等距修正仍是 +1 → 等距仍胜。
  // 把等距拉开：succ 左缘 456（gap 108 → delta +4）→ 线（2px）胜。
  const moving = rect(248, 100, 100, 100);
  const rects = [rect(48, 100, 100, 100), rect(456, 100, 100, 100), rect(246, 500, 100, 100)];
  const cands = engine.collectCandidates(rects, { width: W, height: H, grid: null });
  const snap = engine.snapMove(moving, rects, cands, 6);
  assert.equal(snap.x.kind, "line");
  assert.equal(snap.x.guide, 246);
});

test("snapMove：等距命中时 kind=spacing 且带间距数据", () => {
  // [pred 右缘 200] gap 50 [moving 250..350] gap 58 [succ 左缘 408]，四周无线可吸
  const moving = rect(250, 100, 100, 100);
  const rects = [rect(100, 100, 100, 100), rect(408, 100, 100, 100)];
  const cands = engine.collectCandidates(rects, { width: W, height: H, grid: null });
  const snap = engine.snapMove(moving, rects, cands, 6);
  assert.equal(snap.x.kind, "spacing");
  assert.ok(Math.abs(snap.x.delta - 4) < 0.001);
  assert.ok(Math.abs(snap.x.targetGap - 54) < 0.001);
});

// ---- 缩放吸附 ----------------------------------------------------------------

test("snapResize：只让被拖边贴线（中心不是锚点）", () => {
  // 右缘 355 → 距对象线 360 是 5px 命中；左缘/中心不参与
  const moving = rect(100, 100, 255, 100);
  const rects = [rect(0, 400, 360, 100)];
  const cands = engine.collectCandidates(rects, { width: W, height: H, grid: null });
  const snap = engine.snapResize(moving, cands, 6);
  assert.equal(snap.x.guide, 360);
  assert.equal(snap.x.delta, 5);
});

// ---- 约束与落点 --------------------------------------------------------------

test("resizeFloor：声明了 minSize 就以声明为准（自适应内容靠它解锁更小档位）", () => {
  // 内容自然高度 574 的自适应插件（天气）声明 80 → 下限 80，不被自然高度锁死
  assert.equal(engine.resizeFloor(80, 574, 60), 80);
  // 声明比内容高也按声明（插件自认的可用下限）
  assert.equal(engine.resizeFloor(160, 120, 60), 160);
});

test("resizeFloor：没声明 minSize 才用内容自然高度兜底", () => {
  assert.equal(engine.resizeFloor(0, 300, 60), 300);
  assert.equal(engine.resizeFloor(0, 0, 60), 60);
});

test("resizeFloor：绝对下限恒在最外", () => {
  assert.equal(engine.resizeFloor(20, 20, 60), 60);
  assert.equal(engine.resizeFloor(0, 10, 60), 60);
});

test("constrainMove：位置夹在画布内、尺寸不变", () => {
  const r = engine.constrainMove(rect(-50, 2000, 300, 200), { width: W, height: H });
  assert.deepEqual(r, rect(0, H - 200, 300, 200));
});

test("constrainResize：最小尺寸与画布剩余夹紧", () => {
  const r = engine.constrainResize(rect(1800, 900, 400, 400), {
    width: W,
    height: H,
    minWidth: 80,
    minHeight: 60,
  });
  assert.equal(r.w, W - 1800); // 120
  assert.equal(r.h, H - 900); // 180
  const min = engine.constrainResize(rect(0, 0, 10, 10), { width: W, height: H, minWidth: 80, minHeight: 60 });
  assert.deepEqual(min, rect(0, 0, 80, 60));
});

test("placeMove：吸附结果越界被否决（保持 clamp 后位置）", () => {
  // 右缘 1918 距屏幕右缘 1920 是 2px → 吸过去会让 x=1720+w?…构造：吸附目标在画布外
  const moving = rect(1710, 100, 200, 100); // 右缘 1910
  // 对象线 1922（画布外）：右缘吸上后 x=1722，1722+200=1922 > W → 否决
  const cands = engine.collectCandidates([rect(1922, 0, 1, 1)], { width: W, height: H, grid: null });
  const res = engine.placeMove(moving, [], cands, {
    width: W,
    height: H,
    minWidth: 80,
    minHeight: 60,
  });
  assert.equal(res.rect.x, 1710); // 吸附被否决
  assert.equal(res.x, null);
});

test("placeMove：snapEnabled=false 时不吸附", () => {
  const cands = engine.collectCandidates([], { width: W, height: H, grid: { columns: 4, rows: 2 } });
  const res = engine.placeMove(rect(95, 100, 200, 100), [], cands, {
    width: W,
    height: H,
    snapEnabled: false,
  });
  assert.equal(res.rect.x, 95);
  assert.equal(res.x, null);
  assert.equal(res.y, null);
});

test("placeMove：吸附生效时位置落到候选线上", () => {
  const cands = engine.collectCandidates([], { width: W, height: H, grid: { columns: 12, rows: 6 } });
  // 12 列 → 线距 160；moving 左缘 157 → 吸到 160
  const res = engine.placeMove(rect(157, 300, 200, 100), [], cands, {
    width: W,
    height: H,
    snapEnabled: true,
  });
  assert.equal(res.rect.x, 160);
  assert.equal(res.x.kind, "line");
});

test("placeResize：吸收到最小尺寸以下被否决", () => {
  // 右缘 82，对象线 60 → delta=-22 → w=60-22=?构造：左上 40，宽 42（右缘 82）
  const moving = rect(40, 40, 42, 100); // 低于最小宽度 80，先被 constrainResize 拉回 80
  const cands = engine.collectCandidates([rect(0, 500, 50, 100)], { width: W, height: H, grid: null });
  const res = engine.placeResize(moving, [], cands, {
    width: W,
    height: H,
    minWidth: 80,
    minHeight: 60,
  });
  assert.equal(res.rect.w, 80); // 先 clamp 到最小宽度
  assert.equal(res.rect.x, 40); // 左上不动
});

test("placeResize：吸附生效", () => {
  // 右缘 358 → 对象线 360 吸上 → w = 260
  const moving = rect(100, 100, 258, 100);
  const cands = engine.collectCandidates([rect(0, 500, 360, 100)], { width: W, height: H, grid: null });
  const res = engine.placeResize(moving, [], cands, {
    width: W,
    height: H,
    minWidth: 80,
    minHeight: 60,
    snapEnabled: true,
  });
  assert.equal(res.rect.w, 260);
  assert.equal(res.x.guide, 360);
});

// ---- 对齐 / 分布 -------------------------------------------------------------

test("alignRects：六种模式对齐到选区包围盒", () => {
  const rects = [rect(0, 0, 100, 50), rect(200, 100, 50, 100)];
  const left = engine.alignRects(rects, "left");
  assert.equal(left[0].x, 0);
  assert.equal(left[1].x, 0);
  assert.equal(left[1].w, 50); // 尺寸不变

  const right = engine.alignRects(rects, "right");
  assert.equal(right[0].x, 150); // 包围盒右缘 250
  assert.equal(right[1].x, 200);

  const cx = engine.alignRects(rects, "centerX");
  assert.equal(cx[0].x, 75); // 中心 125
  assert.equal(cx[1].x, 100);

  const top = engine.alignRects(rects, "top");
  assert.equal(top[1].y, 0);

  const cy = engine.alignRects(rects, "centerY");
  assert.equal(cy[0].y, 75); // 包围盒中心 y=100，h=50 → y=75
  assert.equal(cy[1].y, 50); // h=100 → y=50

  const bottom = engine.alignRects(rects, "bottom");
  assert.equal(bottom[0].y, 150); // 包围盒下缘 200
  assert.equal(bottom[1].y, 100);
});

test("alignRects：未知模式抛错", () => {
  assert.throws(() => engine.alignRects([rect(0, 0, 1, 1)], "diagonal"));
});

test("matchSize：全体 = key 的尺寸，中心不动", () => {
  const rects = [rect(0, 0, 100, 100), rect(300, 300, 50, 50)];
  const out = engine.matchSize(rects, 0, "x"); // 等宽到 100
  assert.equal(out[1].w, 100);
  assert.equal(out[1].x, 275); // 中心 325 不变
  assert.equal(out[1].h, 50);

  const outY = engine.matchSize(rects, 0, "y"); // 等高到 100
  assert.equal(outY[1].h, 100);
  assert.equal(outY[1].y, 275);
});

test("distributeRects：首尾不动、中间等间距", () => {
  // x: [0..100] [120..170] [400..500] → span 500 - 250 = 250，used=250，gap=(500-250)/2=125
  const rects = [rect(0, 0, 100, 10), rect(120, 0, 50, 10), rect(400, 0, 100, 10)];
  const out = engine.distributeRects(rects, "x");
  assert.equal(out[0].x, 0);
  assert.equal(out[2].x, 400);
  assert.equal(out[1].x, 225); // 100 + 125
});

test("distributeRects：少于 3 个原样返回（副本）", () => {
  const rects = [rect(1, 2, 3, 4), rect(5, 6, 7, 8)];
  const out = engine.distributeRects(rects, "x");
  assert.deepEqual(out, rects);
  assert.notEqual(out[0], rects[0]);
});

test("distributeRects：垂直方向同理", () => {
  const rects = [rect(0, 0, 10, 100), rect(0, 120, 10, 50), rect(0, 400, 10, 100)];
  const out = engine.distributeRects(rects, "y");
  assert.equal(out[1].y, 225);
  assert.equal(out[0].y, 0);
  assert.equal(out[2].y, 400);
});

// ---- 撤销栈 ----------------------------------------------------------------

test("UndoStack：init / commit / undo / redo 基本流", () => {
  const s = new engine.UndoStack();
  s.init("s0");
  s.commit("s1");
  s.commit("s2");
  assert.equal(s.undo(), "s1");
  assert.equal(s.undo(), "s0");
  assert.equal(s.undo(), null); // 到底了
  assert.equal(s.redo(), "s1");
  assert.equal(s.redo(), "s2");
  assert.equal(s.redo(), null);
});

test("UndoStack：同 coalesceKey 窗口内合并成一步", () => {
  const s = new engine.UndoStack(100, 500);
  s.init("s0");
  s.commit("n1", "nudge", 1000);
  s.commit("n2", "nudge", 1200); // 窗口内 → 合并
  s.commit("n3", "nudge", 1400); // 仍算同一组（以最近一次计）
  assert.equal(s.undo(), "s0"); // 一步回到起点
  assert.equal(s.redo(), "n3"); // redo 直接到合并后的状态
});

test("UndoStack：超出窗口 / 换 key 不合并", () => {
  const s = new engine.UndoStack(100, 500);
  s.init("s0");
  s.commit("n1", "nudge", 1000);
  s.commit("n2", "nudge", 2000); // 超窗 → 新步骤
  assert.equal(s.undo(), "n1");
  s.redo();
  s.commit("d1", "drag", 2500); // 换 key → 新步骤
  assert.equal(s.undo(), "n2");
});

test("UndoStack：新操作截断 redo 分支", () => {
  const s = new engine.UndoStack();
  s.init("s0");
  s.commit("s1");
  s.commit("s2");
  s.undo(); // 回到 s1
  s.commit("s3");
  assert.equal(s.canRedo(), false);
  assert.equal(s.undo(), "s1");
});

test("UndoStack：超过上限丢最旧", () => {
  const s = new engine.UndoStack(3);
  s.init("s0");
  s.commit("s1");
  s.commit("s2");
  s.commit("s3"); // [s0,s1,s2,s3] → 丢 s0
  assert.equal(s.undo(), "s2");
  assert.equal(s.undo(), "s1");
  assert.equal(s.undo(), null); // s0 已被丢弃
});

test("UndoStack：canUndo / canRedo 边界", () => {
  const s = new engine.UndoStack();
  assert.equal(s.canUndo(), false);
  assert.equal(s.canRedo(), false);
  s.init("s0");
  assert.equal(s.canUndo(), false);
  assert.equal(s.canRedo(), false);
  s.commit("s1");
  assert.equal(s.canUndo(), true);
});

// ---- 网格列数「自动」--------------------------------------------------------

test("autoColumns：4 张卡 16:9 → 2 列（2×2 最顺眼）", () => {
  assert.equal(engine.autoColumns(4, 1920, 1080), 2);
});

test("autoColumns：卡片多时列数变多，且每格不小于最小可读尺寸", () => {
  assert.equal(engine.autoColumns(12, 1920, 1080), 4); // 4 列 × 3 行
  assert.equal(engine.autoColumns(20, 3840, 1080), 7); // 7 列 × 3 行（比旧的 6 列更接近卡片比例）
  assert.equal(engine.autoColumns(64, 1920, 1080), 9);

  // 100 张卡：自动密度让卡片装得下（1440×900 逻辑屏 → 11 列 × 10 行，格约 112×71）。
  assert.equal(engine.autoColumns(100, 1440, 900), 11);
  assert.equal(engine.autoColumns(100, 1920, 1080), 12);
  assert.ok(engine.autoColumns(200, 3840, 2160) <= 16);
});

test("autoColumns：竖屏副屏倾向更少的列", () => {
  assert.equal(engine.autoColumns(4, 1080, 1920), 1);
});

test("autoColumns：容错（0 张卡 / 坏尺寸 / 上限）", () => {
  assert.equal(engine.autoColumns(0, 1920, 1080), 1);
  assert.equal(engine.autoColumns(3, 0, 0), 3); // 尺寸没得算 → 卡片数当列数（封顶）
  assert.equal(engine.autoColumns(3, 0, 0, 2), 2);
  assert.equal(engine.autoColumns(3, 1920, 1080, 1), 1);
});

// ---- 自动整理（tidyLayout）--------------------------------------------------

test("tidyLayout：歪歪扭扭的几行整理后外边距与间距统一、列对齐", () => {
  // 1920×1080：顶栏 + 两行各两张；边距 18/22/20/26、间距 8/19/12 各不相同。
  const rects = [
    rect(18, 20, 1884, 180),          // 顶栏
    rect(18, 212, 931, 300),          // 第二行左
    rect(969, 216, 932, 296),         // 第二行右（y 差 4px、高差 4px）
    rect(22, 526, 930, 530),          // 第三行左（x 差 4px）
    rect(968, 526, 930, 530),         // 第三行右
  ];
  const out = engine.tidyLayout(rects, { width: 1920, height: 1080 });

  // 四边外边距相等
  const minX = Math.min(...out.map((r) => r.x));
  const maxX = Math.max(...out.map((r) => r.x + r.w));
  const minY = Math.min(...out.map((r) => r.y));
  const maxY = Math.max(...out.map((r) => r.y + r.h));
  const mLeft = minX, mRight = 1920 - maxX, mTop = minY, mBottom = 1080 - maxY;
  assert.ok(Math.abs(mLeft - mRight) < 0.01, `左右边距不等：${mLeft} / ${mRight}`);
  assert.ok(Math.abs(mTop - mBottom) < 0.01, `上下边距不等：${mTop} / ${mBottom}`);

  // 行内两张卡片顶对齐、等高、左右边与列对齐
  assert.ok(Math.abs(out[1].y - out[2].y) < 0.01);
  assert.ok(Math.abs(out[3].y - out[4].y) < 0.01);
  assert.ok(Math.abs(out[1].x - out[3].x) < 0.01, "左列未对齐");
  assert.ok(Math.abs((out[2].x + out[2].w) - (out[4].x + out[4].w)) < 0.01, "右列未对齐");
  assert.ok(Math.abs(out[1].x + out[1].w - (out[2].x - 16)) < 0.5, "行内间距应为 16");
  assert.ok(Math.abs(out[3].x + out[3].w - (out[4].x - 16)) < 0.5, "行内间距应为 16");
  // 行间距一致
  const rowGap1 = out[1].y - (out[0].y + out[0].h);
  const rowGap2 = out[3].y - (out[1].y + out[1].h);
  assert.ok(Math.abs(rowGap1 - rowGap2) < 0.01, `行间距不等：${rowGap1} / ${rowGap2}`);
});

test("tidyLayout：浮层（与其它卡片重叠）保持原位", () => {
  const rects = [
    rect(18, 20, 1884, 140),
    rect(18, 168, 931, 192),
    rect(969, 172, 932, 188),
    rect(700, 200, 400, 300), // 浮在中间、压住两张卡
  ];
  const out = engine.tidyLayout(rects, { width: 1920, height: 1080 });

  assert.deepEqual(out[3], rects[3]);      // 浮层原样不动
  assert.notDeepEqual(out[1], rects[1]);   // 其余卡片仍被整理
});

test("tidyLayout：未铺满屏幕的布局不强行撑满，只拉平行内间距", () => {
  // 左上角一小块区域（宽高都远不到屏幕的 75%）
  const rects = [
    rect(100, 100, 200, 100),
    rect(320, 104, 200, 96),
    rect(104, 230, 200, 100),
  ];
  const out = engine.tidyLayout(rects, { width: 1920, height: 1080 });

  // 整体范围基本保持（不拉伸到全屏）
  const box = engine.bbox(out);
  assert.ok(box.x <= 110 && box.y <= 110);
  assert.ok(box.w < 500 && box.h < 300);
  // 第一行两张：x 对齐留原位置，间距相同；行内顶对齐
  assert.ok(Math.abs(out[0].y - out[1].y) < 0.01);
  // 第三行与第一行左缘对齐（都在 100~110 附近），不被拉到屏幕边缘
  assert.ok(Math.abs(out[2].x - out[0].x) < 0.01);
  assert.ok(out[2].x >= 99 && out[2].x <= 110);
});

test("tidyLayout：少于两张卡片 / 零尺寸卡片原样返回", () => {
  const single = [rect(10, 10, 100, 100)];
  assert.deepEqual(engine.tidyLayout(single, { width: 1920, height: 1080 }), single);
  assert.deepEqual(engine.tidyLayout([], { width: 1920, height: 1080 }), []);
  const zero = [rect(10, 10, 0, 100), rect(20, 20, 100, 100)];
  assert.deepEqual(engine.tidyLayout(zero, { width: 1920, height: 1080 }), zero);
});

test("tidyLayout：不修改输入，返回同序结果", () => {
  const rects = [rect(18, 20, 1884, 140), rect(18, 168, 931, 192), rect(969, 172, 932, 188)];
  const snapshot = JSON.parse(JSON.stringify(rects));
  const out = engine.tidyLayout(rects, { width: 1920, height: 1080 });

  assert.deepEqual(rects, snapshot);
  assert.equal(out.length, rects.length);
  assert.ok(out[1].x < out[2].x); // 顺序不变
});

test("tidyLayout：显式指定 margin / gap 时按指定值排版", () => {
  const rects = [
    rect(18, 20, 1884, 140),
    rect(18, 168, 931, 192),
    rect(969, 172, 932, 188),
  ];
  const out = engine.tidyLayout(rects, { width: 1920, height: 1080, margin: 24, gap: 24 });

  assert.ok(Math.abs(out[0].x - 24) < 0.01);
  assert.ok(Math.abs((1920 - (out[0].x + out[0].w)) - 24) < 0.01);
  assert.ok(Math.abs(out[1].x + out[1].w - (out[2].x - 24)) < 0.5);
});

// ---- 编辑模式新增卡片初始落位 ------------------------------------------------

test("placeNewCard：空画布时落在左上角边距处", () => {
  const placed = engine.placeNewCard([], {
    width: W,
    height: H,
    desiredW: 400,
    desiredH: 300,
    minW: 120,
    minH: 80,
    margin: 24,
    gap: 16,
  });
  assert.deepEqual(placed, { x: 24, y: 24, w: 400, h: 300 });
});

test("placeNewCard：避开已有卡片，找到首个零重叠位置", () => {
  const existing = [rect(24, 24, 400, 300)];
  const placed = engine.placeNewCard(existing, {
    width: W,
    height: H,
    desiredW: 400,
    desiredH: 300,
    minW: 120,
    minH: 80,
    margin: 24,
    gap: 16,
  });
  const overlapX = Math.max(0, Math.min(placed.x + placed.w, 424) - Math.max(placed.x, 24));
  const overlapY = Math.max(0, Math.min(placed.y + placed.h, 324) - Math.max(placed.y, 24));
  assert.equal(overlapX * overlapY, 0);
  assert.ok(placed.x >= 0 && placed.x + placed.w <= W);
  assert.ok(placed.y >= 0 && placed.y + placed.h <= H);
});

test("placeNewCard：画布已满时仍夹在画布内并满足最小尺寸", () => {
  const existing = [rect(0, 0, W, H)];
  const placed = engine.placeNewCard(existing, {
    width: W,
    height: H,
    desiredW: 50,
    desiredH: 40,
    minW: 160,
    minH: 120,
    margin: 24,
    gap: 16,
  });
  assert.equal(placed.w, 160);
  assert.equal(placed.h, 120);
  assert.ok(placed.x >= 0 && placed.x + placed.w <= W);
  assert.ok(placed.y >= 0 && placed.y + placed.h <= H);
});

test("placeNewCard：期望尺寸超过画布时夹回画布边界", () => {
  const placed = engine.placeNewCard([], {
    width: 800,
    height: 600,
    desiredW: 1200,
    desiredH: 900,
    minW: 120,
    minH: 80,
    margin: 24,
    gap: 16,
  });
  assert.equal(placed.w, 800);
  assert.equal(placed.h, 600);
  assert.equal(placed.x, 0);
  assert.equal(placed.y, 0);
});
