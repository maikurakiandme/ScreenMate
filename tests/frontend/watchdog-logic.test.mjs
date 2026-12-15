// 帧时间看门狗纯逻辑单测（docs/research/10 P2）。
import test from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const require = createRequire(import.meta.url);
const logic = require(path.join(root, "src/frontend/js/watchdog-logic.js"));

test("连续 2 个坏窗口降一级；最多降到 3 级", () => {
  const state = logic.createState(16.7);
  assert.equal(logic.evaluate(state, 8.3, 50), "none");
  assert.equal(logic.evaluate(state, 8.3, 50), "degrade");
  assert.equal(state.degradeLevel, 1);

  for (let i = 0; i < 10; i++) {
    logic.evaluate(state, 8.3, 50);
  }

  assert.equal(state.degradeLevel, logic.MAX_DEGRADE);
});

test("60Hz 的 16.7ms 不误判为卡顿（名义帧间隔跟随 p50）", () => {
  const state = logic.createState(16.7);
  for (let i = 0; i < 5; i++) {
    assert.equal(logic.evaluate(state, 16.7, 20), "none");
  }

  assert.equal(state.degradeLevel, 0);
  assert.ok(state.nominalMs > 16 && state.nominalMs < 17);
});

test("60Hz 下持续 35ms 会降级", () => {
  const state = logic.createState(16.7);
  logic.evaluate(state, 16.7, 35);
  assert.equal(state.degradeLevel, 0);
  assert.equal(logic.evaluate(state, 16.7, 35), "degrade");
  assert.equal(state.degradeLevel, 1);
});

test("恢复需要连续 8 个好窗口；中间窗口清零计数", () => {
  const state = logic.createState(16.7);
  state.degradeLevel = 2;
  state.nominalMs = 16.7;

  for (let i = 0; i < 7; i++) {
    assert.equal(logic.evaluate(state, 16.7, 16.7), "none");
  }

  // 一个中间态窗口（既不坏也不好）→ 好窗口计数清零。
  assert.equal(logic.evaluate(state, 16.7, 25), "none");
  for (let i = 0; i < 7; i++) {
    assert.equal(logic.evaluate(state, 16.7, 16.7), "none");
  }

  assert.equal(logic.evaluate(state, 16.7, 16.7), "recover");
  assert.equal(state.degradeLevel, 1);
});

test("120Hz 下名义帧间隔会收敛到 8.3ms 附近，阈值随之收紧", () => {
  const state = logic.createState(16.7);
  for (let i = 0; i < 30; i++) {
    logic.evaluate(state, 8.3, 8.5);
  }

  assert.ok(state.nominalMs < 9.5, `nominal=${state.nominalMs}`);
  const limits = logic.thresholds(state);
  assert.equal(limits.bad, 22);
  assert.ok(limits.good <= 12.1);
});
