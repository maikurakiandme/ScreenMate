// 每日一句（示例插件）：演示「net.fetch + 本地缓存 + 优雅降级」。
//
// 看点：
//   · 网络请求走宿主 net.fetch（权限 "net"），插件自己不发请求；
//   · 拉不到就显示上次缓存 / 提示语——副屏不能因为断网就空着或报错；
//   · 同一天只拉一次（缓存按天存），别每次刷新都打扰接口。
(function () {
  let timer = null;
  let loading = false;

  const API = "https://v1.hitokoto.cn/?c=d&c=i&c=k&m=1&encode=json";
  const CACHE_KEY = "screenmate-daily-quote";

  function today() {
    const now = new Date();
    const m = now.getMonth() + 1;
    const d = now.getDate();
    return now.getFullYear() + "-" + (m < 10 ? "0" : "") + m + "-" + (d < 10 ? "0" : "") + d;
  }

  function readCache() {
    try {
      const raw = window.localStorage.getItem(CACHE_KEY);
      return raw ? JSON.parse(raw) : null;
    } catch (err) {
      return null;
    }
  }

  function writeCache(data) {
    try {
      window.localStorage.setItem(CACHE_KEY, JSON.stringify(data));
    } catch (err) {
      // 缓存写不进去不影响显示。
    }
  }

  async function fetchQuote(ctx) {
    const response = await ctx.bridge.call("net.fetch", { url: API, method: "GET", timeoutMs: 12000 });
    if (!response || !response.ok) {
      throw new Error((response && response.error) || "请求失败");
    }

    const data = JSON.parse(response.body);
    const text = (data && (data.hitokoto || data.content || data.data)) || "";
    if (!text) {
      throw new Error("返回内容里没有句子");
    }

    return { text: text, from: data.from || "", date: today() };
  }

  function render(el, quote, errorText) {
    if (quote) {
      el.querySelector(".dq-text").textContent = quote.text;
      el.querySelector(".dq-from").textContent = quote.from ? "—— " + quote.from : "";
      el.querySelector(".dq-error").style.display = "none";
      return;
    }

    el.querySelector(".dq-text").textContent = "（暂时取不到句子）";
    el.querySelector(".dq-from").textContent = "";
    el.querySelector(".dq-error").textContent = errorText || "";
    el.querySelector(".dq-error").style.display = errorText ? "" : "none";
  }

  async function update(ctx, el) {
    if (loading) {
      return;
    }

    const cached = readCache();
    if (cached && cached.date === today()) {
      render(el, cached, "");
      return;
    }

    if (cached) {
      render(el, cached, "");  // 先显示昨天的，别让副屏空着
    }

    loading = true;
    try {
      const quote = await fetchQuote(ctx);
      writeCache(quote);
      render(el, quote, "");
    } catch (err) {
      render(el, cached, "联网取不到句子，显示的是上次缓存。");
    } finally {
      loading = false;
    }
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML =
        '<div class="daily-quote">' +
        '  <div class="dq-text"></div>' +
        '  <div class="dq-from"></div>' +
        '  <div class="dq-error"></div>' +
        '</div>';
      this.el = ctx.root.querySelector(".daily-quote");
    },

    start: function () {
      const ctx = this.ctx;
      const el = this.el;
      render(el, readCache(), "");
      update(ctx, el);
      // 每半小时试一次（失败也不打扰）。
      timer = setInterval(function () {
        update(ctx, el);
      }, 30 * 60 * 1000);
    },

    onVisibilityChanged: function (visible) {
      if (visible) {
        update(this.ctx, this.el);
      }
    },

    dispose: function () {
      if (timer) {
        clearInterval(timer);
        timer = null;
      }
    },
  });
})();
