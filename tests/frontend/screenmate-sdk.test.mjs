// SDK v2 契约测试（docs/research/10-scale-to-100-plugins.md §3）：
// 单监听、微任务批量、结果分发、错误拒绝、scoped 带 pluginId。
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const sdkSource = fs.readFileSync(path.join(root, "src/frontend/js/screenmate.js"), "utf8");

function createSandbox() {
  let messageHandler = null;
  const posted = [];

  const webview = {
    addEventListener(type, fn) {
      if (type === "message") messageHandler = fn;
    },
    postMessage(payload) {
      posted.push(payload);
    },
  };

  const sandbox = {
    console,
    setTimeout,
    clearTimeout,
    Promise,
    chrome: { webview },
    document: {
      addEventListener() {},
    },
  };
  sandbox.window = sandbox;
  sandbox.globalThis = sandbox;

  vm.runInNewContext(sdkSource, sandbox, { filename: "screenmate.js" });

  function receive(data) {
    assert.ok(messageHandler, "SDK 没有注册 message 监听");
    messageHandler({ data });
  }

  return { sandbox, posted, receive };
}

test("同一微任务内的多个 call 合并成一条 bridge.batch", async () => {
  const { sandbox, posted, receive } = createSandbox();
  const a = sandbox.ScreenMate.bridge.call("time.now", {});
  const b = sandbox.ScreenMate.bridge.scoped("clock").call("settings.get", {});
  await Promise.resolve();

  assert.equal(posted.length, 1);
  assert.equal(posted[0].type, "bridge.batch");
  assert.equal(posted[0].calls.length, 2);
  assert.equal(posted[0].calls[0].method, "time.now");
  assert.equal(posted[0].calls[1].params.pluginId, "clock");

  const [first, second] = posted[0].calls;
  receive({
    type: "bridge.results",
    results: [
      { id: first.id, payload: "now" },
      { id: second.id, payload: { format24h: true } },
    ],
  });

  assert.equal(await a, "now");
  assert.deepEqual(await b, { format24h: true });
});

test("错误结果拒绝对应 Promise，其余调用不受影响", async () => {
  const { sandbox, posted, receive } = createSandbox();
  const ok = sandbox.ScreenMate.bridge.call("time.now", {});
  const bad = sandbox.ScreenMate.bridge.call("nope", {});
  await Promise.resolve();

  const calls = posted[0].calls;
  receive({
    type: "bridge.results",
    results: [
      { id: calls[0].id, payload: "now" },
      { id: calls[1].id, error: "宿主未实现方法：nope" },
    ],
  });

  assert.equal(await ok, "now");
  await assert.rejects(() => bad, /未实现方法/);
});

test("单次回包（{id,payload}）仍能命中，未知消息被忽略", async () => {
  const { sandbox, posted, receive } = createSandbox();
  const pending = sandbox.ScreenMate.bridge.call("time.now", {});
  await Promise.resolve();

  receive({ id: "unrelated", payload: 1 });
  receive({ id: posted[0].calls[0].id, payload: "now" });

  assert.equal(await pending, "now");
});

test("事件订阅按类型派发且异常不打断后续监听", async () => {
  const { sandbox, receive } = createSandbox();
  const seen = [];
  sandbox.ScreenMate.on("theme", () => {
    throw new Error("boom");
  });
  sandbox.ScreenMate.on("theme", (payload) => seen.push(payload));
  sandbox.ScreenMate.on("other", (payload) => seen.push(payload));

  receive({ type: "theme", payload: { accent: "#fff" } });
  receive({ type: "other", payload: 1 });

  assert.deepEqual(seen, [{ accent: "#fff" }, 1]);
});
