// Token 用量插件（内置）：多家 AI 套餐额度 / 账户余额的「周期配速」仪表。
//
// 规范（docs/design/42-plugin-standard.md）：状态挂在实例上；缓存走 ctx.storage（不用共享 localStorage）；
// 品牌色单一来源 = manifest 的 theme.providers（JS 不写颜色字面量）。
//
// 安全模型（见 docs/design/12-token-usage-plugin.md）：
// - 插件**拿不到** API Key 明文；密钥由宿主 DPAPI 加密保存，插件通过 net.fetchSecret
//   让宿主「带着密钥发请求」，只拿得到响应体；
// - 请求域名必须在插件 manifest 的 hosts / urlPrefixes 白名单里，否则宿主直接拒绝。
(function () {
  const CACHE_PREFIX = "cache.v2.";
  const AUTH_ERROR = "Key 无效或与所选区域不匹配";
  const FALLBACK_ACCENT = "var(--text-secondary)";
  // 本机走时钟：不发请求，只把时间刻度 / 重置倒计时的重排跟上分钟级变化。
  const TIME_TICK_MS = 30 * 1000;

  // ---------- 通用工具 ----------

  function escapeHtml(text) {
    return String(text == null ? "" : text)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function numberOf(value) {
    if (typeof value === "number" && isFinite(value)) {
      return value;
    }

    if (typeof value === "string" && value.trim() !== "") {
      const parsed = Number(value);
      return isFinite(parsed) ? parsed : null;
    }

    return null;
  }

  function clampPercent(value) {
    const n = numberOf(value);
    if (n == null) {
      return null;
    }

    return Math.min(100, Math.max(0, n));
  }

  function clamp01(value) {
    return Math.min(1, Math.max(0, value));
  }

  function round(value) {
    if (value == null || !isFinite(value)) {
      return "—";
    }

    return String(Math.round(value));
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

  function formatCount(value) {
    const n = numberOf(value);
    if (n == null) {
      return "—";
    }

    if (Math.abs(n) >= 1e4) {
      return formatCredits(n);
    }

    return n === Math.floor(n) ? String(n) : n.toFixed(1);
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
      return days + " 天" + (hours > 0 ? " " + hours + " 时" : "");
    }

    if (hours > 0) {
      return hours + " 时" + (mins > 0 ? " " + mins + " 分" : "");
    }

    return Math.max(1, mins) + " 分";
  }

  function formatMoney(value, currency) {
    const n = numberOf(value);
    if (n == null) {
      return "—";
    }

    const code = (currency || "CNY").toUpperCase();
    const symbol = code === "CNY" ? "¥" : code === "USD" ? "$" : code + " ";
    const digits = Math.abs(n) >= 1000 ? 0 : 2;
    return symbol + n.toFixed(digits);
  }

  function currencySymbol(currency) {
    const code = (currency || "CNY").toUpperCase();
    return code === "CNY" ? "¥" : code === "USD" ? "$" : code;
  }

  // 时间字段兼容毫秒数、ISO 字符串（含纳秒）与 "YYYY-MM-DD HH:mm:ss"（UTC）。
  function parseTimeMs(value) {
    const n = numberOf(value);
    if (n != null && typeof value === "number") {
      return n > 0 ? n : null;
    }

    if (typeof value !== "string" || !value.trim()) {
      return null;
    }

    let text = value.trim().replace(/(\.\d{3})\d+/, "$1");
    if (/^\d+$/.test(text)) {
      const num = Number(text);
      return isFinite(num) && num > 0 ? num : null;
    }

    if (!/Z$|[+-]\d{2}:?\d{2}$/.test(text)) {
      text = text.replace(" ", "T") + "Z";
    }

    const ms = Date.parse(text);
    return isNaN(ms) ? null : ms;
  }

  function resetText(w, now) {
    const resetAt = numberOf(w.resetsAt);
    if (resetAt == null) {
      return null;
    }

    const left = formatDuration(resetAt - now);
    if (!left) {
      return null;
    }

    return left + (w.isExpiry ? "后到期" : "后重置");
  }

  // 时间刻度：只有在「知道周期时长 + 重置时刻」或「知道起止」时才算。
  // 滚动 5 小时窗口 / 固定周窗口都用「重置时刻 − 时长」还原起点；
  // 不知道起点或时长的（如到期时间、余额）一律返回 null，不硬编造时间刻度。
  //
  // 口径与宿主托盘孪生（Core/Usage/UsageSectionMapper.ElapsedPercent，改一边必须同步另一边）：
  // ≤ 24h 的窗口按小时分档、> 24h 的按天分档，已进入第 k 档 → 档末时间 = min(k × 单位, 总时长)，
  // percent = 档末 / 总时长 × 100（向上取整：已进入第 k 档）；不足 1 档仍用连续比例。
  // 返回 { percent, linear, index, total, unit, ticks }：
  // - percent = 刻度（当前档末的累计预算），用于幽灵段 / 标线 / 本档预算对比；
  // - linear  = 连续时间比例（真实已过 %），用于趋势外推（档位比例不是真实时间，不能拿来外推）；
  // - index/total 为 null 表示不足 1 档 / 未开始 / 已结束（不画刻度线与档位文字）。
  function computeStep(w, now, explicitStart) {
    const resetAt = numberOf(w.resetsAt);
    if (resetAt == null) {
      return null;
    }

    const durationMs = numberOf(w.durationMs);
    const start = explicitStart != null ? explicitStart : (durationMs ? resetAt - durationMs : null);
    const end = explicitStart != null && durationMs ? explicitStart + durationMs : resetAt;
    if (start == null || end == null || end <= start) {
      return null;
    }

    const totalMs = end - start;
    const elapsedMs = now - start;

    if (elapsedMs < 0) {
      return { percent: 0, linear: 0, index: null, total: null, unit: null, ticks: [] };
    }

    if (elapsedMs >= totalMs) {
      return { percent: 100, linear: 100, index: null, total: null, unit: null, ticks: [] };
    }

    const linear = clampPercent((elapsedMs / totalMs) * 100);
    const hourMs = 3600000;
    const dayMs = 86400000;
    const unitMs = totalMs <= dayMs ? hourMs : dayMs;

    if (totalMs < unitMs) {
      return { percent: linear, linear: linear, index: null, total: null, unit: null, ticks: [] };
    }

    const unitsTotal = Math.max(1, Math.ceil(totalMs / unitMs));
    const unitsElapsed = Math.min(unitsTotal, Math.max(1, Math.ceil(elapsedMs / unitMs)));
    const boundaryMs = Math.min(unitsElapsed * unitMs, totalMs);
    const ticks = [];
    for (let k = 1; k < unitsTotal; k++) {
      ticks.push((Math.min(k * unitMs, totalMs) / totalMs) * 100);
    }

    return {
      percent: (boundaryMs / totalMs) * 100,
      linear: linear,
      index: unitsElapsed,
      total: unitsTotal,
      unit: unitMs === dayMs ? "天" : "时",
      ticks: ticks,
    };
  }

  // 两个指标分开讲（不要把档位比例当成真实时间）：
  // 1) 预算状态：已用 vs 当前档末预算（第 k 小时的累计预算）→ 从容 / 平稳 / 偏快（已超出本档）；
  // 2) 趋势外推：用连续时间比例（linear）线性外推到期用量 / 见底时间，只在走过全场 10% 后才算——
  //    否则周期刚开始随便用一点就会被外推成几百 %，误报「偏快 / 见底」。
  function paceFor(w, now) {
    const used = clampPercent(w.usedPercent);
    const remaining = w.remainingPercent != null ? clampPercent(w.remainingPercent) : (used == null ? null : 100 - used);
    const elapsed = w.elapsedPercent == null ? null : clampPercent(w.elapsedPercent);

    if (used == null) {
      return { tone: null, label: null, detail: null };
    }

    if (remaining != null && remaining <= 10) {
      return {
        tone: "danger",
        label: "告急",
        detail: used >= 99.5 ? "本期额度已用完" : "剩余不足 10%，悠着点用",
      };
    }

    if (used <= 0.5) {
      return { tone: "neutral", label: "新周期", detail: "还没开始用，额度还是满的" };
    }

    if (elapsed == null) {
      return { tone: null, label: null, detail: null };
    }

    if (elapsed <= 0) {
      return { tone: "neutral", label: "新周期", detail: "周期刚开始，额度还是满的" };
    }

    const step = w.step || null;
    const budget = step && step.index != null ? elapsed : null;
    const linear = step && step.linear != null ? clampPercent(step.linear) : elapsed;
    const projected = linear > 0 ? used / (linear / 100) : null;

    // 趋势只给「已走完全场 ≥ 10%」的样本算，避免开窗误报。
    let forecast = null;
    if (linear >= 10 && projected != null) {
      if (projected > 100 && used > 0 && w.durationMs) {
        const elapsedMs = w.durationMs * (linear / 100);
        const exhaustMs = elapsedMs * ((remaining == null ? 0 : remaining) / used);
        forecast = exhaustMs > 0
          ? "按当前节奏约 " + formatDuration(exhaustMs) + "后见底"
          : "按当前节奏会提前用尽";
      } else {
        forecast = "按当前节奏到期约用 " + round(Math.min(100, projected)) + "%";
      }
    }

    // 2026-12-27 用户要求：明细里不再写「本档预算 X%」（与上方读数 / 第 k/N 小时重复、显杂乱）
    // → 超出时只写超出多少，正常态只留推算文案（本来也只进 title / aria-label）。

    if (budget != null && used > budget + 0.01) {
      const over = round(used - budget);
      return {
        tone: "warn",
        label: "偏快",
        detail: "超出本档 " + over + "%" + (forecast ? " · " + forecast : ""),
      };
    }

    // 没超本档预算，但按连续时间算已经在提前用尽（刚进新的一档时可能发生）。
    if (projected != null && projected > 100 && used > 0 && w.durationMs && forecast) {
      return {
        tone: "warn",
        label: "偏快",
        detail: forecast,
      };
    }

    if (budget != null) {
      const ratio = used / budget;
      return {
        tone: ratio < 0.6 ? "calm" : "steady",
        label: ratio < 0.6 ? "从容" : "平稳",
        detail: forecast,
      };
    }

    // 连续窗口（不足 1 档）：没有档位预算，直接按外推结果分档。
    if (projected == null) {
      return { tone: null, label: null, detail: null };
    }

    if (projected < 60) {
      return { tone: "calm", label: "从容", detail: forecast };
    }

    return { tone: "steady", label: "平稳", detail: forecast };
  }

  // 时间相关字段（刻度 / 时间进度 / 配速）都是「当前时刻」的函数 → 每次渲染与每 30s 重排都重算。
  function decorateWindow(w, now) {
    const step = computeStep(w, now, w.metaStart != null ? w.metaStart : null);
    w.step = step;
    w.elapsedPercent = step ? step.percent : null;
    w.pace = paceFor(w, now);
  }

  function decorateProvider(provider, now) {
    if (!provider || !Array.isArray(provider.windows)) {
      return;
    }

    for (let i = 0; i < provider.windows.length; i++) {
      decorateWindow(provider.windows[i], now);
    }
  }

  // 时间相关文案的指纹：变了才重渲染（本机走时钟每 30s 看一次，通常每分钟重置倒计时才变）。
  function timeSignature(providers, now) {
    const parts = [];
    for (let i = 0; i < providers.length; i++) {
      const windows = (providers[i] && providers[i].windows) || [];
      for (let j = 0; j < windows.length; j++) {
        const w = windows[j];
        parts.push(
          (w.elapsedPercent == null ? "" : round(w.elapsedPercent)) +
            ":" + (w.step && w.step.index != null ? w.step.index + "/" + w.step.total : "") +
            ":" + (w.pace ? (w.pace.label || "") + "/" + (w.pace.detail || "") : "") +
            ":" + (resetText(w, now) || "")
        );
      }
    }

    return parts.join("|");
  }

  // ---------- 请求（密钥由宿主注入） ----------

  // 鉴权头由宿主按 manifest 的 secrets[].authHeader / authPrefix 注入（插件不传、也传不了自定义头）。
  async function fetchSecretJson(ctx, secretKey, url) {
    const params = {
      secret: secretKey,
      url: url,
      method: "GET",
      timeoutMs: 15000,
    };

    const response = await ctx.bridge.call("net.fetchSecret", params);
    if (!response || !response.ok) {
      const status = response && response.status;
      if (status === 401 || status === 403) {
        throw new Error(AUTH_ERROR);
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

  // 依次尝试同一厂商的官方端点组（国内 / 国际）。一组里鉴权失败就换下一组地区，
  // 其它错误（网络 / 404）就换组内下一个备选地址。
  async function loadWithGroups(ctx, secretKey, groups, parser) {
    let lastError = null;

    for (let g = 0; g < groups.length; g++) {
      const group = groups[g];
      let authFailed = false;

      for (let i = 0; i < group.urls.length; i++) {
        try {
          const payload = await fetchSecretJson(ctx, secretKey, group.urls[i]);
          const parsed = parser(payload, group);
          return parsed;
        } catch (err) {
          lastError = err;

          if (err && err.message === AUTH_ERROR) {
            authFailed = true;
            break;
          }
        }
      }

      if (!authFailed && g === groups.length - 1) {
        break;
      }
    }

    throw lastError || new Error("查询失败");
  }

  // ---------- 各厂商数据解析 ----------

  function parseMinimax(payload) {
    const baseResp = payload && payload.base_resp;
    if (baseResp && typeof baseResp.status_code === "number" && baseResp.status_code !== 0) {
      const message = baseResp.status_msg || "status_code=" + baseResp.status_code;
      if (/login fail|unauthorized|invalid/i.test(message) || baseResp.status_code === 1004) {
        throw new Error(AUTH_ERROR);
      }

      throw new Error("接口报错：" + message);
    }

    const remains = payload && payload.model_remains;
    if (!Array.isArray(remains) || remains.length === 0) {
      throw new Error("返回内容里没有用量数据");
    }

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

    function windowUsage(prefix) {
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

    const windows = [];
    const interval = windowUsage("current_interval");
    if (interval) {
      windows.push({
        label: "5h",
        usedPercent: interval.usedPercent,
        remainingPercent: interval.remainingPercent,
        resetsAt: numberOf(item.end_time),
        durationMs: 5 * 3600 * 1000,
      });
    }

    const weeklyStatus = numberOf(item.current_weekly_status);
    if (weeklyStatus !== 3) {
      const weekly = windowUsage("current_weekly");
      if (weekly) {
        windows.push({
          label: "周",
          usedPercent: weekly.usedPercent,
          remainingPercent: weekly.remainingPercent,
          resetsAt: numberOf(item.weekly_end_time),
          durationMs: 7 * 24 * 3600 * 1000,
        });
      }
    }

    if (windows.length === 0) {
      throw new Error("返回内容里没有可展示的额度窗口");
    }

    return { windows: windows, tag: null };
  }

  function parseMimo(payload) {
    if (payload && payload.error) {
      const message = (payload.error && payload.error.message) || "服务端拒绝了该 Key";
      throw new Error(/invalid api key/i.test(message) ? AUTH_ERROR : message);
    }

    const quota = payload && payload.quota;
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
    const endAt = parseTimeMs(period.end_at);
    const startAt = parseTimeMs(period.start_at);
    const durationMs = startAt != null && endAt != null && endAt > startAt ? endAt - startAt : null;

    return {
      windows: [
        {
          label: "月",
          usedPercent: clampPercent((used / total) * 100),
          remainingPercent: clampPercent(((total - used) / total) * 100),
          resetsAt: endAt,
          durationMs: durationMs,
          metaStart: startAt,
          detail: remaining != null ? "剩 " + formatCredits(remaining) + " Credits" : null,
          isExpiry: true,
        },
      ],
      tag: payload.plan_code ? String(payload.plan_code) : null,
    };
  }

  function parseGlm(payload) {
    if (!payload || payload.success === false) {
      const message = (payload && (payload.msg || payload.message)) || "接口报错";
      throw new Error(/unauthorized|invalid|token/i.test(message) ? AUTH_ERROR : message);
    }

    const data = payload.data || {};
    const limits = Array.isArray(data.limits) ? data.limits : null;
    if (!limits) {
      throw new Error("返回内容里没有额度数据");
    }

    const windows = [];

    for (let i = 0; i < limits.length; i++) {
      const limit = limits[i] || {};
      const type = String(limit.type || "");
      const number = numberOf(limit.number);
      const unit = numberOf(limit.unit);
      const usedPct = clampPercent(numberOf(limit.percentage));

      let label = null;
      let durationMs = null;
      let detail = null;

      if (type === "TOKENS_LIMIT" || type === "CREDIT_LIMIT") {
        if (unit === 3 && number === 5) {
          label = "5h";
          durationMs = 5 * 3600 * 1000;
        } else if (unit === 6 && number === 1) {
          label = "周";
          durationMs = 7 * 24 * 3600 * 1000;
        } else if (unit === 3 && number > 0) {
          label = number + "h";
          durationMs = number * 3600 * 1000;
        } else if (unit === 6 && number > 0) {
          label = number + "周";
          durationMs = number * 7 * 24 * 3600 * 1000;
        } else if (unit === 4 && number > 0) {
          label = number + "天";
          durationMs = number * 24 * 3600 * 1000;
        }
      } else if (type === "TIME_LIMIT") {
        label = "月";
        const usage = numberOf(limit.usage);
        const remaining = numberOf(limit.remaining);
        if (usage != null && remaining != null) {
          detail = "剩 " + formatCount(remaining) + " / " + formatCount(usage);
        }
      }

      if (!label || usedPct == null) {
        continue;
      }

      windows.push({
        label: label,
        usedPercent: usedPct,
        remainingPercent: 100 - usedPct,
        resetsAt: numberOf(limit.nextResetTime),
        durationMs: durationMs,
        detail: detail,
      });
    }

    if (windows.length === 0) {
      throw new Error("返回内容里没有可展示的额度窗口");
    }

    return {
      windows: windows,
      tag: data.level ? String(data.level) : null,
    };
  }

  function kimiUsedPercent(pool) {
    const limit = numberOf(pool && pool.limit);
    if (limit == null || limit <= 0) {
      return null;
    }

    let used = numberOf(pool.used);
    if (used == null) {
      const remaining = numberOf(pool.remaining);
      if (remaining == null) {
        return null;
      }

      used = limit - remaining;
    }

    return clampPercent((used / limit) * 100);
  }

  function kimiDurationMs(window) {
    const duration = numberOf(window && window.duration);
    if (duration == null || duration <= 0) {
      return null;
    }

    const unit = String((window && window.timeUnit) || "TIME_UNIT_MINUTE").toUpperCase();
    if (unit.indexOf("DAY") >= 0) {
      return duration * 24 * 3600 * 1000;
    }

    if (unit.indexOf("HOUR") >= 0) {
      return duration * 3600 * 1000;
    }

    if (unit.indexOf("MINUTE") >= 0) {
      return duration * 60 * 1000;
    }

    return null;
  }

  function kimiLabelForMs(ms) {
    if (ms >= 24 * 3600 * 1000) {
      return Math.round(ms / (24 * 3600 * 1000)) + "d";
    }

    return Math.round(ms / (3600 * 1000)) + "h";
  }

  function parseKimiCode(payload) {
    if (!payload || typeof payload !== "object") {
      throw new Error("返回内容里没有用量数据");
    }

    if (payload.error) {
      const message = (payload.error && payload.error.message) || "服务端拒绝了该 Key";
      throw new Error(/unauthorized|invalid|token/i.test(message) ? AUTH_ERROR : message);
    }

    const windows = [];
    const byKey = {};

    function addWindow(win) {
      const key = win.label;
      if (byKey[key]) {
        if ((win.usedPercent || 0) > (byKey[key].usedPercent || 0)) {
          byKey[key] = win;
        }

        return;
      }

      byKey[key] = win;
      windows.push(win);
    }

    // 新接口：usages 比例池（5h / 7d / 月），只给 used_ratio + reset_time。
    const usages = payload.usages && typeof payload.usages === "object" ? payload.usages : null;
    if (usages) {
      const ratioDefs = [
        { key: "limit_5h", label: "5h", durationMs: 5 * 3600 * 1000 },
        { key: "limit_7d", label: "周", durationMs: 7 * 24 * 3600 * 1000 },
        { key: "limit_month_total", label: "月", durationMs: 30 * 24 * 3600 * 1000 },
      ];
      for (let i = 0; i < ratioDefs.length; i++) {
        const def = ratioDefs[i];
        const pool = usages[def.key];
        if (!pool) {
          continue;
        }

        const ratio = numberOf(pool.used_ratio);
        if (ratio == null || ratio < 0) {
          continue;
        }

        const usedPct = clampPercent(ratio <= 1 ? ratio * 100 : ratio);
        addWindow({
          label: def.label,
          usedPercent: usedPct,
          remainingPercent: 100 - usedPct,
          resetsAt: parseTimeMs(pool.reset_time),
          durationMs: def.durationMs,
        });
      }
    }

    // 老接口：顶层 usage（周额度请求数）+ limits[]（短窗口，例如 5 小时）。
    const legacyWeekly = payload.usage;
    if (legacyWeekly) {
      const usedPct = kimiUsedPercent(legacyWeekly);
      if (usedPct != null) {
        addWindow({
          label: "周",
          usedPercent: usedPct,
          remainingPercent: 100 - usedPct,
          resetsAt: parseTimeMs(legacyWeekly.resetTime),
          durationMs: 7 * 24 * 3600 * 1000,
        });
      }
    }

    const limits = Array.isArray(payload.limits) ? payload.limits : [];
    for (let i = 0; i < limits.length; i++) {
      const entry = limits[i] || {};
      const detail = entry.detail;
      if (!detail) {
        continue;
      }

      const durationMs = kimiDurationMs(entry.window);
      const usedPct = kimiUsedPercent(detail);
      if (durationMs == null || usedPct == null) {
        continue;
      }

      addWindow({
        label: kimiLabelForMs(durationMs),
        usedPercent: usedPct,
        remainingPercent: 100 - usedPct,
        resetsAt: parseTimeMs(detail.resetTime),
        durationMs: durationMs,
      });
    }

    if (windows.length === 0) {
      throw new Error("返回内容里没有可展示的额度窗口");
    }

    const membership = payload.user && payload.user.membership ? payload.user.membership : null;
    let tag = membership && (membership.level || membership.name) ? String(membership.level || membership.name) : null;
    if (tag) {
      tag = tag.replace(/^LEVEL_/i, "").replace(/_/g, " ");
      tag = tag.charAt(0).toUpperCase() + tag.slice(1).toLowerCase();
    }

    return { windows: windows, tag: tag };
  }

  function parseStepfun(payload, group) {
    if (payload && payload.error) {
      const message = (payload.error && payload.error.message) || "服务端拒绝了该 Key";
      throw new Error(/incorrect api key|invalid|unauthorized/i.test(message) ? AUTH_ERROR : message);
    }

    const quota = payload && payload.quota;
    if (!quota) {
      throw new Error("返回内容里没有套餐信息");
    }

    const buckets = Array.isArray(quota.credit_buckets) ? quota.credit_buckets : [];
    let bucket = buckets.filter(function (b) {
      return b && b.type === "subscription";
    })[0] || buckets[0];

    if (!bucket) {
      throw new Error("返回内容里没有 Credit 额度");
    }

    const total = numberOf(bucket.total);
    const remaining = numberOf(bucket.remaining);
    let usedPct = clampPercent(numberOf(bucket.used_percent));
    if (usedPct == null && total != null && total > 0 && remaining != null) {
      usedPct = clampPercent(((total - remaining) / total) * 100);
    }

    if (usedPct == null) {
      throw new Error("返回内容里的额度字段看不懂");
    }

    const plan = (payload && payload.plan) || {};
    const name = typeof plan.name === "string" ? plan.name : "";
    const tierMatch = name.match(/\b(Plus|Pro|Max|Mini)\b/i);
    const tag = tierMatch ? tierMatch[1] : (plan.family === "token" ? "Step Plan" : null);
    const expiresAt = numberOf(bucket.expires_at_ms) || numberOf(plan.subscription && plan.subscription.expires_at_ms);
    const blocked = quota.allowed === false;

    return {
      windows: [
        {
          label: "月",
          usedPercent: usedPct,
          remainingPercent: 100 - usedPct,
          resetsAt: expiresAt,
          durationMs: null,
          detail: total != null && remaining != null
            ? "剩 " + formatCredits(remaining) + " / " + formatCredits(total) + " Credits"
            : null,
          isExpiry: true,
        },
      ],
      tag: tag,
      alert: blocked ? (quota.reason ? String(quota.reason) : "当前套餐不可调用") : null,
    };
  }

  function parseDeepSeek(payload) {
    if (payload && payload.error) {
      const message = (payload.error && payload.error.message) || "服务端拒绝了该 Key";
      throw new Error(/incorrect api key|invalid|unauthorized/i.test(message) ? AUTH_ERROR : message);
    }

    const infos = payload && Array.isArray(payload.balance_infos) ? payload.balance_infos : [];
    if (infos.length === 0) {
      throw new Error("返回内容里没有余额信息");
    }

    let info = infos.filter(function (x) {
      return x && String(x.currency || "").toUpperCase() === "CNY";
    })[0] || infos[0];

    const total = numberOf(info.total_balance);
    if (total == null) {
      throw new Error("返回内容里的余额字段看不懂");
    }

    const lines = [];
    const topped = numberOf(info.topped_up_balance);
    const granted = numberOf(info.granted_balance);
    if (topped != null) {
      lines.push("充值 " + formatMoney(topped, info.currency));
    }

    if (granted != null) {
      lines.push("赠金 " + formatMoney(granted, info.currency));
    }

    return {
      kind: "balance",
      amount: total,
      currency: info.currency || "CNY",
      lines: lines,
      available: payload.is_available !== false,
      caption: "账户余额",
    };
  }

  function parseKimiBalance(payload, group) {
    if (!payload || typeof payload !== "object") {
      throw new Error("返回内容里没有余额信息");
    }

    if (payload.code !== undefined && Number(payload.code) !== 0) {
      const message = payload.message || payload.msg || "接口报错（code " + payload.code + "）";
      throw new Error(/unauthorized|invalid|token/i.test(message) ? AUTH_ERROR : message);
    }

    const data = payload.data || payload;
    const available = numberOf(data.available_balance);
    if (available == null) {
      throw new Error("返回内容里的余额字段看不懂");
    }

    const currency = (group && group.currency) || "CNY";
    const lines = [];
    const cash = numberOf(data.cash_balance);
    const voucher = numberOf(data.voucher_balance);
    if (cash != null) {
      lines.push("现金 " + formatMoney(cash, currency));
    }

    if (voucher != null) {
      lines.push("代金券 " + formatMoney(voucher, currency));
    }

    return {
      kind: "balance",
      amount: available,
      currency: currency,
      lines: lines,
      available: available > 0,
      caption: "可用余额",
    };
  }

  // ---------- 加载（每家 provider 一个定义，顺序 = 设置里密钥的顺序） ----------

  const PROVIDERS = [
    {
      id: "minimax",
      name: "MiniMax",
      secretKey: "minimaxKey",
      groups: [
        {
          urls: [
            "https://www.minimax.cn/v1/token_plan/remains",
            "https://api.minimaxi.com/v1/token_plan/remains",
            "https://www.minimaxi.com/v1/api/openplatform/coding_plan/remains",
          ],
        },
        {
          urls: [
            "https://www.minimax.io/v1/token_plan/remains",
            "https://api.minimax.io/v1/token_plan/remains",
          ],
        },
      ],
      parse: parseMinimax,
    },
    {
      id: "mimo",
      name: "MiMo",
      secretKey: "mimoKey",
      groups: [
        { urls: ["https://token-plan-cn.xiaomimimo.com/v1/platform/token_plan"] },
        { urls: ["https://token-plan-sgp.xiaomimimo.com/v1/platform/token_plan"] },
      ],
      parse: parseMimo,
    },
    {
      id: "glm",
      name: "智谱 GLM",
      secretKey: "glmKey",
      groups: [
        {
          urls: [
            "https://open.bigmodel.cn/api/monitor/usage/quota/limit",
            "https://bigmodel.cn/api/monitor/usage/quota/limit",
          ],
        },
        { urls: ["https://api.z.ai/api/monitor/usage/quota/limit"] },
      ],
      parse: parseGlm,
    },
    {
      id: "kimicode",
      name: "Kimi Code",
      secretKey: "kimiCodeKey",
      groups: [
        { urls: ["https://api.kimi.com/coding/v1/usages"] },
        { urls: ["https://api.kimi.ai/coding/v1/usages"] },
      ],
      parse: parseKimiCode,
    },
    {
      id: "stepfun",
      name: "阶跃星辰",
      secretKey: "stepfunKey",
      groups: [{ urls: ["https://api.stepfun.com/step_plan/v1/usage"] }],
      parse: parseStepfun,
    },
    {
      id: "deepseek",
      name: "DeepSeek",
      secretKey: "deepseekKey",
      groups: [{ urls: ["https://api.deepseek.com/user/balance"] }],
      parse: parseDeepSeek,
    },
    {
      id: "kimi",
      name: "Kimi 开放平台",
      secretKey: "kimiKey",
      groups: [
        { urls: ["https://api.moonshot.cn/v1/users/me/balance"], currency: "CNY" },
        { urls: ["https://api.moonshot.ai/v1/users/me/balance", "https://api.kimi.ai/v1/users/me/balance"], currency: "USD" },
      ],
      parse: parseKimiBalance,
    },
  ];

  function providerTheme(ctx, id, fallbackName) {
    const providers = (ctx && ctx.theme && ctx.theme.providers) || null;
    const theme = providers && providers[id] ? providers[id] : null;
    return {
      name: (theme && theme.name) || fallbackName || id,
      accent: (theme && theme.accent) || FALLBACK_ACCENT,
      accentTo: (theme && theme.accentTo) || (theme && theme.accent) || FALLBACK_ACCENT,
    };
  }

  async function loadProvider(ctx, def, theme) {
    const parsed = await loadWithGroups(
      ctx,
      def.secretKey,
      def.groups,
      function (payload, group) {
        return def.parse(payload, group);
      }
    );

    const now = Date.now();
    const windows = parsed.windows || [];

    // 时间字段在渲染时统一重算（decorateProvider）——缓存里的旧数据也按当前时刻重排。
    const base = {
      id: def.id,
      name: theme.name,
      accent: theme.accent,
      accentTo: theme.accentTo,
      tag: parsed.tag || null,
      kind: parsed.kind || "windows",
      alert: parsed.alert || null,
    };

    if (base.kind === "balance") {
      base.amount = parsed.amount;
      base.currency = parsed.currency;
      base.lines = parsed.lines || [];
      base.available = parsed.available !== false;
      base.caption = parsed.caption || "账户余额";
    } else {
      base.windows = windows;
    }

    base.at = now;
    return base;
  }

  async function readCache(ctx, id) {
    try {
      const cached = await ctx.storage.get(CACHE_PREFIX + id);
      return cached && cached.provider ? cached : null;
    } catch (err) {
      return null;
    }
  }

  async function writeCache(ctx, id, provider) {
    try {
      await ctx.storage.set(CACHE_PREFIX + id, { provider: provider, at: Date.now() });
    } catch (err) {
      // 缓存失败无所谓。
    }
  }

  // ---------- 渲染 ----------

  function providerStyle(provider) {
    return (
      ' style="--tu-accent:' +
      escapeHtml(provider.accent || FALLBACK_ACCENT) +
      ";--tu-accent-to:" +
      escapeHtml(provider.accentTo || provider.accent || FALLBACK_ACCENT) +
      ';"'
    );
  }

  function paceBarMarkup(w) {
    const hasUsed = w.usedPercent != null;
    const used = hasUsed ? clampPercent(w.usedPercent) : 0;
    const elapsed = w.elapsedPercent == null ? null : clampPercent(w.elapsedPercent);

    const parts = [];
    parts.push('<div class="tu-pacebar" role="img" aria-label="' + escapeHtml(dialAria(w)) + '">');
    parts.push('<div class="tu-track">');
    if (elapsed != null) {
      parts.push('<span class="tu-expected" style="width:' + elapsed.toFixed(1) + '%"></span>');
    }

    parts.push(
      '<span class="tu-fill' + (!hasUsed || used <= 0.05 ? " is-zero" : "") + '" style="width:' +
      used.toFixed(1) + '%"></span>'
    );

    if (elapsed != null) {
      parts.push('<span class="tu-now" style="left:' + elapsed.toFixed(1) + '%"></span>');
    }

    parts.push("</div>");
    parts.push("</div>");
    return parts.join("");
  }

  // ---- 驾驶舱皮肤：燃料表盘（docs/design/48）---------------------------------
  // 270° 弧形表盘：刻度环 + 品牌色剩余量弧 + 指针 + 中央剩余百分比。
  // 时间进度仍由下方配速条表达（实心 = 已用、幽灵段 + 竖线 = 时间进度）。
  function fuelDialMarkup(percent, prevPercent) {
    var has = typeof percent === "number" && isFinite(percent);
    var pct = has ? clampPercent(percent) : 0;
    var fromPct = typeof prevPercent === "number" && isFinite(prevPercent) ? clampPercent(prevPercent) : 0;
    var cx = 60;
    var cy = 60;
    var start = 135;
    var sweep = 270;
    function pt(deg, radius) {
      var rad = (deg * Math.PI) / 180;
      return { x: cx + radius * Math.cos(rad), y: cy + radius * Math.sin(rad) };
    }
    var ticks = [];
    for (var i = 0; i <= 9; i++) {
      var a = start + (sweep / 9) * i;
      var p1 = pt(a, 50);
      var p2 = pt(a, 55);
      ticks.push('<line class="tu-dial-tick" x1="' + p1.x.toFixed(1) + '" y1="' + p1.y.toFixed(1) +
        '" x2="' + p2.x.toFixed(1) + '" y2="' + p2.y.toFixed(1) + '"></line>');
    }
    var offset = ((1 - pct / 100) * (sweep / 360) * 100).toFixed(2);
    var fromOffset = ((1 - fromPct / 100) * (sweep / 360) * 100).toFixed(2);
    var angle = (start + (pct / 100) * sweep).toFixed(1);
    var fromAngle = (start + (fromPct / 100) * sweep).toFixed(1);
    var parts = ['<svg class="tu-dial" viewBox="0 0 120 120" preserveAspectRatio="xMidYMid meet" aria-hidden="true">'];
    parts.push('<circle class="tu-dial-rim" cx="60" cy="60" r="57"></circle>');
    parts.push(ticks.join(""));
    parts.push('<circle class="tu-dial-inner" cx="60" cy="60" r="36"></circle>');
    parts.push('<circle class="tu-dial-track" cx="60" cy="60" r="46" pathLength="100" stroke-dasharray="75 25" transform="rotate(135 60 60)"></circle>');
    if (has) {
      parts.push('<circle class="tu-dial-fill tu-dial-anim" cx="60" cy="60" r="46" pathLength="100" stroke-dasharray="75 100" transform="rotate(135 60 60)" style="--tu-o-from:' +
        fromOffset + ';--tu-o-to:' + offset + '"></circle>');
      parts.push('<line class="tu-dial-needle tu-dial-anim" x1="51" y1="60" x2="102" y2="60" style="--tu-a-from:' + fromAngle +
        'deg;--tu-a-to:' + angle + 'deg"></line>');
    }
    parts.push('<circle class="tu-dial-hub" cx="60" cy="60" r="3"></circle>');
    parts.push('<circle class="tu-dial-hub-in" cx="60" cy="60" r="1"></circle>');
    parts.push("</svg>");
    return parts.join("");
  }

  function dialAria(w) {
    const used = w.usedPercent == null ? "—" : round(w.usedPercent) + "%";
    const remaining = w.remainingPercent == null ? "—" : round(w.remainingPercent) + "%";
    const elapsed = w.elapsedPercent == null ? null : round(w.elapsedPercent) + "%";
    const stepText = w.step && w.step.index != null
      ? "（第 " + w.step.index + "/" + w.step.total + (w.step.unit === "天" ? " 天" : " 小时") + "）"
      : "";
    const pace = w.pace && w.pace.label ? "，" + w.pace.label : "";
    return w.label + "窗口：已用 " + used + "，剩余 " + remaining +
      (elapsed != null ? "，时间进度 " + elapsed + stepText : "") + pace;
  }

  function renderWindow(w, provider, cockpit, prevPercent, mapKey, nextMap) {
    const pace = w.pace || { tone: null, label: null, detail: null };
    const warn = w.remainingPercent != null && w.remainingPercent <= 10;
    const remaining = w.remainingPercent != null
      ? clampPercent(w.remainingPercent)
      : (w.usedPercent == null ? null : 100 - clampPercent(w.usedPercent));
    if (nextMap && mapKey != null) nextMap[mapKey] = remaining;
    // 正常态（从容 / 平稳）不再显示节奏词：配速条的几何关系已经表达；只在需要关注时出声。
    const showChip = pace.tone === "danger" || pace.tone === "warn" || pace.tone === "neutral";
    const showDetail = (pace.tone === "danger" || pace.tone === "warn") && pace.detail;

    const parts = [];
    parts.push('<div class="tu-window' + (pace.tone ? " tu-window-" + pace.tone : "") + '">');

    if (cockpit) {
      // 驾驶舱皮肤：剩余量做成「燃料表盘」，中央读数就是剩余百分比（原 tu-rem 由 CSS 隐藏）。
      parts.push('<div class="tu-gauge" aria-hidden="true">');
      parts.push(fuelDialMarkup(remaining, prevPercent));
      parts.push('<span class="tu-gauge-readout">');
      parts.push('<span class="tu-gauge-num">');
      parts.push('<span class="tu-gauge-pct">' + (remaining == null ? "—" : round(remaining)) + '</span>');
      if (remaining != null) parts.push('<span class="tu-gauge-unit">%</span>');
      parts.push('</span>');
      parts.push('<span class="tu-gauge-cap">剩余</span>');
      parts.push('</span>');
      parts.push('</div>');
    }

    // 第一行：窗口名（左）+ 剩余百分比大号读数（右）
    parts.push('<div class="tu-wrow">');
    parts.push('<span class="tu-wlabel">' + escapeHtml(w.label) + '</span>');
    if (warn) {
      parts.push('<span class="tu-warn">将尽</span>');
    }

    parts.push('<span class="tu-rem">');
    parts.push('<span class="tu-rem-cap">剩余</span>');
    parts.push('<span class="tu-pct">' + (remaining == null ? "—" : round(remaining)) + '</span>');
    if (remaining != null) {
      parts.push('<span class="tu-unit">%</span>');
    }

    parts.push("</span>");
    parts.push("</div>");

    // 第二行：配速条（实心 = 已用，幽灵段 + 竖线 = 时间进度；档位不画刻度，由下方文字说明）
    parts.push(paceBarMarkup(w));

    // 第三行：档位 / 节奏（仅异常或新周期）/ 重置倒计时 —— 合并为一行
    const meta = [];
    if (showChip) {
      meta.push('<span class="tu-pace-chip tu-tone-' + pace.tone + '">' + escapeHtml(pace.label) + '</span>');
    }
    if (w.elapsedPercent != null) {
      const stepLabel = w.step && w.step.index != null
        ? "第 " + w.step.index + "/" + w.step.total + (w.step.unit === "天" ? " 天" : " 小时")
        : "时间 " + round(w.elapsedPercent) + "%";
      meta.push('<span class="tu-time">' + stepLabel + '</span>');
    }
    if (w.detail) {
      meta.push('<span class="tu-wdetail">' + escapeHtml(w.detail) + '</span>');
    }
    const reset = resetText(w, Date.now());
    if (reset) {
      meta.push('<span class="tu-reset">' + escapeHtml(reset) + '</span>');
    }
    if (meta.length > 0) {
      parts.push('<div class="tu-meta">' + meta.join("") + '</div>');
    }

    // 第四行：只在偏快 / 告急时显示可执行信息（预算超额 / 预计见底）
    if (showDetail) {
      parts.push('<div class="tu-pace-detail tu-tone-' + pace.tone + '">' + escapeHtml(pace.detail) + '</div>');
    }

    parts.push("</div>");
    return parts.join("");
  }

  function renderHead(provider, windows) {
    const parts = [];
    parts.push('<div class="tu-head">');
    parts.push('<span class="tu-mark" aria-hidden="true"></span>');
    parts.push('<span class="tu-name">' + escapeHtml(provider.name) + "</span>");
    if (provider.tag) {
      parts.push('<span class="tu-tag">' + escapeHtml(provider.tag) + "</span>");
    }

    if (provider.stale) {
      parts.push('<span class="tu-stale">上次数据</span>');
    }

    parts.push("</div>");
    return parts.join("");
  }

  function renderProvider(provider, cockpit, prevMap, nextMap) {
    const parts = [];
    parts.push('<section class="tu-provider' + (provider.stale ? " is-stale" : "") + '"' + providerStyle(provider) + ">");
    parts.push(renderHead(provider, provider.windows || []));

    if (provider.kind === "balance") {
      parts.push('<div class="tu-balance">');
      parts.push('<div class="tu-balance-main">');
      parts.push('<span class="tu-balance-amount">' + escapeHtml(formatMoney(provider.amount, provider.currency)) + "</span>");
      parts.push('<span class="tu-balance-cap">' + escapeHtml(provider.caption || "账户余额") + "</span>");
      parts.push("</div>");
      if (provider.lines && provider.lines.length > 0) {
        // 明细（充值 / 赠金 / 现金 / 代金券）合并成一行，减少右侧多行噪音。
        parts.push('<div class="tu-balance-lines"><span class="tu-balance-line">' +
          escapeHtml(provider.lines.join(" · ")) + "</span></div>");
      }

      parts.push("</div>");
    } else {
      parts.push('<div class="tu-windows">');
      const windows = provider.windows || [];
      for (let i = 0; i < windows.length; i++) {
        const mapKey = provider.id + ":" + i;
        parts.push(renderWindow(windows[i], provider, cockpit, prevMap[mapKey], mapKey, nextMap));
      }

      parts.push("</div>");
    }

    parts.push("</section>");
    return parts.join("");
  }

  function renderErrorProvider(provider) {
    const parts = [];
    parts.push('<section class="tu-provider is-error"' + providerStyle(provider) + ">");
    parts.push('<div class="tu-head">');
    parts.push('<span class="tu-mark" aria-hidden="true"></span>');
    parts.push('<span class="tu-name">' + escapeHtml(provider.name) + "</span>");
    parts.push('<span class="tu-health tu-tone-danger">未连接</span>');
    parts.push("</div>");
    parts.push('<div class="tu-error-line">' + escapeHtml(provider.error || "查询失败") + "</div>");
    parts.push("</section>");
    return parts.join("");
  }

  function render(self) {
    const el = self.el;
    if (!el) {
      return;
    }

    const state = self.state.lastState;
    const providers = state.providers || [];
    const now = Date.now();
    const appearance = (self.ctx && self.ctx.appearance) || null;
    const cockpit = !!(appearance && appearance.skin === "cockpit");
    const prevMap = self.state.cockpitPrev || {};
    const nextMap = {};

    // 时间刻度 / 配速 / 重置倒计时按当前时刻重算（缓存下来的旧数据也走这一条）。
    for (let i = 0; i < providers.length; i++) {
      decorateProvider(providers[i], now);
    }

    self.state.timeSig = timeSignature(providers, now);

    if (providers.length === 0 && !state.error) {
      el.innerHTML =
        '<div class="tu-empty">到设置 → 插件 → Token 用量 里填任一家的 Key：' +
        "MiniMax / MiMo / 智谱 GLM / Kimi Code / 阶跃星辰 / DeepSeek 余额。</div>";
      applySize(self);
      return;
    }

    const parts = [];

    if (providers.length === 0 && state.error) {
      parts.push('<div class="tu-empty">' + escapeHtml(state.error) + "</div>");
    } else {
      parts.push('<div class="tu-grid">');
      for (let i = 0; i < providers.length; i++) {
        const provider = providers[i];
        parts.push(provider.kind === "error" ? renderErrorProvider(provider) : renderProvider(provider, cockpit, prevMap, nextMap));
      }

      self.state.cockpitPrev = nextMap;

      parts.push("</div>");
    }

    const footer = [];
    if (state.updatedAt) {
      footer.push("更新于 " + new Date(state.updatedAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }));
    }

    if (footer.length > 0) {
      parts.push('<div class="tu-foot">' + footer.join(" · ") + "</div>");
    }

    el.innerHTML = parts.join("");
    applySize(self);
  }

  // 每 30s 本机走时钟：只重算时间相关字段（不发请求），变了才重渲染。
  function timeTick(self) {
    const state = self.state;
    const last = state.lastState;
    if (!last) {
      return;
    }

    const providers = last.providers || [];
    if (providers.length === 0) {
      return;
    }

    const now = Date.now();
    for (let i = 0; i < providers.length; i++) {
      decorateProvider(providers[i], now);
    }

    if (timeSignature(providers, now) !== state.timeSig) {
      render(self);
    }
  }

  function applySize(self) {
    const el = self.el;
    if (!el || !el.classList) {
      return;
    }

    const size = self.size || (self.ctx && self.ctx.size) || {};
    const w = numberOf(size.w);
    const h = numberOf(size.h);
    el.classList.toggle("is-compact", w != null && w < 240);
    el.classList.toggle("is-short", h != null && h < 190);
  }

  // ---------- 刷新 ----------

  function refreshIntervalMs(ctx) {
    const minutes = Number((ctx.settings || {}).refreshMinutes);
    if (!isFinite(minutes) || minutes <= 0) {
      return 5 * 60 * 1000;
    }

    return Math.min(60, Math.max(1, minutes)) * 60 * 1000;
  }

  async function update(self) {
    const state = self.state;
    if (state.inFlight) {
      return;
    }

    state.inFlight = true;
    const ctx = self.ctx;

    try {
      const secrets = await ctx.bridge.call("secrets.list");
      const configured = {};
      (secrets || []).forEach(function (item) {
        configured[item.key] = item.configured;
      });

      const activeDefs = PROVIDERS.filter(function (def) {
        return configured[def.secretKey];
      });

      const results = await Promise.all(
        activeDefs.map(async function (def) {
          const theme = providerTheme(ctx, def.id, def.name);
          try {
            const provider = await loadProvider(ctx, def, theme);
            await writeCache(ctx, def.id, provider);
            return { def: def, theme: theme, provider: provider, error: null };
          } catch (err) {
            return { def: def, theme: theme, provider: null, error: (err && err.message) || "查询失败" };
          }
        })
      );

      const providers = [];
      const errors = [];
      let stale = false;
      let updatedAt = 0;

      for (let i = 0; i < results.length; i++) {
        const item = results[i];
        if (item.provider) {
          providers.push(item.provider);
          updatedAt = Math.max(updatedAt, item.provider.at || Date.now());
          continue;
        }

        const cached = await readCache(ctx, item.def.id);
        if (cached && cached.provider) {
          const cachedProvider = Object.assign({}, cached.provider, { stale: true });
          providers.push(cachedProvider);
          updatedAt = Math.max(updatedAt, cachedProvider.at || cached.at || 0);
          stale = true;
          errors.push(item.theme.name + "：" + item.error);
        } else {
          providers.push({
            id: item.def.id,
            name: item.theme.name,
            accent: item.theme.accent,
            accentTo: item.theme.accentTo,
            kind: "error",
            error: item.error,
            at: Date.now(),
          });
          errors.push(item.theme.name + "：" + item.error);
        }
      }

      state.lastState = {
        providers: providers,
        error: errors.length > 0 ? errors.join("；") : null,
        updatedAt: updatedAt || Date.now(),
        stale: stale,
      };

      render(self);
    } catch (err) {
      state.lastState = {
        providers: [],
        error: (err && err.message) || "读取失败",
        updatedAt: Date.now(),
        stale: false,
      };
      render(self);
    } finally {
      state.inFlight = false;
    }
  }

  function startTimer(self) {
    stopTimer(self);
    self.state.timer = self.ctx.setInterval(function () {
      update(self);
    }, refreshIntervalMs(self.ctx));
    self.state.timeTimer = self.ctx.setInterval(function () {
      timeTick(self);
    }, TIME_TICK_MS);
  }

  function stopTimer(self) {
    if (!self.state) {
      return;
    }

    if (self.state.timer) {
      self.ctx.clearInterval(self.state.timer);
      self.state.timer = null;
    }

    if (self.state.timeTimer) {
      self.ctx.clearInterval(self.state.timeTimer);
      self.state.timeTimer = null;
    }
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.state = {
        inFlight: false,
        lastState: { providers: [], error: null, updatedAt: 0, stale: false },
        timer: null,
        timeTimer: null,
        timeSig: "",
        cockpitPrev: {},
      };
      this.size = (ctx && ctx.size) || null;
      ctx.root.innerHTML = '<div class="tu"><div class="tu-empty">加载中…</div></div>';
      this.el = ctx.root.querySelector(".tu");
    },

    start: function () {
      update(this);
      startTimer(this);
      applySize(this);
    },

    onSizeChanged: function (size) {
      this.size = size;
      applySize(this);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      update(this);
      startTimer(this);
    },

    onAppearanceChanged: function () {
      // 皮肤切换（标准 ⇄ cockpit）会改变窗口结构（燃料表盘只在驾驶舱皮肤出现），用最后一份数据重绘。
      if (this.el && this.state && this.state.lastState) {
        render(this);
      }
    },

    dispose: function () {
      stopTimer(this);
    },
  });
})();
