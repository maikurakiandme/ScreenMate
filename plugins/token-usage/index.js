// Token 用量插件（内置）：显示 MiniMax（M Plan）与小米 MiMo（Token Plan）的用量与余量。
//
// 安全模型（见 docs/design/12-token-usage-plugin.md）：
// - 插件**拿不到** API Key 明文；密钥由宿主 DPAPI 加密保存，插件通过 net.fetchSecret
//   让宿主「带着密钥发请求」，只拿得到响应体；
// - 请求域名必须在插件 manifest 的 hosts 白名单里，否则宿主直接拒绝。
(function () {
  const CACHE_PREFIX = "screenmate-token-usage:";

  // 品牌色**只有一份来源** = manifest 的 theme.providers（docs/archive/25）。
  // 下面的常量只是没拿到 manifest 时的回落值（老 manifest / 单独调试）。
  const FALLBACK_THEME = {
    minimax: { name: "MiniMax", accent: "#FF6452", accentTo: "#9A0010" },
    mimo: { name: "MiMo", accent: "#FB8147" },
  };

  function providerTheme(ctx, id) {
    const providers = (ctx && ctx.theme && ctx.theme.providers) || null;
    const theme = providers && providers[id] ? providers[id] : null;
    return theme || FALLBACK_THEME[id] || { name: id, accent: "#7C8794" };
  }

  // 渐变条：theme 声明了 accentTo 才是渐变，否则纯色（与托盘信息区同一套规则）。
  function barFill(theme) {
    if (!theme.accentTo) {
      return theme.accent;
    }
    return "linear-gradient(90deg, " + theme.accent + " 0%, " + theme.accentTo + " 100%)";
  }

  let timer = null;
  let inFlight = false;
  let lastState = { providers: [], error: null };

  // ---------- 工具 ----------

  function escapeHtml(text) {
    return String(text == null ? "" : text)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function numberOf(value) {
    return typeof value === "number" && isFinite(value) ? value : null;
  }

  function clampPercent(value) {
    if (value == null || !isFinite(value)) {
      return null;
    }

    return Math.min(100, Math.max(0, value));
  }

  // Credits 是大整数：1.8B / 340M / 12.3K，1 亿以下用「万」。
  function formatCredits(value) {
    const n = numberOf(value);
    if (n == null) {
      return "—";
    }

    const abs = Math.abs(n);
    if (abs >= 1e9) {
      return (n / 1e9).toFixed(abs >= 1e10 ? 0 : 1) + "B";
    }

    if (abs >= 1e6) {
      return (n / 1e6).toFixed(abs >= 1e7 ? 0 : 1) + "M";
    }

    if (abs >= 1e4) {
      return (n / 1e3).toFixed(abs >= 1e5 ? 0 : 1) + "K";
    }

    return String(Math.round(n));
  }

  function formatDuration(ms) {
    if (ms == null || !isFinite(ms) || ms <= 0) {
      return null;
    }

    const minutes = Math.floor(ms / 60000);
    const days = Math.floor(minutes / 1440);
    const hours = Math.floor((minutes % 1440) / 60);
    const mins = minutes % 60;

    if (days > 0) {
      return days + "天" + (hours > 0 ? hours + "小时" : "");
    }

    if (hours > 0) {
      return hours + "小时" + (mins > 0 ? mins + "分" : "");
    }

    return mins + "分钟";
  }

  // MiMo 的时间戳是 UTC 的 "YYYY-MM-DD HH:mm:ss"（无 T、无时区），必须补 Z 再解析。
  function parseMimoTime(value) {
    if (typeof value !== "string" || !value.trim()) {
      return null;
    }

    const text = value.trim();
    const iso = /Z$|[+-]\d{2}:?\d{2}$/.test(text) ? text : text.replace(" ", "T") + "Z";
    const ms = Date.parse(iso);
    return isNaN(ms) ? null : ms;
  }

  function readCache(provider) {
    try {
      const raw = window.localStorage.getItem(CACHE_PREFIX + provider);
      return raw ? JSON.parse(raw) : null;
    } catch (err) {
      return null;
    }
  }

  function writeCache(provider, payload) {
    try {
      window.localStorage.setItem(CACHE_PREFIX + provider, JSON.stringify(payload));
    } catch (err) {
      // 缓存失败无所谓。
    }
  }

  // ---------- 请求（密钥由宿主注入） ----------

  async function fetchWithSecret(ctx, secretKey, url) {
    const response = await ctx.bridge.call("net.fetchSecret", {
      secret: secretKey,
      url: url,
      method: "GET",
      timeoutMs: 15000,
    });

    if (!response || !response.ok) {
      const status = response && response.status;
      if (status === 401 || status === 403) {
        throw new Error("Key 无效或与所选区域不匹配");
      }

      if (status === 404) {
        throw new Error("接口地址不存在（厂商可能改了地址）");
      }

      throw new Error((response && response.error) || ("请求失败（HTTP " + (status || 0) + "）"));
    }

    try {
      return JSON.parse(response.body);
    } catch (err) {
      throw new Error("返回内容不是 JSON");
    }
  }

  // 倒计时文案：“4小时12分后重置”。时间已过（窗口已重置）就不显示。
  function resetMeta(resetAt, suffix) {
    const ms = numberOf(resetAt);
    if (ms == null) {
      return [];
    }

    const left = formatDuration(ms - Date.now());
    if (!left) {
      return [];
    }

    return [left + suffix];
  }

  // ---------- MiniMax ----------

  function minimaxEndpoints(region) {
    if (region === "国际") {
      return [
        "https://www.minimax.io/v1/token_plan/remains",
        "https://api.minimax.io/v1/token_plan/remains",
      ];
    }

    return [
      "https://www.minimax.cn/v1/token_plan/remains",
      "https://api.minimaxi.com/v1/token_plan/remains",
      "https://www.minimaxi.com/v1/api/openplatform/coding_plan/remains",
    ];
  }

  // 从某个窗口的字段里算出「已用百分比」。
  // 2026-06-01 之后 count 字段恒为 0，只能用 remaining_percent；
  // 老接口里 current_interval_usage_count 这个名字是误导的——它表示**剩余**不是已用。
  function windowUsage(item, prefix) {
    const remainingPercent = clampPercent(numberOf(item[prefix + "_remaining_percent"]));
    if (remainingPercent != null) {
      return { usedPercent: 100 - remainingPercent, remainingPercent: remainingPercent };
    }

    const total = numberOf(item[prefix + "_total_count"]);
    const remaining = numberOf(item[prefix + "_usage_count"]);
    if (total != null && remaining != null && total > 0) {
      const used = Math.max(0, Math.min(total, total - remaining));
      return { usedPercent: (used / total) * 100, remainingPercent: ((total - used) / total) * 100 };
    }

    return null;
  }

  function parseMinimax(payload) {
    const baseResp = payload.base_resp;
    if (baseResp && typeof baseResp.status_code === "number" && baseResp.status_code !== 0) {
      const message = baseResp.status_msg || "status_code=" + baseResp.status_code;
      // 1004 / "login fail" = Key 没带上或不认这个 Key（常见于拿错 Key 或区域不匹配）。
      if (/login fail|unauthorized|invalid/i.test(message) || baseResp.status_code === 1004) {
        throw new Error("Key 无效或与所选区域不匹配");
      }

      throw new Error("接口报错：" + message);
    }

    const remains = payload.model_remains;
    if (!Array.isArray(remains) || remains.length === 0) {
      throw new Error("返回内容里没有用量数据");
    }

    // 只取 general（文本模型）；video 等条目是别的模型，不该混进来。
    let item = remains.filter(function (entry) {
      return entry && entry.model_name === "general";
    })[0];

    if (!item) {
      item = remains.filter(function (entry) {
        return entry && entry.model_name !== "video";
      })[0];
    }

    if (!item) {
      throw new Error("返回内容里没有可用模型条目");
    }

    const windows = [];

    const interval = windowUsage(item, "current_interval");
    if (interval) {
      windows.push({
        label: "5h",
        usedPercent: interval.usedPercent,
        remainingPercent: interval.remainingPercent,
        meta: resetMeta(item.end_time, "后重置"),
      });
    }

    // 周窗口：status=1 正常计时；2 = 周额度已用尽（照常显示）；3 = 无周限额（不显示）。
    // 老接口形态没有 status 字段 → 只要能解析出百分比就照常显示。
    const weeklyStatus = numberOf(item.current_weekly_status);
    if (weeklyStatus !== 3) {
      const weekly = windowUsage(item, "current_weekly");
      if (weekly) {
        windows.push({
          label: "周",
          usedPercent: weekly.usedPercent,
          remainingPercent: weekly.remainingPercent,
          meta: resetMeta(item.weekly_end_time, "后重置"),
        });
      }
    }

    if (windows.length === 0) {
      throw new Error("返回内容里没有可展示的额度窗口");
    }

    return { windows: windows };
  }

  async function loadMinimax(ctx, region) {
    const endpoints = minimaxEndpoints(region);
    const theme = providerTheme(ctx, "minimax");
    let lastError = null;

    for (let i = 0; i < endpoints.length; i++) {
      try {
        const payload = await fetchWithSecret(ctx, "minimaxKey", endpoints[i]);
        const parsed = parseMinimax(payload);
        return {
          id: "minimax",
          name: theme.name || "MiniMax",
          tag: region,
          dot: theme.accent,
          fill: barFill(theme),
          windows: parsed.windows,
        };
      } catch (err) {
        lastError = err;
        // 401/403 是「Key 不对」，换域名也没用；其它错误才试下一个地址。
        if (err && /Key 无效/.test(err.message)) {
          break;
        }
      }
    }

    throw lastError || new Error("查询失败");
  }

  // ---------- MiMo ----------

  function parseMimo(payload) {
    // 业务错误：{"error":{"message":"Invalid API key.","code":"invalid_api_key"}}
    if (payload.error) {
      const message = (payload.error && payload.error.message) || "服务端拒绝了该 Key";
      throw new Error(/invalid api key/i.test(message) ? "Key 无效或与所选区域不匹配" : message);
    }

    const quota = payload.quota;
    if (!quota) {
      throw new Error("返回内容里没有额度信息");
    }

    const total = numberOf(quota.total_credits);
    const used = numberOf(quota.used_credits);
    const remaining = numberOf(quota.remaining_credits);
    if (total == null || used == null || total <= 0) {
      throw new Error("返回内容里的额度字段看不懂");
    }

    const period = payload.period || {};
    const endAt = parseMimoTime(period.end_at);

    const meta = [];
    if (remaining != null) {
      meta.push("剩 " + formatCredits(remaining) + " Credits");
    }

    if (endAt) {
      const left = formatDuration(endAt - Date.now());
      if (left) {
        const date = new Date(endAt);
        meta.push(left + "后到期（" + ("0" + (date.getMonth() + 1)).slice(-2) + "-" + ("0" + date.getDate()).slice(-2) + "）");
      }
    }

    return {
      windows: [
        {
          label: "月",
          usedPercent: clampPercent((used / total) * 100),
          remainingPercent: clampPercent(((total - used) / total) * 100),
          meta: meta,
        },
      ],
      planCode: payload.plan_code || null,
      expiresAt: endAt,
    };
  }

  async function loadMimo(ctx, region) {
    const host = region === "新加坡" ? "token-plan-sgp.xiaomimimo.com" : "token-plan-cn.xiaomimimo.com";
    const theme = providerTheme(ctx, "mimo");
    const payload = await fetchWithSecret(ctx, "mimoKey", "https://" + host + "/v1/platform/token_plan");
    const parsed = parseMimo(payload);

    return {
      id: "mimo",
      name: theme.name || "MiMo",
      tag: parsed.planCode ? region + " · " + parsed.planCode : region,
      dot: theme.accent,
      fill: theme.accent,
      windows: parsed.windows,
      expiresAt: parsed.expiresAt,
    };
  }

  // ---------- 渲染 ----------

  function renderWindow(provider, window) {
    const used = window.usedPercent == null ? 0 : window.usedPercent;
    const remaining = window.remainingPercent;
    const warn = remaining != null && remaining <= 10;

    const parts = [];
    parts.push('<div class="tu-window">');
    parts.push('<span class="tu-wlabel">' + escapeHtml(window.label) + "</span>");
    parts.push('<span class="tu-bar"><span class="tu-fill" style="width:' + used.toFixed(1) + "%;background:" + provider.fill + '"></span></span>');
    parts.push('<span class="tu-pct' + (warn ? " warn" : "") + '">已用 ' + (window.usedPercent == null ? "—" : Math.round(window.usedPercent) + "%") + "</span>");
    parts.push("</div>");
    return parts.join("");
  }

  function renderProvider(provider) {
    const windows = provider.windows || [];
    const worst = windows.reduce(function (acc, w) {
      if (w.remainingPercent == null) {
        return acc;
      }

      return acc == null || w.remainingPercent < acc.remainingPercent ? w : acc;
    }, null);

    const warn = worst != null && worst.remainingPercent <= 10;

    const parts = [];
    parts.push('<div class="tu-provider">');
    parts.push('<div class="tu-head">');
    parts.push('<span class="tu-dot" style="background:' + provider.dot + '"></span>');
    parts.push('<span class="tu-name">' + escapeHtml(provider.name) + "</span>");
    if (provider.tag) {
      parts.push('<span class="tu-tag">' + escapeHtml(provider.tag) + "</span>");
    }

    if (warn) {
      parts.push('<span class="tu-warn" title="剩余额度不足 10%">⚠ 额度将尽</span>');
    }

    parts.push("</div>");

    for (let i = 0; i < windows.length; i++) {
      parts.push(renderWindow(provider, windows[i]));
    }

    // 倒计时/余量合并成一行（省垂直空间，副屏格子矮）。
    const meta = [];
    for (let i = 0; i < windows.length; i++) {
      const windowMeta = windows[i].meta || [];
      for (let j = 0; j < windowMeta.length; j++) {
        meta.push(escapeHtml(windowMeta[j]));
      }
    }

    if (meta.length > 0) {
      parts.push('<div class="tu-meta">' + meta.join(" · ") + "</div>");
    }

    parts.push("</div>");
    return parts.join("");
  }

  function render(el) {
    const providers = lastState.providers || [];

    if (providers.length === 0) {
      const hint = lastState.error
        ? escapeHtml(lastState.error)
        : "到设置 → 插件 → Token 用量 里填 MiniMax / MiMo 的 Key";
      el.innerHTML = '<div class="tu-empty">' + hint + "</div>";
      return;
    }

    const parts = [];
    parts.push('<div class="tu-wrap">');
    for (let i = 0; i < providers.length; i++) {
      parts.push(renderProvider(providers[i]));
    }

    const footer = [];
    if (lastState.updatedAt) {
      footer.push("更新于 " + new Date(lastState.updatedAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }));
    }

    if (lastState.stale) {
      footer.push("上次结果");
    }

    if (lastState.error) {
      footer.push(escapeHtml(lastState.error));
    }

    if (footer.length > 0) {
      parts.push('<div class="tu-foot">' + footer.join(" · ") + "</div>");
    }

    parts.push("</div>");
    el.innerHTML = parts.join("");
  }

  // ---------- 刷新 ----------

  function refreshIntervalMs(ctx) {
    const minutes = Number((ctx.settings || {}).refreshMinutes);
    if (!isFinite(minutes) || minutes <= 0) {
      return 5 * 60 * 1000;
    }

    return Math.min(60, Math.max(1, minutes)) * 60 * 1000;
  }

  async function update(ctx, el) {
    if (inFlight) {
      return;
    }

    inFlight = true;

    try {
      const secrets = await ctx.bridge.call("secrets.list");
      const configured = {};
      (secrets || []).forEach(function (item) {
        configured[item.key] = item.configured;
      });

      const settings = ctx.settings || {};
      const providers = [];
      const errors = [];

      if (configured.minimaxKey) {
        try {
          const provider = await loadMinimax(ctx, settings.minimaxRegion || "国内");
          providers.push(provider);
          writeCache("minimax", { provider: provider, at: Date.now() });
        } catch (err) {
          const cached = readCache("minimax");
          if (cached && cached.provider) {
            providers.push(cached.provider);
            errors.push("MiniMax：" + (err.message || "查询失败"));
          } else {
            errors.push("MiniMax：" + (err.message || "查询失败"));
          }
        }
      }

      if (configured.mimoKey) {
        try {
          const provider = await loadMimo(ctx, settings.mimoRegion || "中国");
          providers.push(provider);
          writeCache("mimo", { provider: provider, at: Date.now() });
        } catch (err) {
          const cached = readCache("mimo");
          if (cached && cached.provider) {
            providers.push(cached.provider);
          }

          errors.push("MiMo：" + (err.message || "查询失败"));
        }
      }

      const stale = providers.length > 0 && errors.length > 0;
      lastState = {
        providers: providers,
        error: errors.length > 0 ? errors.join("；") : null,
        updatedAt: Date.now(),
        stale: stale,
      };

      render(el);
    } catch (err) {
      lastState = { providers: [], error: (err && err.message) || "读取失败", updatedAt: Date.now(), stale: false };
      render(el);
    } finally {
      inFlight = false;
    }
  }

  function startTimer(ctx, el) {
    stopTimer();
    timer = setInterval(function () {
      update(ctx, el);
    }, refreshIntervalMs(ctx));
  }

  function stopTimer() {
    if (timer) {
      clearInterval(timer);
      timer = null;
    }
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML = '<div class="tu"><div class="tu-empty">加载中…</div></div>';
      this.el = ctx.root.querySelector(".tu");
    },

    start: function () {
      update(this.ctx, this.el);
      startTimer(this.ctx, this.el);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      update(this.ctx, this.el);
      startTimer(this.ctx, this.el);
    },

    onVisibilityChanged: function (visible) {
      if (visible) {
        update(this.ctx, this.el);
        startTimer(this.ctx, this.el);
      } else {
        stopTimer();
      }
    },

    dispose: function () {
      stopTimer();
    },
  });
})();
