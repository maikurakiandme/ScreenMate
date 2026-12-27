// 天气插件 v4（内置）：整卡连续天空 + 三层信息结构。
//
// 方案与决策记录：docs/design/43 §九；插件规范：docs/design/42。
//
// 数据源（全部免密钥 https，只走宿主数据桥 net.fetch）：
//   - 实况/逐时/逐日/日出日落/UV/分钟级降水：api.open-meteo.com（一次请求）
//   - 空气质量：air-quality-api.open-meteo.com
//   - 地理编码：geocoding-api.open-meteo.com → photon.komoot.io 兜底（CJK 查询 Photon 优先）
//   - 自动定位：ipwho.is（IP → 坐标）→ bigdatacloud 反查（中文区县标签）
//
// 合规（规范 42 / 门禁）：
//   - 颜色唯一来源 = manifest theme.providers + tokens.css；JS 源码里零颜色字面量
//     （中间色由运行时插值算出来，透明度变体 = hex + 两位 alpha 后缀）；
//   - SVG 的 fill / stop-color 由 JS 运行时注入；CSS 里只 var(--token)；
//   - 定时器只用 ctx.setInterval（回调 .bind(this) 双保险）；缓存走 ctx.storage；
//   - 粒子用固定 seed 的伪随机生成 → 位置稳定，刷新不跳；
//   - 所有网络/设置文本拼 HTML 前转义。
(function () {
  "use strict";

  /* ---- 天气码 → 描述 / 族 ---------------------------------------------- */

  var CODES = {
    0: ["晴", "clear"],
    1: ["大致晴朗", "partly"],
    2: ["多云", "partly"],
    3: ["阴", "cloudy"],
    45: ["有雾", "fog"],
    48: ["雾凇", "fog"],
    51: ["毛毛雨", "drizzle"],
    53: ["细毛毛雨", "drizzle"],
    55: ["浓毛毛雨", "drizzle"],
    56: ["冻毛毛雨", "sleet"],
    57: ["强冻毛毛雨", "sleet"],
    61: ["小雨", "rain"],
    63: ["中雨", "rain"],
    65: ["大雨", "rain"],
    66: ["冻雨", "sleet"],
    67: ["强冻雨", "sleet"],
    71: ["小雪", "snow"],
    73: ["中雪", "snow"],
    75: ["大雪", "snow"],
    77: ["米雪", "snow"],
    80: ["阵雨", "rain"],
    81: ["强阵雨", "rain"],
    82: ["暴雨", "rain"],
    85: ["阵雪", "snow"],
    86: ["强阵雪", "snow"],
    95: ["雷阵雨", "storm"],
    96: ["雷阵雨伴冰雹", "storm"],
    99: ["强雷阵雨伴冰雹", "storm"],
  };

  // 族 → （白天字形，夜间字形，图标 tint）
  var FAMILY = {
    clear: { glyph: "sun", nightGlyph: "moon", tint: "sun" },
    partly: { glyph: "suncloud", nightGlyph: "cloud", tint: "cloud" },
    cloudy: { glyph: "cloud", nightGlyph: "cloud", tint: "cloud" },
    fog: { glyph: "fog", nightGlyph: "fog", tint: "fog" },
    drizzle: { glyph: "drizzle", nightGlyph: "drizzle", tint: "rain" },
    rain: { glyph: "rain", nightGlyph: "rain", tint: "rain" },
    sleet: { glyph: "sleet", nightGlyph: "sleet", tint: "rain" },
    snow: { glyph: "snow", nightGlyph: "snow", tint: "snow" },
    storm: { glyph: "storm", nightGlyph: "storm", tint: "bolt" },
  };

  var AUTO_ALIASES = ["自动定位", "自动", "当前位置", "auto"];
  var AUTO_KEY = "auto";
  var CACHE_KEY = "weather.cache";
  var CACHE_LIMIT = 8;
  // 其他地点块：最多同屏 2 行、每 8 个托管节拍（≈8 秒）轮换一页（副屏不能点击，只能自动轮换）。
  var PLACES_PAGE_SIZE = 2;
  var PLACES_ROTATE_TICKS = 8;
  var WEEK = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];

  // 高度降级：块级（不是行级）→ 不可能露半行（变体集合定义见「尺寸 / 布局」段）。
  var FIT_TOLERANCE = 8;
  // 蒲福风级下界（km/h；Open-Meteo 的 wind_speed_10m 默认单位就是 km/h）→ 下标 i = i+1 级。
  var BEAUFORT_MIN_KMH = [1, 6, 12, 20, 29, 39, 50, 62, 75, 89, 103, 118];
  // 放风筝的风力窗口（蒲福级，含端点）：3~4 级（12~28 km/h）最合适；
  // 2 级（6~11）太轻放不起来，5 级（29~38）太强控不住。
  var KITE_LEVEL_MIN = 3;
  var KITE_LEVEL_MAX = 4;
  // 阵风上限（km/h）：≥ 39（蒲福 6 级起点）就不算「适合」（阵风 6 级起风不稳、易失控）。
  var KITE_GUST_LIMIT_KMH = 39;

  /* ---- 小工具 ------------------------------------------------------------ */

  function escapeHtml(text) {
    return String(text == null ? "" : text)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function num(v) {
    return typeof v === "number" && isFinite(v) ? v : null;
  }

  function round(v) {
    return v === null ? null : Math.round(v);
  }


  function clamp(v, lo, hi) {
    return v < lo ? lo : v > hi ? hi : v;
  }

  function toUnit(celsius, unit) {
    if (celsius === null) {
      return null;
    }
    return unit === "F" ? (celsius * 9) / 5 + 32 : celsius;
  }

  function fmtTemp(celsius, unit) {
    var v = round(toUnit(celsius, unit));
    return v === null ? "--" : String(v);
  }

  function unitOf(ctx) {
    var settings = ctx.settings || {};
    return String(settings.unit || "C").toUpperCase() === "F" ? "F" : "C";
  }

  /* ---- 颜色（运行时取 manifest provider，源码零字面量）------------------ */

  function providerHex(ctx, id) {
    var providers = (ctx.theme && ctx.theme.providers) || {};
    var hit = providers[id];
    var v = hit && hit.accent;
    return typeof v === "string" && v.charAt(0) === "#" ? v : null;
  }

  /* ---- 时间 / 风向 / 等级 ----------------------------------------------- */

  function fmtClock(value) {
    var text = value == null ? "" : String(value);
    var at = text.indexOf("T");
    if (at >= 0) {
      text = text.slice(at + 1);
    }
    return text.length >= 5 ? text.slice(0, 5) : "—";
  }

  function weekDayOf(dateStr) {
    var parts = String(dateStr || "").slice(0, 10).split("-");
    var d = new Date(Date.UTC(+parts[0], +parts[1] - 1, +parts[2]));
    return WEEK[d.getUTCDay()] || "";
  }

  function pick(list, index) {
    return list && list.length > index ? list[index] : null;
  }

  /* ---- 网络 -------------------------------------------------------------- */

  function fetchJson(ctx, url) {
    return ctx.bridge.call("net.fetch", { url: url, method: "GET", timeoutMs: 12000 }).then(function (response) {
      if (!response || !response.ok) {
        throw new Error((response && response.error) || "请求失败");
      }
      try {
        return JSON.parse(response.body);
      } catch (err) {
        throw new Error("返回内容不是 JSON");
      }
    });
  }

  /// 地理编码：CJK 查询 Photon 优先（中国区县覆盖好），其余 open-meteo 优先；互相兜底。
  function geocode(ctx, query) {
    var cjk = /[\u4e00-\u9fff]/.test(query);
    var first = cjk ? geocodePhoton : geocodeOpenMeteo;
    var second = cjk ? geocodeOpenMeteo : geocodePhoton;
    return first(ctx, query)
      .catch(function () {
        return null;
      })
      .then(function (hit) {
        return hit || second(ctx, query).catch(function () {
          return null;
        });
      })
      .then(function (hit) {
        if (!hit) {
          throw new Error("没找到这个地点：" + query);
        }
        return hit;
      });
  }

  function joinLabel(parent, name) {
    var a = String(parent || "").trim();
    var b = String(name || "").trim();
    if (a && b && a !== b) {
      return a + " · " + b;
    }
    return a || b || "未知地点";
  }

  function geocodeOpenMeteo(ctx, query) {
    var url = "https://geocoding-api.open-meteo.com/v1/search?count=1&language=zh&format=json&name=" + encodeURIComponent(query);
    return fetchJson(ctx, url).then(function (data) {
      var hit = data && data.results && data.results[0];
      if (!hit) {
        return null;
      }
      return { label: joinLabel(hit.admin2 || hit.admin1, hit.name), lat: hit.latitude, lon: hit.longitude };
    });
  }

  function geocodePhoton(ctx, query) {
    var url = "https://photon.komoot.io/api/?limit=3&q=" + encodeURIComponent(query);
    return fetchJson(ctx, url).then(function (data) {
      var features = (data && data.features) || [];
      var good = { city: 1, district: 1, state: 1, country: 1, locality: 1 };
      var hit = null;
      for (var i = 0; i < features.length; i++) {
        var p = features[i].properties || {};
        if (good[p.type] || good[p.osm_value]) {
          hit = features[i];
          break;
        }
      }
      if (!hit) {
        hit = features[0];
      }
      if (!hit || !hit.geometry) {
        return null;
      }
      var prop = hit.properties || {};
      return { label: joinLabel(prop.city || prop.state, prop.name), lat: hit.geometry.coordinates[1], lon: hit.geometry.coordinates[0] };
    });
  }

  /// 自动定位：IP → 坐标（ipwho.is）→ 中文区县标签（bigdatacloud 反查，失败退回 ipwho 的英文名）。
  function locateAuto(ctx) {
    return fetchJson(ctx, "https://ipwho.is/").then(function (geo) {
      if (!geo || geo.success === false || typeof geo.latitude !== "number" || typeof geo.longitude !== "number") {
        throw new Error("定位失败");
      }
      var lat = geo.latitude;
      var lon = geo.longitude;
      var fallbackLabel = joinLabel(geo.city, geo.region);
      var reverseUrl = "https://api.bigdatacloud.net/data/reverse-geocode-client?localityLanguage=zh&latitude=" + lat + "&longitude=" + lon;
      return fetchJson(ctx, reverseUrl)
        .catch(function () {
          return null;
        })
        .then(function (rev) {
          var label = fallbackLabel;
          if (rev) {
            var city = rev.city || rev.principalSubdivision || "";
            var local = rev.locality || "";
            label = joinLabel(city, local) !== "未知地点" ? joinLabel(city, local) : fallbackLabel;
          }
          return { label: label, lat: lat, lon: lon };
        });
    });
  }

  /// 一次拉全（实况 + 24h 逐时 + 7 天 + 降水概率），投影成紧凑模型（缓存友好）。
  /// v13：场景动画删除后不再请求只服务动画的字段（云量 / 湿度 / 气压 / 风向 / 日出日落 /
  /// 紫外线 / 能见度 / 露点 / 分钟级降水）。
  function fetchWeather(ctx, place) {
    var url =
      "https://api.open-meteo.com/v1/forecast?timezone=auto&forecast_days=7" +
      "&latitude=" + place.lat + "&longitude=" + place.lon +
      "&current=temperature_2m,apparent_temperature,is_day,precipitation,snowfall,weather_code,wind_speed_10m,wind_gusts_10m" +
      "&hourly=temperature_2m" +
      "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max";
    return fetchJson(ctx, url).then(projectWeather);
  }

  function projectWeather(data) {
    var cur = (data && data.current) || {};
    var hourly = (data && data.hourly) || {};
    var daily = (data && data.daily) || {};
    var hTimes = hourly.time || [];
    var nowStamp = String(cur.time || "");

    var start = 0;
    for (var i = 0; i < hTimes.length; i++) {
      if (String(hTimes[i]).slice(0, 13) >= nowStamp.slice(0, 13)) {
        start = i;
        break;
      }
    }

    var hours = [];
    for (var k = 0; k < 24 && start + k < hTimes.length; k++) {
      var idx = start + k;
      hours.push({
        time: String(hTimes[idx]),
        label: String(hTimes[idx]).slice(11, 13) + "时",
        temp: num(pick(hourly.temperature_2m, idx)),
      });
    }

    var days = [];
    var dTimes = daily.time || [];
    for (var j = 0; j < 7 && j < dTimes.length; j++) {
      days.push({
        date: String(dTimes[j]),
        code: num(pick(daily.weather_code, j)),
        tmax: num(pick(daily.temperature_2m_max, j)),
        tmin: num(pick(daily.temperature_2m_min, j)),
        pop: num(pick(daily.precipitation_probability_max, j)),
      });
    }

    return {
      now: {
        time: nowStamp,
        temp: num(cur.temperature_2m),
        feels: num(cur.apparent_temperature),
        precip: num(cur.precipitation),
        snow: num(cur.snowfall),
        code: num(cur.weather_code),
        isDay: num(cur.is_day),
        wind: num(cur.wind_speed_10m),
        gust: num(cur.wind_gusts_10m),
      },
      hours: hours,
      days: days,
    };
  }

  /* ---- 字形（自绘 SVG 线性图标，单色 currentColor）------------------------ */

  var GLYPHS = {
    sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2.8v2M12 19.2v2.2M2.8 12h2M19.2 12h2M5.2 5.2l1.4 1.4M17.4 17.4l1.4 1.4M18.8 5.2l-1.4 1.4M6.6 17.4l-1.4 1.4"/>',
    moon: '<path d="M20 14.4A8.4 8.4 0 0 1 9.6 4a8.4 8.4 0 1 0 10.4 10.4z"/>',
    cloud: '<path d="M7.4 18.4h9.2a3.8 3.8 0 0 0 .4-7.6 5.8 5.8 0 0 0-11 1.4 3.3 3.3 0 0 0 1.4 6.2z"/>',
    suncloud: '<circle cx="8.6" cy="7.2" r="2.9"/><path d="M8.6 2.4v1.4M8.6 10.6V12M3.8 7.2h1.4M12 7.2h1.4"/><path d="M9 19.6h7.6a3.5 3.5 0 0 0 .4-6.9 5.4 5.4 0 0 0-10 1.3 3.1 3.1 0 0 0 2 5.6z"/>',
    drizzle: '<path d="M7.4 15.6h9.2a3.8 3.8 0 0 0 .4-7.6 5.8 5.8 0 0 0-11 1.4 3.3 3.3 0 0 0 1.4 6.2z"/><path d="M9 18.2l-.7 2M13 18.2l-.7 2M17 18.2l-.7 2"/>',
    rain: '<path d="M7.4 14.8h9.2a3.8 3.8 0 0 0 .4-7.6 5.8 5.8 0 0 0-11 1.4 3.3 3.3 0 0 0 1.4 6.2z"/><path d="M8.6 17.6l-1.1 3.2M12.4 17.6l-1.1 3.2M16.2 17.6l-1.1 3.2"/>',
    sleet: '<path d="M7.4 14.8h9.2a3.8 3.8 0 0 0 .4-7.6 5.8 5.8 0 0 0-11 1.4 3.3 3.3 0 0 0 1.4 6.2z"/><path d="M8.6 17.6l-1.1 3.2M12.4 17.6l-.5 1.4M16.2 17.6l.5 1.4"/>',
    snow: '<path d="M7.4 14.8h9.2a3.8 3.8 0 0 0 .4-7.6 5.8 5.8 0 0 0-11 1.4 3.3 3.3 0 0 0 1.4 6.2z"/><path d="M8.4 18.2v2.6M7.3 18.8l2.2 1.4M9.5 18.8l-2.2 1.4M12.2 18.2v2.6M11.1 18.8l2.2 1.4M13.3 18.8l-2.2 1.4M16 18.2v2.6M14.9 18.8l2.2 1.4M17.1 18.8l-2.2 1.4"/>',
    storm: '<path d="M7.4 14.4h9.2a3.8 3.8 0 0 0 .4-7.6 5.8 5.8 0 0 0-11 1.4 3.3 3.3 0 0 0 1.4 6.2z"/><path d="M13.4 16.6l-2.8 4h3.1l-2.2 3.4"/>',
    fog: '<path d="M4.8 8.6c2-1.2 4 .9 6 0s4-1.1 6 0M5.8 12.4c2-1.2 4 .9 6 0s4-1.1 6 0M4.8 16.2c2-1.2 4 .9 6 0s4-1.1 6 0"/>',
    // 放风筝可行性图标（菱形风筝 + 骨架 + 尾巴 → 一眼认得出是风筝）；
    // kiteOff = 加一道斜线（不适合：不只靠颜色区分，高对比度 / 色弱也读得出来）。
    kite: '<path d="M12 2.4l5.6 6.4-5.6 8.4-5.6-8.4L12 2.4z"/><path d="M6.4 8.8h11.2M12 2.4v14.8"/><path d="M12 17.6c-1.6 1 .7 1.9-.6 3.2"/>',
    // 不适合去掉骨架、只留菱形 + 尾巴 + 斜线 → 20px 下不挤成一团。
    kiteOff: '<path d="M12 2.4l5.6 6.4-5.6 8.4-5.6-8.4L12 2.4z"/><path d="M12 17.6c-1.6 1 .7 1.9-.6 3.2"/><path d="M4.4 20.4l15.2-16.8"/>',
  };

  function glyphSvg(name, cls) {
    var body = GLYPHS[name] || GLYPHS.cloud;
    return (
      '<svg class="' + cls + '" viewBox="0 0 24 24" fill="none" stroke="currentColor" ' +
      'stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + body + "</svg>"
    );
  }

  function glyphFor(code, isDay) {
    var hit = CODES[code];
    var family = hit ? hit[1] : "cloudy";
    var spec = FAMILY[family] || FAMILY.cloudy;
    return isDay ? spec.glyph : spec.nightGlyph;
  }

  /* ---- 风级与放风筝判断（纯逻辑，便于单测）------------------------------ */

  /// 风速（km/h）→ 蒲福风级 0..12；缺数据返回 null（不写 0）。
  function beaufortOf(kmh) {
    if (kmh === null || kmh === undefined || !isFinite(kmh)) {
      return null;
    }
    var v = Math.max(0, kmh);
    var level = 0;
    for (var i = 0; i < BEAUFORT_MIN_KMH.length; i++) {
      if (v >= BEAUFORT_MIN_KMH[i]) {
        level = i + 1;
      }
    }
    return level;
  }

  /// 放风筝可行性：只有「风 3~4 级 + 无降水 + 阵风不过大」才适合，其余给出原因。
  /// 缺风速 → 返回 null（不猜、不写「无风」）。
  function kiteVerdict(now) {
    if (!now) {
      return null;
    }
    var level = beaufortOf(now.wind);
    if (level === null) {
      return null;
    }
    var hit = CODES[now.code];
    var family = hit ? hit[1] : "";
    var wet =
      family === "rain" ||
      family === "drizzle" ||
      family === "snow" ||
      family === "sleet" ||
      family === "storm" ||
      (now.precip !== null && now.precip > 0.2) ||
      (now.snow !== null && now.snow > 0);
    var reason;
    if (wet) {
      reason = "有降水";
    } else if (level < KITE_LEVEL_MIN) {
      reason = "风太小";
    } else if (level > KITE_LEVEL_MAX) {
      reason = "风太大";
    } else if (now.gust !== null && now.gust >= KITE_GUST_LIMIT_KMH) {
      reason = "阵风太强";
    } else {
      reason = "";
    }
    var ok = reason === "";
    return {
      ok: ok,
      level: level,
      reason: reason,
      label: ok ? "适合放风筝" : "不适合放风筝（" + reason + "）",
    };
  }

  /* ---- 天气外观（现象文字 / 图标 / 色调）--------------------------------- */

  /// 当前天气的外观描述：现象文字、图标字形（昼夜两套）、品牌色调 id（来自 manifest theme.providers）。
  /// v13 删除了整卡场景动画（docs/design/43 §二十），渲染只依赖这三样。
  function lookOf(model) {
    var now = model.now;
    var hit = CODES[now.code];
    var family = hit ? hit[1] : "cloudy";
    var night = now.isDay === 0;
    var spec = FAMILY[family] || FAMILY.cloudy;
    return {
      label: hit ? hit[0] : "未知",
      glyph: night ? spec.nightGlyph : spec.glyph,
      tint: spec.tint,
    };
  }

  /* ---- 渲染 -------------------------------------------------------------- */

  function q(self, selector) {
    return self.el.querySelector(selector);
  }

  function activeEntry(self) {
    for (var i = 0; i < self.entries.length; i++) {
      if (self.entries[i].key === self.active) {
        return self.entries[i];
      }
    }
    return self.entries[0] || null;
  }

  function renderAll(self) {
    if (!self.el) {
      return;
    }
    var entry = activeEntry(self);
    renderMeta(self, entry);
    renderPlaces(self);
    if (!entry || !entry.model) {
      self.look = null;
      renderEmpty(self, entry);
      return;
    }
    self.activeModel = entry.model;
    self.look = lookOf(entry.model);
    renderHero(self, entry);
    renderHours(self, entry);
    renderDays(self, entry);
    syncLayout(self);
  }

  function renderEmpty(self, entry) {
    q(self, ".wx-hero").innerHTML = '<div class="wx-empty">' + escapeHtml(entry && entry.error ? "暂时拿不到天气（检查网络）" : "正在获取天气…") + "</div>";
    q(self, ".wx-hours").innerHTML = "";
    q(self, ".wx-days").innerHTML = "";
  }

  /// 顶栏：当前地点名（单地点也显示）+ 更新时间。其他地点集中在 .wx-places 块里。
  function renderMeta(self, entry) {
    var container = q(self, ".wx-meta");
    var only = entry && ((entry.place && entry.place.label) || entry.query);
    var updated = entry && entry.model ? fmtClock(entry.model.now.time) : "—";
    container.innerHTML =
      '<span class="wx-place-name wx-place-single">' + escapeHtml(only || "当前位置") + "</span>" +
      '<span class="wx-updated">' + escapeHtml(updated) + " 更新</span>";
  }

  /// 除当前地点（列表首项）以外的其他地点。副屏无法点击 → 当前地点固定为配置列表第一项。
  function otherEntries(self) {
    var out = [];
    for (var i = 0; i < self.entries.length; i++) {
      if (self.entries[i].key !== self.active) {
        out.push(self.entries[i]);
      }
    }
    return out;
  }

  /// 其他地点块：竖向单列，同屏最多两行；超过两个时由 tick 轮换（副屏不能点击，无切换交互）。
  /// 少于两行时补一个占位行（is-ghost）→ 块高度固定，轮换不会顶动布局。
  function renderPlaces(self) {
    var container = q(self, ".wx-places");
    if (!container) {
      return;
    }
    var others = otherEntries(self);
    container.classList.toggle("is-empty", others.length === 0);
    if (!others.length) {
      container.innerHTML = "";
      self.placesPage = 0;
      return;
    }

    var pages = Math.ceil(others.length / PLACES_PAGE_SIZE);
    if (typeof self.placesPage !== "number" || self.placesPage < 0) {
      self.placesPage = 0;
    }
    self.placesPage = self.placesPage % pages;
    var start = self.placesPage * PLACES_PAGE_SIZE;
    var slice = others.slice(start, start + PLACES_PAGE_SIZE);

    var unit = unitOf(self.ctx);
    var rows = [];
    for (var j = 0; j < slice.length; j++) {
      var e = slice[j];
      var label = (e.place && e.place.label) || e.query;
      var hasModel = !!(e.model && e.model.now);
      var temp = hasModel ? fmtTemp(e.model.now.temp, unit) + "°" : "--°";
      var look = hasModel ? lookOf(e.model) : null;
      var day = hasModel && e.model.days && e.model.days.length ? e.model.days[0] : null;
      var tint = look ? providerHex(self.ctx, look.tint) : null;
      var glyph = look
        ? '<span class="wx-prow-glyph"' + (tint ? ' style="color:' + tint + '"' : "") +
          ">" + glyphSvg(look.glyph, "wx-glyph-svg") + "</span>"
        : "";
      var desc = hasModel ? look.label : e.error ? "暂无数据" : "获取中…";
      var hl = "";
      if (day && day.tmax !== null && day.tmin !== null) {
        hl =
          '<span class="wx-prow-hl">' +
          '<span class="wx-prow-hl-item"><i class="wx-prow-hk">高</i>' + escapeHtml(fmtTemp(day.tmax, unit)) + "°</span>" +
          '<span class="wx-prow-hl-item"><i class="wx-prow-hk">低</i>' + escapeHtml(fmtTemp(day.tmin, unit)) + "°</span>" +
          "</span>";
      }
      rows.push(
        '<div class="wx-prow" role="listitem">' +
        glyph +
        '<span class="wx-prow-name" title="' + escapeHtml(label) + '">' + escapeHtml(label) + "</span>" +
        '<span class="wx-prow-desc">' + escapeHtml(desc) + "</span>" +
        '<span class="wx-prow-temp">' + escapeHtml(temp) + "</span>" +
        hl +
        "</div>"
      );
    }
    while (rows.length < PLACES_PAGE_SIZE) {
      rows.push('<div class="wx-prow is-ghost" role="listitem" aria-hidden="true"></div>');
    }
    var count = others.length > PLACES_PAGE_SIZE
      ? '<span class="wx-sec-range">共 ' + others.length + " 个</span>"
      : "";
    container.innerHTML =
      '<div class="wx-sec-head"><span class="wx-sec-title">其他地点</span>' + count + "</div>" +
      '<div class="wx-place-list" role="list">' + rows.join("") + "</div>";
  }

  /// Hero：大温度 + 天气图标 + 现象 + 高 / 低温（精简：去体感 / 简报 / 天光弧）。
  function renderHero(self, entry) {
    var model = entry.model;
    var unit = unitOf(self.ctx);
    var look = self.look;
    var day = model.days.length ? model.days[0] : null;
    var now = model.now;

    var hilo = "";
    if (day) {
      hilo =
        '<span class="wx-hilo"><span class="wx-hilo-k">高</span>' + escapeHtml(fmtTemp(day.tmax, unit)) +
        '°<span class="wx-hilo-sep"></span><span class="wx-hilo-k">低</span>' + escapeHtml(fmtTemp(day.tmin, unit)) + "°</span>";
    }

    var tint = providerHex(self.ctx, look.tint);
    var glyphEl = '<span class="wx-hero-glyph">' + glyphSvg(look.glyph, "wx-glyph-svg") + "</span>";
    if (tint) {
      glyphEl = '<span class="wx-hero-glyph" style="color:' + tint + '">' + glyphSvg(look.glyph, "wx-glyph-svg") + "</span>";
    }

    // 次要信息行（v12）：体感温度 + 蒲福风级 + 放风筝可行性图标。缺数据的项整项不显示（不写 0）。
    var factParts = [];
    var factsLabel = "";
    if (now.feels !== null) {
      factParts.push(
        '<span class="wx-feels"><span class="wx-fact-k">体感</span>' + escapeHtml(fmtTemp(now.feels, unit)) + "°</span>"
      );
      factsLabel += "，体感 " + fmtTemp(now.feels, unit) + " 度";
    }
    var verdict = kiteVerdict(now);
    if (verdict) {
      factParts.push(
        '<span class="wx-fact-sep"></span>',
        '<span class="wx-wind"><span class="wx-fact-k">风</span><span class="wx-wind-lv">' + verdict.level + " 级</span></span>",
        '<span class="wx-kite ' + (verdict.ok ? "is-good" : "is-bad") + '" role="img" aria-label="' +
          escapeHtml(verdict.label) + '" title="' + escapeHtml(verdict.label) + '">' +
          glyphSvg(verdict.ok ? "kite" : "kiteOff", "wx-kite-svg") + "</span>"
      );
      factsLabel += "，风 " + verdict.level + " 级，" + verdict.label;
    }
    var facts = factParts.length
      ? '<div class="wx-hero-facts">' + factParts.join("") + "</div>"
      : "";

    q(self, ".wx-hero").innerHTML = [
      '<div class="wx-hero-main">',
      "  " + glyphEl,
      '  <span class="wx-temp"><span class="wx-temp-num">' + escapeHtml(fmtTemp(now.temp, unit)) + '</span><span class="wx-temp-unit">°' + unit + "</span></span>",
      "</div>",
      '<div class="wx-hero-sub">',
      '  <span class="wx-desc">' + escapeHtml(look.label) + "</span>",
      "  " + hilo,
      "</div>",
      facts,
    ].join("");

    q(self, ".wx-hero").setAttribute(
      "aria-label",
      "当前天气：" + look.label + " " + fmtTemp(now.temp, unit) + " 度" +
      (day ? "，最高 " + fmtTemp(day.tmax, unit) + " 最低 " + fmtTemp(day.tmin, unit) : "") + factsLabel
    );
  }

  /// 24 小时：纯温度趋势曲线（渐变面积 + 现在圆点 + 刻度时间/温度）——
  /// 去掉了降水概率柱 / 日出日落竖线 / 虚线分隔 / 图例，只保留「温度怎么变」。
  function renderHours(self, entry) {
    var model = entry.model;
    var unit = unitOf(self.ctx);
    var hours = model.hours;
    var section = q(self, ".wx-hours");
    if (!hours.length) {
      section.innerHTML = "";
      return;
    }

    var minT = Infinity;
    var maxT = -Infinity;
    hours.forEach(function (h) {
      var t = toUnit(h.temp, unit);
      if (t === null) {
        return;
      }
      minT = Math.min(minT, t);
      maxT = Math.max(maxT, t);
    });
    if (!isFinite(minT) || !isFinite(maxT)) {
      minT = 0;
      maxT = 1;
    }
    var lo = minT;
    var hi = maxT;
    if (hi - lo < 1) {
      hi = lo + 1;
    }

    // 图表坐标系：viewBox 240×44 —— 曲线带 y 6..36（面积收在 y 42），刻度标签另成一行。
    var n = hours.length;
    var span = Math.max(1, n - 1);
    var pts = [];
    for (var i = 0; i < n; i++) {
      var t = toUnit(hours[i].temp, unit);
      var y = t === null ? 22 : 36 - ((t - lo) / (hi - lo)) * 30;
      pts.push([Math.round(((i * 232) / span + 4) * 10) / 10, Math.round(y * 10) / 10]);
    }
    var line = smoothPath(pts);
    var area = line + " L" + pts[n - 1][0] + ",42 L" + pts[0][0] + ",42 Z";

    // 刻度索引：按卡片宽度选步长（窄卡标签会撞在一起），并保证末项与前一项隔得够开。
    var tickIdx = tickPlan(n, cardWidth(self));

    var ticks = [];
    for (var tj = 0; tj < tickIdx.length; tj++) {
      var j = tickIdx[tj];
      var tx = pts[j] ? pts[j][0] : 4;
      var left = (tx / 240) * 100;
      var edgeCls = tj === 0 ? " is-start" : tj === tickIdx.length - 1 ? " is-end" : "";
      ticks.push(
        '<span class="wx-tick' + (j === 0 ? " is-now" : "") + edgeCls + '" style="left:' + left.toFixed(1) + '%">' +
        '<span class="wx-tick-time">' + escapeHtml(j === 0 ? "现在" : hours[j].label) + "</span>" +
        '<span class="wx-tick-temp">' + escapeHtml(fmtTemp(hours[j].temp, unit)) + "°</span></span>"
      );
    }

    section.innerHTML = [
      '<div class="wx-sec-head"><span class="wx-sec-title">未来 24 小时</span>',
      '<span class="wx-sec-range">气温 ' + escapeHtml(String(Math.round(minT))) + "° ~ " + escapeHtml(String(Math.round(maxT))) + "°</span></div>",
      '<div class="wx-chart">',
      '  <div class="wx-chart-plot">',
      '    <svg class="wx-chart-svg" viewBox="0 0 240 44" preserveAspectRatio="none" aria-hidden="true">',
      '      <defs><linearGradient id="wx-area-fade" x1="0" y1="0" x2="0" y2="1">',
      '        <stop class="wx-area-stop" offset="0"/>',
      '        <stop class="wx-area-stop-end" offset="1"/>',
      "      </linearGradient></defs>",
      '      <path class="wx-chart-area" d="' + area + '"/>',
      '      <path class="wx-chart-line" d="' + line + '" vector-effect="non-scaling-stroke"/>',
      "    </svg>",
      '    <span class="wx-now-dot" aria-hidden="true" style="left:' + ((pts[0][0] / 240) * 100).toFixed(1) + "%;top:" + ((pts[0][1] / 44) * 100).toFixed(1) + '%"></span>',
      "  </div>",
      '  <div class="wx-chart-labels">' + ticks.join("") + "</div>",
      "</div>",
    ].join("");

    section.setAttribute(
      "aria-label",
      "未来 24 小时气温趋势：" +
      hours.slice(0, 6).map(function (h) {
        return h.label + " " + fmtTemp(h.temp, unit) + " 度";
      }).join("，") + "；最低 " + Math.round(minT) + " 度，最高 " + Math.round(maxT) + " 度"
    );
  }

  /// 24h 曲线的刻度索引（纯逻辑，供测试钉住）：步长随卡片宽度递减，末项取最后一格
  /// （与上一个刻度靠得太近就去掉上一个，避免窄卡末尾两个标签叠在一起）。
  function tickPlan(n, widthPx) {
    if (!n) {
      return [];
    }
    var stride = widthPx >= 520 ? 6 : widthPx >= 320 ? 8 : 12;
    var out = [];
    for (var i = 0; i < n; i += stride) {
      out.push(i);
    }
    if (n > 1 && out[out.length - 1] !== n - 1) {
      var gap = n - 1 - out[out.length - 1];
      if (out.length > 1 && gap < Math.max(2, Math.floor(stride / 2))) {
        out.pop();
      }
      out.push(n - 1);
    }
    return out;
  }

  /// 卡片 CSS 宽度（拿不到就按宽卡算，宁可多给几个刻度）。
  function cardWidth(self) {
    var size = self.ctx.size || {};
    return size.w || 688;
  }

  /// 温度曲线的平滑路径（中点二次贝塞尔）。
  function smoothPath(pts) {
    if (!pts.length) {
      return "";
    }
    if (pts.length === 1) {
      return "M" + pts[0][0] + "," + pts[0][1];
    }
    var d = "M" + pts[0][0] + "," + pts[0][1];
    for (var i = 1; i < pts.length - 1; i++) {
      var mx = (pts[i][0] + pts[i + 1][0]) / 2;
      var my = (pts[i][1] + pts[i + 1][1]) / 2;
      d += " Q" + pts[i][0] + "," + pts[i][1] + " " + mx + "," + my;
    }
    var last = pts[pts.length - 1];
    d += " L" + last[0] + "," + last[1];
    return d;
  }

  /// 7 天（v14 行式）：每行从左到右 = 星期 + 天气图标 + 降水概率 + 横条（全周公共温标）+ 低/高温数字。
  /// - 横条底槽 = 整周温区，实心段 = 当天 [最低, 最高]（低温在左、高温在右）→ 位置与长度直接看出冷热走势；
  ///   颜色只做辅助（中点全周位置分冷 / 暖），数字独立可读。
  function renderDays(self, entry) {
    var model = entry.model;
    var unit = unitOf(self.ctx);
    var cool = providerHex(self.ctx, "temp-cool");
    var warm = providerHex(self.ctx, "temp-warm");
    var lo = Infinity;
    var hi = -Infinity;
    model.days.forEach(function (d) {
      if (d.tmin !== null) {
        lo = Math.min(lo, toUnit(d.tmin, unit));
      }
      if (d.tmax !== null) {
        hi = Math.max(hi, toUnit(d.tmax, unit));
      }
    });
    if (!isFinite(lo) || !isFinite(hi) || hi <= lo) {
      lo = 0;
      hi = 1;
    }
    var range = hi - lo;

    function colorFor(low, high) {
      if (!cool || !warm) {
        return "currentColor";
      }
      // 用当天温度区间的中点在全周温区里的位置分冷 / 暖两色（蓝 → 橙）。
      // 不做蓝橙插值（中点会混成灰）；精确数值由竖条旁的数字负责，颜色只做一眼冷热。
      var mid = (low === null ? high : high === null ? low : (low + high) / 2);
      if (mid === null) {
        return cool;
      }
      return clamp((mid - lo) / range, 0, 1) < 0.5 ? cool : warm;
    }

    var cells = [];
    for (var i = 0; i < model.days.length; i++) {
      var d = model.days[i];
      var low = toUnit(d.tmin, unit);
      var high = toUnit(d.tmax, unit);
      // 横条：全周最低 = 0%、最高 = 100%（从左向右定位，0 = 最冷）。
      var bottom = low === null ? 0 : clamp(((low - lo) / range) * 100, 0, 100);
      var height = low === null || high === null ? 8 : Math.max(6, ((high - low) / range) * 100);
      if (bottom + height > 100) {
        height = Math.max(4, 100 - bottom);
      }
      var fill = low === null && high === null ? "var(--text-tertiary)" : colorFor(low, high);
      var pop = d.pop === null || d.pop < 20 ? "" : '<i class="wx-drop"></i>' + Math.round(d.pop) + "%";
      var popTitle = d.pop === null || d.pop < 20 ? "" : ' title="降水概率 ' + Math.round(d.pop) + '%"';
      cells.push(
        '<div class="wx-day' + (i === 0 ? " is-today" : "") + '" role="listitem">',
        '<div class="wx-day-info">',
        '<span class="wx-day-name">' + escapeHtml(i === 0 ? "今天" : weekDayOf(d.date)) + "</span>",
        '<span class="wx-day-glyph">' + glyphSvg(glyphFor(d.code, true), "wx-glyph-svg") + "</span>",
        // 降水概率列恒定占位（没到 20% 就给空元素）—— 否则网格列会往前错一格，温标条左右不齐。
        '<span class="wx-day-pop"' + popTitle + ">" + pop + "</span>",
        "</div>",
        '<div class="wx-day-vwrap">',
        '<span class="wx-day-vbar" role="img" aria-label="当天气温范围 ' + escapeHtml(fmtTemp(d.tmin, unit)) + " 到 " +
          escapeHtml(fmtTemp(d.tmax, unit)) + ' 度"><i class="wx-day-vfill" style="--wx-day-lo:' + bottom.toFixed(1) +
          "%;--wx-day-span:" + height.toFixed(1) + "%;background:" + fill + '"></i></span>',
        '<span class="wx-day-vnums">',
        '<span class="wx-day-low">' + escapeHtml(fmtTemp(d.tmin, unit)) + "°</span>",
        '<span class="wx-day-high">' + escapeHtml(fmtTemp(d.tmax, unit)) + "°</span>",
        "</span>",
        "</div>",
        "</div>"
      );
    }
    q(self, ".wx-days").innerHTML = [
      '<div class="wx-sec-head"><span class="wx-sec-title">未来 7 天</span>',
      '<span class="wx-sec-range">全周 ' + escapeHtml(String(Math.round(lo))) + "° ~ " + escapeHtml(String(Math.round(hi))) + "°</span></div>",
      '<div class="wx-day-list" role="list">' + cells.join("") + "</div>",
    ].join("");
    q(self, ".wx-days").setAttribute("aria-label", "未来 7 天预报：每天显示最低到最高温度，竖条按全周 " + Math.round(lo) + " 到 " + Math.round(hi) + " 度定位");
  }

  /* ---- 尺寸 / 布局（块级降级）-------------------------------------------- */

  // 变体：保留哪些块（按价值从高到低）。丢弃顺序 = days → hours。
  // 多地点时最前面还有「其他地点」块：它比预报更晚才丢（最后只剩它与 Hero）。
  var VARIANT_SETS = [
    ["hours", "days"],
    ["hours"],
    [],
  ];
  var VARIANT_SETS_PLACES = [
    ["places", "hours", "days"],
    ["places", "hours"],
    ["places"],
    [],
  ];
  var ALL_BLOCKS = ["places", "hours", "days"];

  /// 单地点时沿用旧变体集合（places 块隐藏，不参与降级）；多地点才把 places 算进去。
  function variantSets(self) {
    return self.entries && self.entries.length > 1 ? VARIANT_SETS_PLACES : VARIANT_SETS;
  }

  function setBlocks(self, set) {
    for (var i = 0; i < ALL_BLOCKS.length; i++) {
      var el = q(self, ".wx-" + ALL_BLOCKS[i]);
      if (el) {
        el.classList.toggle("is-off", set.indexOf(ALL_BLOCKS[i]) < 0);
      }
    }
    self.blocks = set.slice();
    self.variant = indexOfSet(variantSets(self), set);
  }

  function indexOfSet(sets, set) {
    for (var i = 0; i < sets.length; i++) {
      if (sets[i].join(",") === set.join(",")) {
        return i;
      }
    }
    return -1;
  }

  /// 与 SDK 的 measureNaturalHeight() **同源**的量法：把 scope 临时脱钩撑满（data-fill=0）
  /// 后量它的高度 → 得到的正是「内容自然高度」（我们上报给宿主、宿主又回灌给我们的那个值）。
  function measureNaturalHeight(self) {
    var root = self.el;
    var scope = root && root.parentElement ? root.parentElement.parentElement : null;
    if (!scope) {
      return 0;
    }
    var doc = scope.ownerDocument || document;
    var html = doc.documentElement;
    var prevFill = html.dataset ? html.dataset.fill : undefined;
    if (html.dataset) {
      html.dataset.fill = "0";
    }
    var h = scope.getBoundingClientRect().height;
    if (html.dataset) {
      html.dataset.fill = prevFill === undefined ? "1" : prevFill;
    }
    return Math.ceil(h);
  }

  /// 各段的自然高度（逐段量，不靠 flex 布局反推 —— 那样量出来的值不可信）。
  ///
  /// 关键：被隐藏（is-off）的块必须**先显示再量**（display:none 的元素量出来是 0），
  /// 否则「完整布局需要多高」会被当前变体污染 → 降档判断失真。
  function measurePieces(self) {
    var out = { meta: 0, hero: 0, places: 0, hours: 0, days: 0 };
    var meta = q(self, ".wx-meta");
    var hero = q(self, ".wx-hero");
    if (meta) {
      out.meta = meta.getBoundingClientRect().height;
    }
    if (hero) {
      // Hero 是 flex:1（会拉伸），量它的自然高度需临时脱钩。
      var prevFlex = hero.style.flex;
      hero.style.flex = "0 0 auto";
      out.hero = hero.getBoundingClientRect().height;
      hero.style.flex = prevFlex;
    }
    var blocks = ALL_BLOCKS;
    var hidden = [];
    var frozen = [];
    try {
      for (var i = 0; i < blocks.length; i++) {
        var el = q(self, ".wx-" + blocks[i]);
        if (!el) {
          continue;
        }
        if (el.classList.contains("is-off")) {
          el.classList.remove("is-off");
          hidden.push(el);
        }
        // v14：数据块会随富余高度增长（flex-grow）→ 量「自然高度」必须临时脱钩，
        // 否则量到的是被撑开后的高度，卡片缩小后永远「装得下」→ 块级降档失效。
        frozen.push([el, el.style.flex]);
        el.style.flex = "0 0 auto";
        out[blocks[i]] = el.getBoundingClientRect().height;
      }
    } finally {
      // 异常也要还原：停在 0 0 auto 会让卡片永久不再拉伸。
      for (var f = 0; f < frozen.length; f++) {
        frozen[f][0].style.flex = frozen[f][1];
      }
      for (var h = 0; h < hidden.length; h++) {
        hidden[h].classList.add("is-off");
      }
    }
    return out;
  }

  /// 某个块组合下，内容区需要的总高（累加各段 + 间隙 + 内边距）。
  function requiredHeight(pieces, set) {
    var h = pieces.meta + pieces.hero;
    h += 32; // .wx-content 的上下内边距
    h += 8; // Hero 底部内边距
    for (var i = 0; i < set.length; i++) {
      h += pieces[set[i]] || 0;
    }
    h += Math.max(0, set.length - 1) * 12; // 数据块之间的间隙
    return h;
  }

  /// 选块组合：**默认保持完整布局**，只在卡片被用户主动缩小时降档；装得下就立刻升回来。
  ///
  /// **防塌缩**（关键，docs/design/43 §九.4）：网格模式下宿主按插件上报的自然高度给
  /// iframe，bodyH ≈ 我们自己的自然高度 → 一旦因「装不下」丢块 → 上报变矮 → 宿主变矮 →
  /// 更装不下 → 无限塌缩。所以**降档**只认外部压力：bodyH 与我们当前变体的自然高度
  /// 不相等（不是我们自己造成的「回声」）。
  /// **升档**不需要额外守卫：升档让「需要的高度」变大，而网格模式下 bodyH 恰好等于当前
  /// 变体的自然高度 → 上一档永远「装不下」→ 自激升档不可能发生；自由布局下装得下就该升。
  /// 旧实现升档还要求 bodyH 单次增量 > 40px —— 拖拽是一帧一帧来的（每帧几像素），
  /// 永远跨不过去 → 拖小再拖回原大小就永久卡在低档（2026-12-18 真机：重启前都不恢复）。
  function syncLayout(self) {
    var el = self.el;
    if (!el) {
      return;
    }
    var size = self.ctx.size || {};
    var bodyH = size.h || 0;
    if (bodyH <= 0) {
      return;
    }
    var pieces = measurePieces(self);
    var sets = variantSets(self);
    var idx = indexOfSet(sets, self.blocks || sets[0]);
    if (idx < 0) {
      // 地点列表在单 / 多之间切换后旧变体不在新集合里 → 从完整布局重新判定。
      idx = 0;
      setBlocks(self, sets[0]);
    }
    var last = sets.length - 1;

    // **区分网格模式与自由布局**（真实契约的关键，见 docs/design/43 §九.5）：
    // - 网格模式：宿主把 iframe 高度设成**我们上报的自然高度** → 收到的 bodyH 与我们
    //   当前的自然高度一致 → 这是「我们自己造成的高度」，**不能据此降档**（否则自激塌缩）。
    // - 自由布局：宿主给的是用户拖出来的高度，与我们的自然高度无关 → 这才是该降档的信号。
    //
    // 「我们的自然高度」用与 SDK measureNaturalHeight() **同源**的量法（scope 脱钩撑满后量），
    // 否则两个数不在同一坐标系上，比不出来。
    var natural = measureNaturalHeight(self);
    var echoed = natural > 0 && Math.abs(bodyH - natural) <= 3;
    var userShaped = !echoed;

    if (userShaped) {
      // 用户把卡片缩到了我们自然高度以下 → 降档（块级，绝不露半行）。
      while (idx < last && requiredHeight(pieces, sets[idx]) > bodyH + FIT_TOLERANCE) {
        idx++;
        setBlocks(self, sets[idx]);
      }
    }
    // 升档：只要上一档装得下就升（与降档同一容差 → 不会在阈值上来回抖）。
    // 逐帧拖拽是常态 → 判据只能是「现在装得下吗」，不能是「这一帧比上一帧涨了多少」。
    while (idx > 0 && requiredHeight(pieces, sets[idx - 1]) <= bodyH + FIT_TOLERANCE) {
      idx--;
      setBlocks(self, sets[idx]);
    }
    self.reportedHeight = natural;
  }

  /// 其他地点轮换：超过 2 个时每 PLACES_ROTATE_TICKS 拍翻一页（副屏不能点击）。
  /// 块被高度/宽度降级隐藏时不轮换（省得白忙）。
  function rotatePlaces(self) {
    if (self.ticks % PLACES_ROTATE_TICKS !== 0) {
      return;
    }
    var others = otherEntries(self);
    if (others.length <= PLACES_PAGE_SIZE) {
      return;
    }
    var block = q(self, ".wx-places");
    if (!block || block.classList.contains("is-off") || block.classList.contains("is-empty")) {
      return;
    }
    self.placesPage = (self.placesPage || 0) + 1;
    renderPlaces(self);
  }

  /// 秒级节拍：1/30 拍做「过期重拉」，其余拍只管其他地点轮换。
  function tick(self) {
    self.ticks++;
    rotatePlaces(self);
    if (self.ticks % 30 !== 0) {
      return;
    }
    var now = Date.now();
    self.entries.forEach(function (entry) {
      var limit = entry.key === self.active ? 10 * 60000 : 30 * 60000;
      if (!entry.loading && (!entry.model || now - entry.at > limit)) {
        refreshEntry(self, entry);
      }
    });
  }

  /* ---- 数据调度 ---------------------------------------------------------- */

  /// 设置里的地点 → 统一的 spec 列表。
  /// 2026-12-19：新格式是 places 数组（{kind:"auto"} / {kind:"place", name, region, lat, lon}）；
  /// 旧设置文件里的逗号分隔字符串仍按原规则兼容（自动定位别名 / 只有名称的条目）。
  function parseLocations(settings) {
    var raw = (settings || {}).locations;
    var out = [];
    var seen = {};

    function push(spec) {
      if (!spec || seen[spec.key]) {
        return false;
      }
      seen[spec.key] = true;
      out.push(spec);
      return out.length >= CACHE_LIMIT;
    }

    if (Array.isArray(raw)) {
      for (var i = 0; i < raw.length; i++) {
        var item = raw[i];
        if (!item || typeof item !== "object") {
          continue;
        }
        if (item.kind === "auto" || item.auto === true) {
          if (push({ key: AUTO_KEY, query: "自动定位", auto: true })) {
            break;
          }
          continue;
        }
        var name = String(item.name || "").trim();
        var region = String(item.region || "").trim();
        var lat = num(item.lat);
        var lon = num(item.lon);
        if (lat !== null && lon !== null) {
          var label = name ? joinLabel(region, name) : region;
          if (push({
            key: "place:" + lat.toFixed(3) + "," + lon.toFixed(3),
            query: label || name,
            auto: false,
            label: label || name,
            lat: lat,
            lon: lon,
          })) {
            break;
          }
        } else if (name) {
          if (push({ key: "q:" + name, query: name, auto: false })) {
            break;
          }
        }
      }
    } else {
      var parts = String(raw || "").split(/[,，、;；\n]/);
      for (var j = 0; j < parts.length; j++) {
        var text = parts[j].trim();
        if (!text) {
          continue;
        }
        var isAuto = AUTO_ALIASES.indexOf(text.toLowerCase()) >= 0 || AUTO_ALIASES.indexOf(text) >= 0;
        if (isAuto) {
          if (push({ key: AUTO_KEY, query: "自动定位", auto: true })) {
            break;
          }
        } else if (push({ key: "q:" + text, query: text, auto: false })) {
          break;
        }
      }
    }

    if (!out.length) {
      out.push({ key: AUTO_KEY, query: "自动定位", auto: true });
    }
    return out;
  }

  function locationsKey(settings) {
    return parseLocations(settings)
      .map(function (spec) {
        return spec.key;
      })
      .join("|");
  }

  function resolvePlace(self, spec, cachedPlace) {
    if (spec.auto) {
      return locateAuto(self.ctx)
        .then(function (place) {
          return { key: spec.key, query: spec.query, label: place.label, lat: place.lat, lon: place.lon };
        })
        .catch(function (err) {
          if (cachedPlace) {
            return cachedPlace;
          }
          throw err;
        });
    }
    // places 里带坐标的条目直接使用，不再地理编码（设置里选候选时已经解析好）。
    if (typeof spec.lat === "number" && typeof spec.lon === "number") {
      return Promise.resolve({
        key: spec.key,
        query: spec.query,
        label: spec.label || spec.query,
        lat: spec.lat,
        lon: spec.lon,
      });
    }
    return geocode(self.ctx, spec.query).then(function (place) {
      return { key: spec.key, query: spec.query, label: place.label, lat: place.lat, lon: place.lon };
    });
  }

  function refreshEntry(self, entry) {
    if (entry.loading) {
      return Promise.resolve();
    }
    entry.loading = true;
    var placePromise = entry.place ? Promise.resolve(entry.place) : resolvePlace(self, entry.spec, null);
    return placePromise
      .then(function (place) {
        entry.place = place;
        return fetchWeather(self.ctx, place).then(function (model) {
          entry.model = model;
          entry.at = Date.now();
          entry.stale = false;
          entry.error = false;
          writeCache(self);
        });
      })
      .catch(function () {
        entry.error = !entry.model;
        entry.stale = !!entry.model;
      })
      .then(function () {
        entry.loading = false;
        renderAll(self);
      });
  }

  function reloadLocations(self) {
    var specs = parseLocations(self.ctx.settings);
    var previous = {};
    self.entries.forEach(function (entry) {
      previous[entry.key] = entry;
    });

    self.entries = specs.map(function (spec) {
      var old = previous[spec.key];
      return {
        key: spec.key,
        query: spec.query,
        auto: spec.auto,
        spec: spec,
        place: old ? old.place : null,
        model: old ? old.model : null,
        at: old ? old.at : 0,
        stale: old ? old.stale : false,
        error: false,
        loading: false,
      };
    });

    // 副屏不能点击 → 当前地点固定为配置列表第一项（不再读旧 active 状态）。
    self.active = self.entries.length ? self.entries[0].key : AUTO_KEY;

    renderAll(self);
    var jobs = self.entries.map(function (entry) {
      return refreshEntry(self, entry);
    });
    return Promise.all(jobs);
  }

  function readCache(self) {
    return self.ctx.storage
      .get(CACHE_KEY)
      .catch(function () {
        return null;
      })
      .then(function (map) {
        self.cache = map && typeof map === "object" ? map : {};
      });
  }

  function writeCache(self) {
    try {
      var map = {};
      self.entries.forEach(function (entry) {
        if (entry.model && entry.place) {
          map[entry.key] = { place: entry.place, model: entry.model, at: entry.at };
        }
      });
      self.ctx.storage.set(CACHE_KEY, map).catch(function () {});
    } catch (err) {
      // 缓存失败无所谓：下次重新拉取。
    }
  }

  function hydrateFromCache(self) {
    var specs = parseLocations(self.ctx.settings);
    self.entries = specs.map(function (spec) {
      var hit = self.cache && self.cache[spec.key];
      return {
        key: spec.key,
        query: spec.query,
        auto: spec.auto,
        spec: spec,
        place: hit ? hit.place : null,
        model: hit ? hit.model : null,
        at: hit ? hit.at : 0,
        stale: !!hit,
        error: false,
        loading: false,
      };
    });
    self.active = self.entries.length ? self.entries[0].key : AUTO_KEY;
  }

  /* ---- 生命周期 ---------------------------------------------------------- */

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.entries = [];
      this.active = AUTO_KEY;
      this.cache = {};
      this.look = null;
      this.activeModel = null;
      this.ticks = 0;
      this.variant = 0;
      this.blocks = VARIANT_SETS[0];
      // 其他地点轮换页码。
      this.placesPage = 0;

      ctx.root.innerHTML = [
        '<div class="weather">',
        '  <div class="wx-content">',
        '    <div class="wx-meta"></div>',
        '    <div class="wx-hero" role="status"></div>',
        '    <div class="wx-data">',
        '      <div class="wx-places"></div>',
        '      <div class="wx-hours"></div>',
        '      <div class="wx-days"></div>',
        "    </div>",
        "  </div>",
        "</div>",
      ].join("");
      this.el = ctx.root.querySelector(".weather");
    },

    start: function () {
      var self = this;
      readCache(this)
        .then(function () {
          hydrateFromCache(self);
          renderAll(self);
          return reloadLocations(self);
        })
        .catch(function () {
          renderAll(self);
        });
      this.timer = this.ctx.setInterval(function () {
        tick(self);
      }, 1000);
    },

    onSettingsChanged: function (settings) {
      var previous = locationsKey(this.ctx.settings);
      this.ctx.settings = settings;
      if (locationsKey(settings) !== previous) {
        reloadLocations(this).catch(function () {});
      } else {
        renderAll(this);
      }
    },

    onSizeChanged: function () {
      syncLayout(this);
    },

    dispose: function () {
      if (this.timer) {
        this.ctx.clearInterval(this.timer);
        this.timer = null;
      }
    },
  });
})();
