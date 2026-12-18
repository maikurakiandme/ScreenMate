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

  // 族 → （白天字形，夜间字形，天空色板，图标 tint）
  var FAMILY = {
    clear: { glyph: "sun", nightGlyph: "moon", sky: "sky-day", tint: "sun" },
    partly: { glyph: "suncloud", nightGlyph: "cloud", sky: "sky-day", tint: "cloud" },
    cloudy: { glyph: "cloud", nightGlyph: "cloud", sky: "sky-overcast", tint: "cloud" },
    fog: { glyph: "fog", nightGlyph: "fog", sky: "sky-overcast", tint: "fog" },
    drizzle: { glyph: "drizzle", nightGlyph: "drizzle", sky: "sky-rain", tint: "rain" },
    rain: { glyph: "rain", nightGlyph: "rain", sky: "sky-rain", tint: "rain" },
    sleet: { glyph: "sleet", nightGlyph: "sleet", sky: "sky-snow", tint: "rain" },
    snow: { glyph: "snow", nightGlyph: "snow", sky: "sky-snow", tint: "snow" },
    storm: { glyph: "storm", nightGlyph: "storm", sky: "sky-storm", tint: "bolt" },
  };

  var AUTO_ALIASES = ["自动定位", "自动", "当前位置", "auto"];
  var AUTO_KEY = "auto";
  var CACHE_KEY = "weather.cache";
  var ACTIVE_KEY = "weather.active";
  var CACHE_LIMIT = 8;
  var WEEK = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];
  var WIND_NAMES = ["北", "东北偏北", "东北", "东北偏东", "东", "东南偏东", "东南", "东南偏南", "南", "西南偏南", "西南", "西南偏西", "西", "西北偏西", "西北", "西北偏北"];
  var WIND_LEVELS = [1, 5, 11, 19, 28, 38, 49, 61, 74, 88, 102, 117];
  var MOON_NAMES = ["新月", "娥眉月", "上弦月", "盈凸月", "满月", "亏凸月", "下弦月", "残月"];

  // 高度降级：块级（不是行级）→ 不可能露半行（变体集合定义见「尺寸 / 布局」段）。
  var FIT_TOLERANCE = 8;
  // 地平线在卡片高度上的位置（百分比）→ 日月弧与辉光都围着它走。
  var HORIZON_PCT = 44;
  // 日 / 月（及其光晕）允许到达的最高位置（百分比）→ 不得掉进数据区
  // （离 24h 曲线太近会被误读成图表数据点 → 截图实证）。
  var SKY_MAX_PCT = 24;
  // 降水/雪的循环 tile 高（CSS 像素）→ 必须与 CSS 里的 translateY 数值一致（无缝循环）。
  var TILE = 56;
  // 粒子瓦片宽度（CSS 像素）：平铺重复的周期。固定像素 = 不随卡片宽高比拉伸/压扁。
  var RAIN_TILE_W = 480;
  var SNOW_TILE_W = 320;
  var STAR_TILE_W = 280;
  var STAR_TILE_H = 160;
  // 云的盒子宽高比（CSS aspect-ratio）→ 云团形状永远不被卡片比例拉扁。
  var CLOUD_ASPECT = 2.4;
  var sceneSeedGlobal = 0;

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

  function dash(v) {
    return v === null || v === undefined || v === "" ? "—" : String(v);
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

  function animationsOn(ctx) {
    return (ctx.settings || {}).animations !== false;
  }

  /// 固定 seed 的伪随机（LCG）：粒子位置稳定 → 刷新不跳。
  function rng(seed) {
    var s = (seed >>> 0) || 1;
    return function () {
      s = (Math.imul(s, 1664525) + 1013904223) >>> 0;
      return s / 4294967296;
    };
  }

  function hashKey(text) {
    var h = 2166136261;
    for (var i = 0; i < text.length; i++) {
      h ^= text.charCodeAt(i);
      h = Math.imul(h, 16777619);
    }
    return h >>> 0;
  }

  /* ---- 颜色（运行时计算，源码零字面量）---------------------------------- */

  function providerHex(ctx, id) {
    var providers = (ctx.theme && ctx.theme.providers) || {};
    var hit = providers[id];
    var v = hit && hit.accent;
    return typeof v === "string" && v.charAt(0) === "#" ? v : null;
  }

  function providerToHex(ctx, id) {
    var providers = (ctx.theme && ctx.theme.providers) || {};
    var hit = providers[id];
    var v = hit && hit.accentTo;
    return typeof v === "string" && v.charAt(0) === "#" ? v : null;
  }

  function rgbOf(hex) {
    if (typeof hex !== "string" || hex.length < 7) {
      return null;
    }
    return [parseInt(hex.slice(1, 3), 16), parseInt(hex.slice(3, 5), 16), parseInt(hex.slice(5, 7), 16)];
  }

  function hexOf(rgb) {
    function ch(v) {
      var x = clamp(Math.round(v), 0, 255).toString(16);
      return x.length < 2 ? "0" + x : x;
    }
    return "#" + ch(rgb[0]) + ch(rgb[1]) + ch(rgb[2]);
  }

  /// 两色插值（运行时算中间色 → 不需要 manifest 里多存一档）。
  function mix(a, b, t) {
    var ca = rgbOf(a);
    var cb = rgbOf(b);
    if (!ca || !cb) {
      return a || b;
    }
    return hexOf([ca[0] + (cb[0] - ca[0]) * t, ca[1] + (cb[1] - ca[1]) * t, ca[2] + (cb[2] - ca[2]) * t]);
  }

  /// 压暗（乘法，保留色相）。
  function shade(hex, factor) {
    var c = rgbOf(hex);
    if (!c) {
      return hex;
    }
    return hexOf([c[0] * factor, c[1] * factor, c[2] * factor]);
  }

  /// 透明度变体 = hex + 两位 alpha 后缀（8 位 hex）。
  function alpha(hex, a) {
    return typeof hex === "string" && hex.charAt(0) === "#" && hex.length === 7 ? hex + a : hex;
  }

  /// 色相旋转（彩虹用）：运行时数值计算，源码里不出现颜色字面量。
  function hueRotate(hex, deg) {
    var rgb = rgbOf(hex);
    if (!rgb) {
      return hex;
    }
    var r = rgb[0] / 255;
    var g = rgb[1] / 255;
    var b = rgb[2] / 255;
    var max = Math.max(r, g, b);
    var min = Math.min(r, g, b);
    var l = (max + min) / 2;
    var h = 0;
    var s = 0;
    if (max !== min) {
      var d = max - min;
      s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
      if (max === r) {
        h = (g - b) / d + (g < b ? 6 : 0);
      } else if (max === g) {
        h = (b - r) / d + 2;
      } else {
        h = (r - g) / d + 4;
      }
      h /= 6;
    }
    h = (((h * 360 + deg) % 360) + 360) % 360 / 360;
    function hue2rgb(p, q, t) {
      if (t < 0) {
        t += 1;
      }
      if (t > 1) {
        t -= 1;
      }
      if (t < 1 / 6) {
        return p + (q - p) * 6 * t;
      }
      if (t < 1 / 2) {
        return q;
      }
      if (t < 2 / 3) {
        return p + (q - p) * (2 / 3 - t) * 6;
      }
      return p;
    }
    var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
    var p = 2 * l - q;
    function ch(v) {
      var x = Math.round(v * 255);
      var str = x.toString(16);
      return str.length < 2 ? "0" + str : str;
    }
    return "#" + ch(hue2rgb(p, q, h + 1 / 3)) + ch(hue2rgb(p, q, h)) + ch(hue2rgb(p, q, h - 1 / 3));
  }

  /* ---- 时间 / 风向 / 等级 ----------------------------------------------- */

  function minutesOf(hhmm) {
    if (!hhmm || hhmm.length < 5) {
      return null;
    }
    var parts = hhmm.slice(0, 5).split(":");
    var h = parseInt(parts[0], 10);
    var m = parseInt(parts[1], 10);
    return isFinite(h) && isFinite(m) ? h * 60 + m : null;
  }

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

  function relTime(ts, now) {
    if (!ts) {
      return "未更新";
    }
    var diff = Math.max(0, Math.floor((now - ts) / 60000));
    if (diff < 1) {
      return "刚刚更新";
    }
    if (diff < 60) {
      return diff + " 分钟前更新";
    }
    return Math.floor(diff / 60) + " 小时前更新";
  }

  function pick(list, index) {
    return list && list.length > index ? list[index] : null;
  }

  function compass(deg) {
    if (deg === null) {
      return { name: "—", turn: 0 };
    }
    var index = Math.round(deg / 22.5) % 16;
    return { name: WIND_NAMES[index], turn: Math.round(deg) + 180 };
  }

  function windLevel(kmh) {
    if (kmh === null) {
      return null;
    }
    for (var i = 0; i < WIND_LEVELS.length; i++) {
      if (kmh < WIND_LEVELS[i]) {
        return i;
      }
    }
    return WIND_LEVELS.length;
  }

  function uvWord(uv) {
    if (uv === null) {
      return "";
    }
    if (uv < 3) {
      return "低";
    }
    if (uv < 6) {
      return "中等";
    }
    if (uv < 8) {
      return "较强";
    }
    if (uv < 11) {
      return "很强";
    }
    return "极强";
  }

  function aqiWord(aqi) {
    if (aqi === null) {
      return "";
    }
    if (aqi <= 50) {
      return "优";
    }
    if (aqi <= 100) {
      return "良";
    }
    if (aqi <= 150) {
      return "轻度污染";
    }
    if (aqi <= 200) {
      return "中度污染";
    }
    return "重度污染";
  }

  /// 月相（本地推算，误差约 ±1 天）：返回相位 0..1（0 = 新月）与照明比例。
  function moonPhase(date) {
    var synodic = 29.530588853;
    var known = Date.UTC(2000, 0, 6, 18, 14) / 86400000;
    var days = date.getTime() / 86400000 - known;
    var phase = (((days % synodic) + synodic) % synodic) / synodic;
    var illum = (1 - Math.cos(2 * Math.PI * phase)) / 2;
    var index;
    if (phase < 0.03 || phase >= 0.97) {
      index = 0;
    } else if (phase < 0.22) {
      index = 1;
    } else if (phase < 0.28) {
      index = 2;
    } else if (phase < 0.47) {
      index = 3;
    } else if (phase < 0.53) {
      index = 4;
    } else if (phase < 0.72) {
      index = 5;
    } else if (phase < 0.78) {
      index = 6;
    } else {
      index = 7;
    }
    return { phase: phase, illum: illum, waxing: phase < 0.5, name: MOON_NAMES[index] };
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

  /// 一次拉全（实况 + 24h 逐时 + 7 天 + 分钟级降水），投影成紧凑模型（缓存友好）。
  function fetchWeather(ctx, place) {
    var url =
      "https://api.open-meteo.com/v1/forecast?timezone=auto&forecast_days=7" +
      "&latitude=" + place.lat + "&longitude=" + place.lon +
      "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,precipitation,snowfall,weather_code,cloud_cover,pressure_msl,wind_speed_10m,wind_direction_10m,wind_gusts_10m" +
      "&hourly=temperature_2m,precipitation_probability,weather_code,visibility,uv_index,dew_point_2m" +
      "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,uv_index_max,precipitation_probability_max,wind_gusts_10m_max" +
      "&minutely_15=precipitation";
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
        label: String(hTimes[idx]).slice(11, 13) + "时",
        temp: num(pick(hourly.temperature_2m, idx)),
        pop: num(pick(hourly.precipitation_probability, idx)),
        code: num(pick(hourly.weather_code, idx)),
        vis: num(pick(hourly.visibility, idx)),
        uv: num(pick(hourly.uv_index, idx)),
        dew: num(pick(hourly.dew_point_2m, idx)),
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
        uv: num(pick(daily.uv_index_max, j)),
        gust: num(pick(daily.wind_gusts_10m_max, j)),
        rise: fmtClock(String(pick(daily.sunrise, j) || "")),
        set: fmtClock(String(pick(daily.sunset, j) || "")),
      });
    }

    // 未来 1 小时降水峰值（分钟级降水预报）：驱动雨强「外面下大它就下大」。
    var m15 = (data && data.minutely_15) || {};
    var mTimes = m15.time || [];
    var peak = 0;
    var taken = 0;
    for (var m = 0; m < mTimes.length && taken < 4; m++) {
      if (String(mTimes[m]) < nowStamp) {
        continue;
      }
      var mm = num(pick(m15.precipitation, m));
      if (mm !== null && mm > peak) {
        peak = mm;
      }
      taken++;
    }

    return {
      now: {
        time: nowStamp,
        temp: num(cur.temperature_2m),
        feels: num(cur.apparent_temperature),
        hum: num(cur.relative_humidity_2m),
        precip: num(cur.precipitation),
        snow: num(cur.snowfall),
        code: num(cur.weather_code),
        isDay: num(cur.is_day),
        cloud: num(cur.cloud_cover),
        pressure: num(cur.pressure_msl),
        wind: num(cur.wind_speed_10m),
        dir: num(cur.wind_direction_10m),
        gust: num(cur.wind_gusts_10m),
      },
      hours: hours,
      days: days,
      m15: peak,
      sun: { rise: days.length ? days[0].rise : "—", set: days.length ? days[0].set : "—" },
    };
  }

  function fetchAir(ctx, place) {
    var url =
      "https://air-quality-api.open-meteo.com/v1/air-quality?timezone=auto" +
      "&latitude=" + place.lat + "&longitude=" + place.lon +
      "&current=pm10,pm2_5,ozone,us_aqi";
    return fetchJson(ctx, url).then(function (data) {
      var cur = (data && data.current) || {};
      return { aqi: num(cur.us_aqi), pm25: num(cur.pm2_5), pm10: num(cur.pm10), o3: num(cur.ozone) };
    });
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

  /* ---- 场景：天气 → 场景描述 -------------------------------------------- */

  function sceneOf(model) {
    var now = model.now;
    var hit = CODES[now.code];
    var family = hit ? hit[1] : "cloudy";
    var night = now.isDay === 0;

    var rain = 0;
    var snow = 0;
    if (family === "rain" || family === "drizzle" || family === "storm") {
      var base = Math.max(now.precip || 0, model.m15 || 0);
      rain = base < 0.3 ? 1 : base < 2 ? 2 : 3;
      if (family === "drizzle") {
        rain = 1;
      }
      if (family === "storm") {
        rain = Math.max(2, rain);
      }
    }
    if (family === "snow" || family === "sleet") {
      var s = now.snow || 0;
      snow = s < 1 ? 1 : s < 4 ? 2 : 3;
      if (family === "sleet") {
        snow = Math.min(snow, 2);
        rain = Math.max(rain, 1);
      }
    }

    // 云量：0 晴空 / 1 少云 / 2 多云 / 3 满云
    var cover = now.cloud === null ? (family === "clear" ? 0 : 2) : now.cloud;
    var clouds = cover < 12 ? 0 : cover < 45 ? 1 : cover < 78 ? 2 : 3;

    var riseMin = minutesOf(model.sun.rise);
    var setMin = minutesOf(model.sun.set);
    var nowMin = minutesOf(String(now.time || "").slice(11));
    var dusk = false;
    var progress = 0.5;
    if (riseMin !== null && setMin !== null && nowMin !== null) {
      if (nowMin >= riseMin && nowMin <= setMin) {
        progress = (nowMin - riseMin) / Math.max(1, setMin - riseMin);
        dusk = Math.min(nowMin - riseMin, setMin - nowMin) <= 40;
      } else {
        var nightLen = 1440 - setMin + riseMin;
        var into = nowMin >= setMin ? nowMin - setMin : nowMin + 1440 - setMin;
        progress = nightLen > 0 ? into / nightLen : 0.5;
      }
    }

    var spec = FAMILY[family] || FAMILY.cloudy;
    var skyId = night ? "sky-night" : dusk ? "sky-dusk" : spec.sky;
    if (night && (family === "rain" || family === "drizzle")) {
      skyId = "sky-rain";
    }
    if (night && family === "storm") {
      skyId = "sky-storm";
    }

    // 风况（驱动动画的「风感」）：气象风向 = 风的来向（0° 北 / 90° 东 / 270° 西），
    // 屏幕横向分量取「来向的反方向」→ 西风（270°）云雨向右飘，东风（90°）向左。
    var windSpeed = num(now.wind);
    var windGust = num(now.gust);
    var windDir = num(now.dir);
    var windHorizontal = windDir === null ? null : -Math.sin((windDir * Math.PI) / 180);
    var windSpeedFor = windSpeed === null ? 0 : Math.max(0, windSpeed);
    var windGustFor = windGust === null ? windSpeedFor : Math.max(0, windGust);
    var windStrength = clamp((windSpeedFor + windGustFor * 0.35) / 50, 0, 1);

    return {
      family: family,
      label: hit ? hit[0] : "未知",
      glyph: night ? spec.nightGlyph : spec.glyph,
      tint: spec.tint,
      skyId: skyId,
      night: night,
      dusk: dusk && !night,
      progress: clamp(progress, 0, 1),
      clouds: clouds,
      rain: rain,
      snow: snow,
      fog: family === "fog" ? 1 : 0,
      storm: family === "storm" ? 1 : 0,
      stars: night && clouds <= 1 ? 1 : 0,
      sun: !night && rain < 2 && snow < 1 && clouds <= 1 ? 1 : 0,
      moon: night && clouds <= 2 ? 1 : 0,
      rainbow: !night && rain === 1 && clouds <= 1 ? 1 : 0,
      windSpeed: windSpeed,
      windGust: windGust,
      windDir: windDir,
      windHorizontal: windHorizontal,
      windStrength: windStrength,
      moonInfo: moonPhase(new Date()),
    };
  }

  /* ---- 场景绘制（SVG，形状优先）------------------------------------------ */

  /// 云 = 一个**可辨认的云形**（多个圆 + 圆角矩形并成一个轮廓）+ 柔和光晕。
  ///
  /// v5（2026-12-18）：以前用一堆径向渐变 blob 直接铺在卡片上，既随宽高比被压扁，
  /// 读起来也只是一团「糊掉的白斑」。现在改成 viewBox 固定比例的 SVG 云：
  /// 形状永远等比、轮廓一眼是云；颜色仍来自 manifest provider（零字面量）。
  function cloudSvg(uid, top, base) {
    return (
      "<svg class=\"wx-cloud-inner\" viewBox=\"0 0 120 56\" preserveAspectRatio=\"xMidYMid meet\" aria-hidden=\"true\">" +
      "<defs>" +
      "<linearGradient id=\"wx-cloud-g-" + uid + "\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"10\" x2=\"0\" y2=\"52\">" +
      "<stop offset=\"0\" stop-color=\"" + alpha(top, "ff") + "\"/>" +
      "<stop offset=\"1\" stop-color=\"" + alpha(base || top, "ff") + "\"/>" +
      "</linearGradient>" +
      "<radialGradient id=\"wx-cloud-h-" + uid + "\">" +
      "<stop offset=\"0\" stop-color=\"" + alpha(top, "40") + "\"/>" +
      "<stop offset=\"1\" stop-color=\"" + alpha(top, "00") + "\"/>" +
      "</radialGradient>" +
      "</defs>" +
      "<ellipse cx=\"60\" cy=\"34\" rx=\"58\" ry=\"22\" fill=\"url(#wx-cloud-h-" + uid + ")\"/>" +
      "<g opacity=\"0.62\" fill=\"url(#wx-cloud-g-" + uid + ")\">" +
      "<rect x=\"12\" y=\"34\" width=\"96\" height=\"16\" rx=\"8\"/>" +
      "<circle cx=\"36\" cy=\"36\" r=\"14\"/>" +
      "<circle cx=\"56\" cy=\"27\" r=\"19\"/>" +
      "<circle cx=\"78\" cy=\"32\" r=\"15\"/>" +
      "<circle cx=\"94\" cy=\"38\" r=\"11\"/>" +
      "</g></svg>"
    );
  }

  /// 把一段 SVG 包成 data URI（CSP 的 img-src 允许 data:；源码里不出现颜色字面量）。
  function svgDataUri(svg) {
    return "url('data:image/svg+xml," + encodeURIComponent(svg).replace(/'/g, "%27") + "')";
  }

  /// 一个圆点的子路径（与 dotsPath 同一套写法：两段半圆弧拼一个圆）。
  function dotSub(cx, cy, r) {
    return "M" + (cx - r).toFixed(2) + " " + cy.toFixed(2) +
      "a" + r.toFixed(2) + " " + r.toFixed(2) + " 0 1 0 " + (r * 2).toFixed(2) + " 0" +
      "a" + r.toFixed(2) + " " + r.toFixed(2) + " 0 1 0 " + (-r * 2).toFixed(2) + " 0";
  }

  /// 瓦片内的圆点阵（星 / 雪）：跨边界的点在对侧补一份 → 平铺无缝。
  /// 尺寸全是 CSS 像素（瓦片按原始像素平铺，不做等比拉伸）。
  function dotsTilePath(rand, count, minR, maxR, w, h) {
    var d = "";
    for (var i = 0; i < count; i++) {
      var cx = rand() * w;
      var cy = rand() * h;
      var r = minR + rand() * (maxR - minR);
      var xs = [0];
      var ys = [0];
      if (cx - r < 0) {
        xs.push(w);
      }
      if (cx + r > w) {
        xs.push(-w);
      }
      if (cy - r < 0) {
        ys.push(h);
      }
      if (cy + r > h) {
        ys.push(-h);
      }
      for (var xi = 0; xi < xs.length; xi++) {
        for (var yi = 0; yi < ys.length; yi++) {
          d += dotSub(cx + xs[xi], cy + ys[yi], r);
        }
      }
    }
    return d;
  }

  /// 瓦片内的雨丝：长短不一、倾角略有差异；跨上下/左右边界的雨丝在对侧补一份 → 平铺无缝。
  function rainTilePath(rand, count, w, h, slant, minLen, maxLen) {
    var d = "";
    for (var i = 0; i < count; i++) {
      var x = rand() * w;
      var y = rand() * h;
      var len = minLen + rand() * (maxLen - minLen);
      var s = slant * (0.85 + rand() * 0.3);
      var dx = len * s;
      var dy = len;
      var xs = [0];
      var ys = [0];
      if (x + dx < 0) {
        xs.push(w);
      }
      if (x + dx > w) {
        xs.push(-w);
      }
      if (y + dy > h) {
        ys.push(-h);
      }
      for (var xi = 0; xi < xs.length; xi++) {
        for (var yi = 0; yi < ys.length; yi++) {
          d += "M" + (x + xs[xi]).toFixed(1) + " " + (y + ys[yi]).toFixed(1) +
            "l" + dx.toFixed(1) + " " + dy.toFixed(1);
        }
      }
    }
    return d;
  }

  /// 星点瓦片（两层不同尺寸/透明度 → 不规则闪烁）。
  function starsTile(color, layer, saver) {
    var w = layer === 0 ? STAR_TILE_W : 340;
    var h = layer === 0 ? STAR_TILE_H : 190;
    var rand = rng((layer + 1) * 101 + 7);
    var d = dotsTilePath(rand, saver ? 34 : 52, 0.4, 1.05, w, h);
    return svgDataUri(
      "<svg xmlns='http://www.w3.org/2000/svg' width='" + w + "' height='" + h + "' viewBox='0 0 " + w + " " + h + "'>" +
      "<path d='" + d + "' fill='" + alpha(color, layer === 0 ? "c8" : "72") + "'/></svg>"
    );
  }

  /// 雨丝瓦片：固定像素尺寸 + 平铺 → 卡片再宽再窄，雨丝粗细与倾角都不变。
  function rainTile(color, layer, rain, slant) {
    var rand = rng(seedOf(layer, 701));
    var dens = rain >= 3 ? 26 : rain === 2 ? 18 : 11;
    var count = Math.round(dens * (RAIN_TILE_W / 260));
    var d = rainTilePath(rand, count, RAIN_TILE_W, TILE, slant, 5 + layer * 2, 16 + layer * 7);
    var a = layer === 0 ? "66" : layer === 1 ? "44" : "2c";
    var sw = (1.1 - layer * 0.25).toFixed(2);
    return svgDataUri(
      "<svg xmlns='http://www.w3.org/2000/svg' width='" + RAIN_TILE_W + "' height='" + TILE + "' viewBox='0 0 " + RAIN_TILE_W + " " + TILE + "'>" +
      "<path d='" + d + "' fill='none' stroke='" + alpha(color, a) + "' stroke-width='" + sw + "' stroke-linecap='round'/></svg>"
    );
  }

  /// 雪点瓦片：同上，固定像素平铺。
  function snowTile(color, layer, snow) {
    var rand = rng(seedOf(layer, 907));
    var dens = snow >= 3 ? 54 : snow === 2 ? 38 : 22;
    var count = Math.round(dens * (SNOW_TILE_W / 200));
    var d = dotsTilePath(rand, count, 0.6, 1.8, SNOW_TILE_W, TILE);
    return svgDataUri(
      "<svg xmlns='http://www.w3.org/2000/svg' width='" + SNOW_TILE_W + "' height='" + TILE + "' viewBox='0 0 " + SNOW_TILE_W + " " + TILE + "'>" +
      "<path d='" + d + "' fill='" + alpha(color, layer === 0 ? "d8" : "9c") + "'/></svg>"
    );
  }

  /// 瓦片随机种子（与场景种子组合 → 不同场景形状稳定、刷新不跳）。
  function seedOf(layer, base) {
    return ((sceneSeedGlobal || 0) + base + layer * 71) >>> 0;
  }

  /// 月相路径：**亮面** = 明暗界圆弧 + 终止线椭圆弧。
  /// phase: 0 = 新月、0.25 = 上弦、0.5 = 满月、0.75 = 下弦。
  ///
  /// 几何：终止线是半椭圆（横半轴 = r·|cos 2πφ|、竖半轴 = r）。
  /// - 终止线**向亮面凸** → 蛾眉月（新月附近，亮面是细钩）；
  /// - 终止线**背离亮面凸** → 凸月（满月附近，亮面过半）。
  /// SVG 弧的 sweep=1 = 向右凸、sweep=0 = 向左凸。
  function moonPhasePath(r, phase) {
    var k = Math.cos(phase * Math.PI * 2); // +1 = 新月，-1 = 满月
    var a = Math.abs(k) * r; // 终止线椭圆的横半轴
    var waxing = phase < 0.5;
    var d;
    if (waxing) {
      // 盈：亮面在右 → 明暗界取右半圆（从顶到底顺时针 = 右侧，sweep=1）。
      d = "M0 " + (-r) + "A" + r + " " + r + " 0 0 1 0 " + r;
      if (a < 0.05) {
        d += "L0 " + (-r);
      } else {
        // 终止线（从底回顶）：蛾眉月时向**亮面**凸（细钩）→ 向右凸（sweep=0）；
        // 凸月时背离亮面凸（过半个盘）→ 向左凸（sweep=1）。
        d += "A" + a.toFixed(2) + " " + r + " 0 0 " + (k > 0 ? 0 : 1) + " 0 " + (-r);
      }
    } else {
      // 亏：亮面在左 → 明暗界取左半圆（sweep=0）。
      d = "M0 " + (-r) + "A" + r + " " + r + " 0 0 0 0 " + r;
      if (a < 0.05) {
        d += "L0 " + (-r);
      } else {
        // 亏蛾眉月（k>0）时终止线向亮面（左侧）凸 → sweep=1；
        // 亏凸月（k<0）时背离亮面凸（右侧）→ sweep=0。
        d += "A" + a.toFixed(2) + " " + r + " 0 0 " + (k > 0 ? 1 : 0) + " 0 " + (-r);
      }
    }
    return d + "Z";
  }

  /// 闪电折线（随机折点，固定 seed）。
  function boltPath(rand, x, top, bottom, width) {
    var pts = [];
    var y = top;
    var cx = x;
    while (y < bottom) {
      pts.push([cx, y]);
      y += (bottom - top) / (5 + Math.floor(rand() * 3));
      cx += (rand() - 0.5) * width;
    }
    pts.push([cx, bottom]);
    var d = "M" + pts[0][0].toFixed(1) + " " + pts[0][1].toFixed(1);
    for (var i = 1; i < pts.length; i++) {
      d += "L" + pts[i][0].toFixed(1) + " " + pts[i][1].toFixed(1);
    }
    return d;
  }

  /// 风况 → 场景动画参数（只做氛围编码，不承载精确读数）。
  function windParams(scene) {
    var dirKnown = scene.windDir !== null && scene.windDir !== undefined;
    var horizontal = dirKnown ? scene.windHorizontal : null;
    var abs = dirKnown ? Math.abs(horizontal) : 0;
    var strength = scene.windStrength || 0;
    var factor = 0.35 + 0.65 * abs;
    var swayDir = dirKnown ? (horizontal < 0 ? -1 : 1) : 1;
    var swayAmp = dirKnown ? 0.25 + 0.85 * strength * abs : 0.6;
    return {
      dirKnown: dirKnown,
      horizontal: horizontal,
      abs: abs,
      strength: strength,
      right: !dirKnown || horizontal >= 0,
      cloudDur: Math.round(170 - 85 * strength * factor),
      fogDur: Math.round(80 - 35 * strength * factor),
      slant: dirKnown ? horizontal * (0.10 + 0.28 * strength) : 0.12,
      rainK: (1 - 0.22 * strength).toFixed(2),
      swayX: (swayDir * swayAmp).toFixed(2) + "em",
    };
  }

  /// 场景的形状层（HTML + 固定像素平铺背景 + 小 SVG）。
  /// 所有有形状的层都不做非等比缩放：粒子用固定像素瓦片平铺，云用固定宽高比盒子，
  /// 日月用方形 SVG，闪电用等比 SVG → 卡片怎么变形，形状比例都不变。
  function sceneSvg(self) {
    var scene = self.scene;
    if (!scene) {
      return "";
    }
    var ctx = self.ctx;
    var saver = (ctx.appearance || {}).performanceTier === "saver";
    sceneSeedGlobal = self.sceneSeed || 0;
    var html = [];

    // 风驱动动画（只做「风感」，不承载精确数值）：
    // - 云/雾：横向风越大越快，风从东边来 → 反向漂（西风向右、东风向左）；
    // - 雨：雨丝斜向 = 横向风分量，风越大越斜、下得越快；
    // - 雪：横向摆动方向与幅度随风变。
    var wind = windParams(scene);

    // ---- 星（固定像素瓦片，两层错开闪烁）----
    if (scene.stars) {
      var starColor = providerHex(ctx, "moon");
      if (starColor) {
        var starLayers = saver ? 1 : 2;
        for (var s = 0; s < starLayers; s++) {
          var sw = s === 0 ? STAR_TILE_W : 340;
          var sh = s === 0 ? STAR_TILE_H : 190;
          html.push(
            '<div class="wx-stars wx-stars-' + s + '" style="background-image:' + starsTile(starColor, s, saver) +
            ";background-size:" + sw + "px " + sh + 'px"></div>'
          );
        }
      }
    }

    // ---- 日 ----
    // 白天的太阳是**白暖色**（不是橙色）—— 橙色留给日出/日落。
    if (scene.sun) {
      var sunColor = providerHex(ctx, "sun");
      var sunTo = providerToHex(ctx, "sun");
      var disc = scene.dusk ? sunTo || sunColor : sunColor;
      if (disc) {
        html.push(
          '<svg class="wx-sun" viewBox="0 0 100 100" preserveAspectRatio="xMidYMid meet" aria-hidden="true">',
          '<defs><radialGradient id="wx-sun-glow">',
          '<stop offset="0" stop-color="' + alpha(disc, "ff") + '"/>',
          '<stop offset="0.14" stop-color="' + alpha(disc, "b4") + '"/>',
          '<stop offset="0.4" stop-color="' + alpha(disc, "3c") + '"/>',
          '<stop offset="1" stop-color="' + alpha(disc, "00") + '"/>',
          "</radialGradient></defs>",
          '<circle cx="50" cy="50" r="48" fill="url(#wx-sun-glow)"/>',
          '<circle cx="50" cy="50" r="11" fill="' + alpha(disc, "ff") + '"/>',
          "</svg>"
        );
      }
    }

    // ---- 月（真实相位）----
    if (scene.moon) {
      var moonColor = providerHex(ctx, "moon");
      var moonTo = providerToHex(ctx, "moon");
      if (moonColor) {
        var dark = shade(moonTo || moonColor, 0.34);
        html.push(
          '<svg class="wx-moon" viewBox="0 0 100 100" preserveAspectRatio="xMidYMid meet" aria-hidden="true">',
          '<defs><radialGradient id="wx-moon-glow">',
          '<stop offset="0" stop-color="' + alpha(moonColor, "5c") + '"/>',
          '<stop offset="1" stop-color="' + alpha(moonColor, "00") + '"/>',
          "</radialGradient></defs>",
          '<circle cx="50" cy="50" r="44" fill="url(#wx-moon-glow)"/>',
          '<circle cx="50" cy="50" r="21" fill="' + dark + '"/>',
          '<g transform="translate(50,50)"><path d="' + moonPhasePath(21, scene.moonInfo.phase) + '" fill="' + alpha(moonColor, "f4") + '"/></g>',
          "</svg>"
        );
      }
    }

    // ---- 云（固定宽高比盒子 + 径向渐变 blob）----
    if (scene.clouds > 0) {
      var cloudTop = providerHex(ctx, "cloud");
      var cloudBase = providerToHex(ctx, "cloud");
      if (scene.storm === 1) {
        cloudTop = providerHex(ctx, "sky-storm") || cloudTop;
        cloudBase = providerToHex(ctx, "cloud") || cloudBase;
      }
      if (cloudTop) {
        var cloudCount = scene.clouds >= 3 ? 4 : scene.clouds === 2 ? 3 : 2;
        for (var c = 0; c < cloudCount; c++) {
          var rand2 = rng(sceneSeedGlobal + 401 + c * 53);
          var left = -8 + (c / Math.max(1, cloudCount)) * 94 + rand2() * 6;
          var top = 2 + rand2() * 16;
          var width = 22 + rand2() * 12;
          var delay = -(10 + rand2() * 120);
          html.push(
            '<div class="wx-cloud" style="left:' + left.toFixed(1) + "%;top:" + top.toFixed(1) +
            "%;width:" + width.toFixed(1) + "%;animation-delay:" + delay.toFixed(0) +
            "s;--wx-cloud-dur:" + wind.cloudDur + "s;--wx-cloud-dir:" + (wind.right ? "normal" : "reverse") + '">' +
            cloudSvg(c, cloudTop, cloudBase || cloudTop) + "</div>"
          );
        }
      }
    }

    // ---- 雨（固定像素瓦片平铺 + 下沉动画；不拉伸）----
    if (scene.rain > 0) {
      var rainColor = providerHex(ctx, "rain");
      if (rainColor) {
        var rainLayers = saver ? 1 : scene.rain >= 3 ? 3 : 2;
        // 斜向 = 横向风分量 ×（基础 0.10 + 风强 0.28）→ 无风约 0.10（最大约 0.38）；
        // 风向缺失时保留旧版的轻微右斜，不让雨看起来像静止贴图。
        for (var r = 0; r < rainLayers; r++) {
          html.push(
            '<div class="wx-rain wx-rain-' + r + '" style="--wx-rain-k:' + wind.rainK + '"><div class="wx-fall" style="background-image:' +
            rainTile(rainColor, r, scene.rain, wind.slant) + ";background-size:" + RAIN_TILE_W + "px " + TILE + 'px"></div></div>'
          );
        }
      }
    }

    // ---- 雪（固定像素瓦片 + 下落 + 轻摆）----
    if (scene.snow > 0) {
      var snowColor = providerHex(ctx, "snow");
      if (snowColor) {
        var snowLayers = saver ? 1 : 2;
        for (var w = 0; w < snowLayers; w++) {
          html.push(
            '<div class="wx-snow wx-snow-' + w + '"><div class="wx-fall"><div class="wx-sway" style="--wx-sway-x:' + wind.swayX + ';background-image:' +
            snowTile(snowColor, w, scene.snow) + ";background-size:" + SNOW_TILE_W + "px " + TILE + 'px"></div></div></div>'
          );
        }
      }
    }

    // ---- 雾（弥散光罩）----
    if (scene.fog) {
      var fogColor = providerHex(ctx, "fog");
      var fogTo = providerToHex(ctx, "fog");
      if (fogColor) {
        var fogLayers = [
          "linear-gradient(180deg," +
            alpha(fogColor, "12") + " 0%," +
            alpha(fogTo || fogColor, "20") + " 30%," +
            alpha(fogColor, "2a") + " 58%," +
            alpha(fogTo || fogColor, "14") + " 100%)",
        ];
        html.push(
          '<div class="wx-fog" style="--wx-fog-dur:' + wind.fogDur + "s;--wx-fog-dir:" + (wind.right ? "normal" : "reverse") +
          ";background-image:" + fogLayers.join(",") + '"></div>'
        );
      }
    }

    // ---- 彩虹 ----
    if (scene.rainbow) {
      var base = providerHex(ctx, "rainbow");
      if (base) {
        var arcs = "";
        for (var a = 0; a < 6; a++) {
          var rr = 44 + a * 5;
          arcs +=
            '<path d="M' + (50 - rr) + " 76A" + rr + " " + rr + " 0 0 1 " + (50 + rr) + ' 76" fill="none" stroke="' +
            alpha(hueRotate(base, a * 40), "42") + '" stroke-width="2.4"/>';
        }
        html.push('<svg class="wx-rainbow" viewBox="0 0 100 80" preserveAspectRatio="xMidYMid meet" aria-hidden="true">' + arcs + "</svg>");
      }
    }

    // ---- 闪电（局部，等比 SVG，不再被 preserveAspectRatio=none 拉变形）----
    if (scene.storm) {
      var boltColor = providerHex(ctx, "bolt");
      if (boltColor) {
        var rand6 = rng(sceneSeedGlobal + 1301);
        var bx = 20 + rand6() * 60;
        html.push(
          '<svg class="wx-lightning" viewBox="0 0 100 100" preserveAspectRatio="xMidYMid meet" aria-hidden="true">',
          '<g class="wx-flash">',
          '<ellipse cx="' + bx.toFixed(0) + '" cy="14" rx="30" ry="22" fill="' + alpha(boltColor, "52") + '"/>',
          '<path class="wx-bolt" d="' + boltPath(rand6, bx, 4, 52, 12) + '" fill="none" stroke="' + alpha(boltColor, "f2") +
          '" stroke-width="1.4" stroke-linejoin="round" stroke-linecap="round"/>',
          "</g></svg>"
        );
      }
    }

    return html.join("");
  }

  /// 天气形态没变、只有风况刷新时：**原地改 CSS 变量与雨丝瓦片**，
  /// 不重建 fx 子树 → 云/雨/雪的动画相位不重来、不跳。
  function updateWindVisuals(self) {
    var fx = q(self, ".wx-fx");
    var scene = self.scene;
    if (!fx || !scene) {
      return;
    }
    var wind = windParams(scene);
    var clouds = fx.querySelectorAll(".wx-cloud");
    for (var c = 0; c < clouds.length; c++) {
      clouds[c].style.setProperty("--wx-cloud-dur", wind.cloudDur + "s");
      clouds[c].style.setProperty("--wx-cloud-dir", wind.right ? "normal" : "reverse");
    }
    var fogs = fx.querySelectorAll(".wx-fog");
    for (var f = 0; f < fogs.length; f++) {
      fogs[f].style.setProperty("--wx-fog-dur", wind.fogDur + "s");
      fogs[f].style.setProperty("--wx-fog-dir", wind.right ? "normal" : "reverse");
    }
    var rains = fx.querySelectorAll(".wx-rain");
    var rainColor = scene.rain > 0 ? providerHex(self.ctx, "rain") : null;
    for (var r = 0; r < rains.length; r++) {
      rains[r].style.setProperty("--wx-rain-k", wind.rainK);
      var fall = rains[r].querySelector(".wx-fall");
      if (fall && rainColor) {
        fall.style.backgroundImage = rainTile(rainColor, r, scene.rain, wind.slant);
      }
    }
    var snows = fx.querySelectorAll(".wx-snow");
    for (var w = 0; w < snows.length; w++) {
      var sway = snows[w].querySelector(".wx-sway");
      if (sway) {
        sway.style.setProperty("--wx-sway-x", wind.swayX);
      }
    }
  }

  /* ---- 场景应用（天空渐变 + 元素位置）------------------------------------- */

  function applyScene(self) {
    var el = self.el;
    if (!el) {
      return;
    }
    var scene = self.scene;
    var ctx = self.ctx;
    var sky = q(self, ".wx-sky");
    var fx = q(self, ".wx-fx");

    if (!scene) {
      sky.style.backgroundImage = "";
      fx.innerHTML = "";
      return;
    }

    // 天空 = 一张**贯穿整卡**的底色渐变（天顶深 → 中景 → 地面暗 → 透明）+ **局部**地平线辉光。
    //
    // 关键的两条（v3 的病根都在这）：
    // ① 渐变的作用域 = 整张卡，不是「只露出的那一段」→ 不会读成一条横带；
    // ② 地平线辉光是**椭圆局部光晕**（只在地平线附近、且偏太阳一侧），不是全宽亮条
    //    → 文字区不会骑在一条亮带上（对比度硬线）。
    var zenith = providerHex(ctx, scene.skyId);
    var horizon = providerToHex(ctx, scene.skyId);
    if (!zenith || !horizon) {
      zenith = zenith || horizon;
      horizon = horizon || zenith;
    }
    var mid = mix(zenith, horizon, 0.42);
    var ground = shade(horizon, 0.4);
    var deep = shade(zenith, 0.55);
    // 黄昏/黎明的地平线暖光很抢眼 → 往上收一点、强度降一档（不能压到数据区）。
    var hz = scene.dusk ? mix(horizon, mid, 0.32) : horizon;

    // 太阳 / 月亮的位置（横向偏右，避开左侧大温度；纵向沿日弧）。
    // **钳制在天区**（≤ SKY_MAX_PCT）：否则黄昏的落日会落进 24h 图表区，
    // 被误读成图表数据点（截图实证）。
    var p = scene.progress;
    var lightX = 60 + 28 * p;
    var lightY = clamp(HORIZON_PCT - 30 * Math.sin(Math.PI * p), 8, SKY_MAX_PCT);

    var glowColor = scene.night ? providerHex(ctx, "moon") : scene.dusk ? providerToHex(ctx, "sun") : providerHex(ctx, "sun");
    var glow = glowColor || horizon;

    var layers = [];
    // ① 局部日月光晕（扁平椭圆，跟着日月走）—— 只在真的有日/月时才画，
    //    否则雨天也会出现一道暖色横带（看着像晴天）。
    if (scene.sun || scene.moon) {
      layers.push(
        "radial-gradient(58% 16% at " + lightX.toFixed(1) + "% " + lightY.toFixed(1) + "%," +
        alpha(glow, scene.night ? "38" : scene.dusk ? "34" : "40") + " 0%," +
        alpha(glow, "16") + " 48%," +
        alpha(glow, "00") + " 80%)"
      );
    }
    // ② 贯穿整卡的天空底色（天顶 → 中景 → 地平 → 地面暗带 → 透明）
    layers.push(
      "linear-gradient(180deg," +
      alpha(deep, "fa") + " 0%," +
      alpha(zenith, "f4") + " 10%," +
      alpha(mid, "e6") + " 20%," +
      alpha(hz, scene.dusk ? "96" : "c6") + " 30%," +
      alpha(ground, "a8") + " 38%," +
      alpha(ground, "66") + " 46%," +
      alpha(ground, "24") + " 54%," +
      "transparent 62%," +
      "transparent 100%)"
    );
    sky.style.backgroundImage = layers.join(",");

    // 粒子 / 形状层（风况也进 key：风向/风速变了要换雨丝倾角与动画节奏；
    // 但种子只按天气形态算 → 同一天气刷新风况时粒子位置不会整片跳变）。
    var baseKey = [scene.family, scene.skyId, scene.rain, scene.snow, scene.clouds, scene.fog, scene.storm, scene.rainbow, scene.stars, scene.sun, scene.moon].join("|");
    var windKey = [
      scene.windDir === null ? "x" : Math.round(scene.windDir / 22.5),
      Math.round((scene.windSpeed || 0) / 5),
      Math.round((scene.windGust || 0) / 5),
      Math.round((scene.windStrength || 0) * 20),
    ].join(",");
    var key = baseKey + "|w:" + windKey;
    if (key !== self.sceneKey) {
      var windOnly = baseKey === self.sceneBaseKey && !!fx.innerHTML;
      self.sceneKey = key;
      if (windOnly) {
        // 风况刷新：原地更新变量/瓦片，保留现有节点与动画相位。
        updateWindVisuals(self);
      } else {
        self.sceneBaseKey = baseKey;
        self.sceneSeed = hashKey(baseKey);
        fx.innerHTML = sceneSvg(self);
      }
    }

    // 日 / 月本体：落在辉光中心。
    var sunEl = q(self, ".wx-sun");
    var moonEl = q(self, ".wx-moon");
    if (sunEl) {
      sunEl.style.left = lightX.toFixed(1) + "%";
      sunEl.style.top = lightY.toFixed(1) + "%";
    }
    if (moonEl) {
      moonEl.style.left = lightX.toFixed(1) + "%";
      moonEl.style.top = lightY.toFixed(1) + "%";
    }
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
      renderEmpty(self, entry);
      self.scene = null;
      applyScene(self);
      return;
    }
    self.activeModel = entry.model;
    self.scene = sceneOf(entry.model);
    renderHero(self, entry);
    renderHours(self, entry);
    renderDays(self, entry);
    renderAtmos(self, entry);
    renderMetrics(self, entry);
    renderFoot(self, entry);
    applyScene(self);
    syncLayout(self);
  }

  function renderEmpty(self, entry) {
    q(self, ".wx-hero").innerHTML = '<div class="wx-empty">' + escapeHtml(entry && entry.error ? "暂时拿不到天气（检查网络）" : "正在获取天气…") + "</div>";
    q(self, ".wx-hours").innerHTML = "";
    q(self, ".wx-days").innerHTML = "";
    q(self, ".wx-atmos").innerHTML = "";
    q(self, ".wx-metrics").innerHTML = "";
    q(self, ".wx-foot").innerHTML = "";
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

  /// 其他地点块：除当前地点外的其他地点集中成卡片（名称 + 当前温度 / 图标 + 现象 + 高低温）。
  /// 只配置一个地点时整块隐藏（is-empty）；点卡片切换到该地点。
  function renderPlaces(self) {
    var container = q(self, ".wx-places");
    if (!container) {
      return;
    }
    var others = [];
    for (var i = 0; i < self.entries.length; i++) {
      if (self.entries[i].key !== self.active) {
        others.push(self.entries[i]);
      }
    }
    container.classList.toggle("is-empty", others.length === 0);
    if (!others.length) {
      container.innerHTML = "";
      return;
    }

    var unit = unitOf(self.ctx);
    var cards = [];
    for (var j = 0; j < others.length; j++) {
      var e = others[j];
      var label = (e.place && e.place.label) || e.query;
      var hasModel = !!(e.model && e.model.now);
      var temp = hasModel ? fmtTemp(e.model.now.temp, unit) + "°" : "--°";
      var scene = hasModel ? sceneOf(e.model) : null;
      var day = hasModel && e.model.days && e.model.days.length ? e.model.days[0] : null;
      var tint = scene ? providerHex(self.ctx, scene.tint) : null;
      var glyph = scene
        ? '<span class="wx-pcard-glyph"' + (tint ? ' style="color:' + tint + '"' : "") +
          ">" + glyphSvg(scene.glyph, "wx-glyph-svg") + "</span>"
        : "";
      var desc = hasModel ? scene.label : e.error ? "暂无数据" : "获取中…";
      var hl = "";
      if (day && day.tmax !== null && day.tmin !== null) {
        var hi = fmtTemp(day.tmax, unit);
        var lo = fmtTemp(day.tmin, unit);
        hl =
          '<span class="wx-pcard-hl" title="最高 ' + escapeHtml(hi) + "°，最低 " + escapeHtml(lo) + '°">' +
          '<span class="wx-pcard-hl-item"><i class="wx-pcard-hk">高</i>' + escapeHtml(hi) + "°</span>" +
          '<span class="wx-pcard-hl-item"><i class="wx-pcard-hk">低</i>' + escapeHtml(lo) + "°</span></span>";
      }
      cards.push(
        '<button class="wx-pcard" type="button" data-key="' + escapeHtml(e.key) +
        '" title="切换到 ' + escapeHtml(label) + '">',
        '<span class="wx-pcard-top"><span class="wx-pcard-name">' + escapeHtml(label) +
        '</span><span class="wx-pcard-temp">' + escapeHtml(temp) + "</span></span>",
        '<span class="wx-pcard-sub">' + glyph + '<span class="wx-pcard-desc">' + escapeHtml(desc) + "</span>" +
        hl + "</span>",
        "</button>"
      );
    }
    container.innerHTML =
      '<div class="wx-sec-head"><span class="wx-sec-title">其他地点</span>' +
      '<span class="wx-sec-range">' + others.length + " 个 · 点击切换</span></div>" +
      '<div class="wx-place-grid" role="group" aria-label="其他地点">' + cards.join("") + "</div>";
  }

  /// Hero：巨大温度 + 天气图标 + 现象 + 体感 + 高低温。
  function renderHero(self, entry) {
    var model = entry.model;
    var unit = unitOf(self.ctx);
    var scene = self.scene;
    var day = model.days.length ? model.days[0] : null;

    var hilo = "";
    if (day) {
      hilo =
        '<span class="wx-hilo"><span class="wx-hilo-k">高</span>' + escapeHtml(fmtTemp(day.tmax, unit)) +
        '°<span class="wx-hilo-sep"></span><span class="wx-hilo-k">低</span>' + escapeHtml(fmtTemp(day.tmin, unit)) + "°</span>";
    }

    var tint = providerHex(self.ctx, scene.tint);
    var glyphEl = '<span class="wx-hero-glyph">' + glyphSvg(scene.glyph, "wx-glyph-svg") + "</span>";
    if (tint) {
      glyphEl = '<span class="wx-hero-glyph" style="color:' + tint + '">' + glyphSvg(scene.glyph, "wx-glyph-svg") + "</span>";
    }

    q(self, ".wx-hero").innerHTML = [
      '<div class="wx-hero-main">',
      "  " + glyphEl,
      '  <span class="wx-temp"><span class="wx-temp-num">' + escapeHtml(fmtTemp(model.now.temp, unit)) + '</span><span class="wx-temp-unit">°' + unit + "</span></span>",
      "</div>",
      '<div class="wx-hero-sub">',
      '  <span class="wx-desc">' + escapeHtml(scene.label) + "</span>",
      '  <span class="wx-feels">体感 ' + escapeHtml(fmtTemp(model.now.feels, unit)) + "°</span>",
      "  " + hilo,
      "</div>",
    ].join("");

    q(self, ".wx-hero").setAttribute(
      "aria-label",
      "当前天气：" + scene.label + " " + fmtTemp(model.now.temp, unit) + " 度，体感 " + fmtTemp(model.now.feels, unit) + " 度" +
      (day ? "，最高 " + fmtTemp(day.tmax, unit) + " 最低 " + fmtTemp(day.tmin, unit) : "")
    );
  }

  /// 24 小时：温度曲线 + 同一 x 轴上的降水概率柱（贴在底部基线上）。
  /// 2026-12-18：曲线旁补齐「怎么读」——刻度两行（时间 + 该时刻温度）、
  /// 图例「— 气温 / 水滴 降水概率」、当前时刻有独立标注（现在 + 温度 + 圆点）。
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
    // 作图时至少留 1° 的纵向跨度（全是同温时曲线不贴边）；标注仍用真实极值。
    var lo = minT;
    var hi = maxT;
    if (hi - lo < 1) {
      hi = lo + 1;
    }

    var n = hours.length;
    var span = Math.max(1, n - 1);
    var pts = [];
    for (var i = 0; i < n; i++) {
      var t = toUnit(hours[i].temp, unit);
      var y = t === null ? 30 : 32 - ((t - lo) / (hi - lo)) * 24;
      pts.push([Math.round(((i * 230) / span + 5) * 10) / 10, Math.round(y * 10) / 10]);
    }
    var line = smoothPath(pts);
    var area = line + " L" + pts[n - 1][0] + ",34 L" + pts[0][0] + ",34 Z";

    // 降水概率柱：贴在底部基线上，编码「概率 %」，零值不画（不为了可见而画最小柱）。
    var rainColor = providerHex(self.ctx, "rain");
    var bars = [];
    var maxPop = 0;
    for (var k = 0; k < n; k++) {
      var pop = hours[k].pop === null ? 0 : Math.max(0, Math.min(100, hours[k].pop));
      maxPop = Math.max(maxPop, pop);
      if (pop < 10) {
        continue;
      }
      var barH = Math.max(2, (pop / 100) * 14);
      bars.push(
        '<rect class="wx-precip-bar" x="' + ((k * 230) / span + 2.8).toFixed(1) + '" y="' + (72 - barH).toFixed(1) +
        '" width="4" height="' + barH.toFixed(1) + '" rx="1.2"/>'
      );
    }

    // 刻度：每 6 小时一个（含末项），两行 = 时间 + 温度 → 曲线立刻读得懂。
    // 只有 4~5 个刻度 → 窄卡也不会挤成「现在6时」重叠（以前是排 9 个再靠 CSS 藏尾部）。
    var tickIdx = [];
    for (var ti = 0; ti < n; ti += 6) {
      tickIdx.push(ti);
    }
    if (n > 1 && tickIdx[tickIdx.length - 1] !== n - 1) {
      tickIdx.push(n - 1);
    }
    var ticks = [];
    for (var tj = 0; tj < tickIdx.length; tj++) {
      var j = tickIdx[tj];
      var tx = pts[j] ? pts[j][0] : 5;
      var left = (tx / 240) * 100;
      ticks.push(
        '<span class="wx-tick' + (j === 0 ? " is-now" : "") + '" style="left:' + left.toFixed(1) + '%">' +
        '<span class="wx-tick-time">' + escapeHtml(j === 0 ? "现在" : hours[j].label) + "</span>" +
        '<span class="wx-tick-temp">' + escapeHtml(fmtTemp(hours[j].temp, unit)) + "°</span></span>"
      );
    }

    var key = ["<span class=\"wx-key-line\"></span><span>气温</span>"];
    if (maxPop >= 10) {
      key.push('<span class="wx-key-drop"></span><span>降水概率（柱越高概率越大）</span>');
    }

    section.innerHTML = [
      '<div class="wx-sec-head"><span class="wx-sec-title">未来 24 小时</span>',
      '<span class="wx-sec-range">气温 ' + escapeHtml(String(Math.round(minT))) + "° ~ " + escapeHtml(String(Math.round(maxT))) + "°</span></div>",
      '<div class="wx-chart">',
      '  <svg class="wx-chart-svg" viewBox="0 0 240 74" preserveAspectRatio="none" aria-hidden="true">',
      '    <defs><linearGradient id="wx-area-fade" x1="0" y1="0" x2="0" y2="1">',
      '      <stop class="wx-area-stop" offset="0"/>',
      '      <stop class="wx-area-stop-end" offset="1"/>',
      "    </linearGradient></defs>",
      '    <path class="wx-chart-area" d="' + area + '"/>',
      '    <path class="wx-chart-line" d="' + line + '" vector-effect="non-scaling-stroke"/>',
      '    <line class="wx-chart-base" x1="0" y1="72" x2="240" y2="72" vector-effect="non-scaling-stroke"/>',
      bars.join(""),
      "  </svg>",
      '  <span class="wx-now-dot" aria-hidden="true" style="left:' + ((pts[0][0] / 240) * 100).toFixed(1) + "%;top:" + ((pts[0][1] / 74) * 100).toFixed(1) + '%"></span>',
      "</div>",
      '<div class="wx-chart-key">' + key.join("") + "</div>",
      '<div class="wx-chart-axis">' + ticks.join("") + "</div>",
    ].join("");

    section.setAttribute(
      "aria-label",
      "未来 24 小时气温曲线与降水概率：" +
      hours.slice(0, 6).map(function (h) {
        return h.label + " " + fmtTemp(h.temp, unit) + " 度";
      }).join("，") + "；最低 " + Math.round(toUnit(lo, unit)) + " 度，最高 " + Math.round(toUnit(hi, unit)) + " 度"
    );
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

  /// 7 天：横向 7 格。每格一行「低温 — 温区条 — 高温」：
  /// - 温区条按**全周公共温标**定位（标题右侧写明全周温区），7 格可以直接对比；
  /// - 颜色按**绝对温度**取色（冷端 cool → 热端 warm，插值位置 = 在全周温区里的位置），
  ///   不再「每天都铺一条完整的冷→暖渐变」（那会让颜色失去含义）；
  /// - 低温在左、高温在右，数字与条两端一一对应；不再画「当前温度圆点」（用户读不懂，且当前温度 hero 已有）。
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
      // 不做蓝橙插值（中点会混成灰）；精确数值由两侧数字负责，颜色只做一眼冷热。
      var mid = (low === null ? high : high === null ? low : (low + high) / 2);
      if (mid === null) {
        return cool;
      }
      return clamp((mid - lo) / range, 0, 1) < 0.5 ? cool : warm;
    }

    var html = [];
    var cells = [];
    for (var i = 0; i < model.days.length; i++) {
      var d = model.days[i];
      var low = toUnit(d.tmin, unit);
      var high = toUnit(d.tmax, unit);
      var left = low === null ? 0 : clamp(((low - lo) / range) * 100, 0, 100);
      var width = low === null || high === null ? 8 : Math.max(6, ((high - low) / range) * 100);
      if (left + width > 100) {
        width = Math.max(4, 100 - left);
      }
      var fill = low === null && high === null ? "var(--text-tertiary)" : colorFor(low, high);
      var pop = d.pop === null || d.pop < 20 ? "" : '<span class="wx-day-pop" title="降水概率 ' + Math.round(d.pop) + '%"><i class="wx-drop"></i>' + Math.round(d.pop) + "</span>";
      cells.push(
        '<div class="wx-day' + (i === 0 ? " is-today" : "") + '" role="listitem">',
        '<span class="wx-day-name">' + escapeHtml(i === 0 ? "今天" : weekDayOf(d.date)) + "</span>",
        '<span class="wx-day-glyph">' + glyphSvg(glyphFor(d.code, true), "wx-glyph-svg") + "</span>",
        '<span class="wx-day-range">',
        '<span class="wx-day-low">' + escapeHtml(fmtTemp(d.tmin, unit)) + "°</span>",
        '<span class="wx-day-scale" role="img" aria-label="当天气温范围"><i class="wx-day-bar" style="left:' + left.toFixed(1) +
          "%;width:" + width.toFixed(1) + "%;background:" + fill + '"></i></span>',
        '<span class="wx-day-high">' + escapeHtml(fmtTemp(d.tmax, unit)) + "°</span>",
        "</span>",
        pop,
        "</div>"
      );
    }
    html.push(
      '<div class="wx-sec-head"><span class="wx-sec-title">未来 7 天</span>',
      '<span class="wx-sec-range">全周 ' + escapeHtml(String(Math.round(lo))) + "° ~ " + escapeHtml(String(Math.round(hi))) + '°<span class="wx-sec-hint"> · 低温 → 高温</span></span></div>',
      '<div class="wx-day-list" role="list">' + cells.join("") + "</div>"
    );
    q(self, ".wx-days").innerHTML = html.join("");
    q(self, ".wx-days").setAttribute("aria-label", "未来 7 天预报：每天显示最低到最高温度，温区条按全周 " + Math.round(lo) + " 到 " + Math.round(hi) + " 度定位");
  }

  /// 关键指标行（不是 11 瓷砖）：同权重、同基线、无盒子。
  /// 风与空气（单独一行，比底部指标行更醒目）：
  /// - 风：风向箭头 + 风向名 + 风力等级 + 风速 km/h（+ 阵风）；
  /// - 空气：AQI + 等级（色点）+ PM2.5 / PM10 / O₃ 主要污染物。
  /// 窄卡由容器查询收起次要读数（阵风/风速/污染物），不会挤成乱行。
  function renderAtmos(self, entry) {
    var model = entry.model;
    var air = entry.air || null;
    var speed = round(model.now.wind);
    var gust = round(model.now.gust);
    var dir = model.now.dir;
    var calm = speed !== null && speed < 1;
    var compassInfo = compass(dir);
    var level = windLevel(model.now.wind);
    var windName = dir === null ? "—" : calm ? "静风" : compassInfo.name;

    var head = [];
    if (windName && windName !== "—") {
      head.push(windName);
    }
    if (!calm && level !== null) {
      head.push(level + " 级");
    }
    var windMain = head.length ? head.join(" ") : "—";
    var arrow =
      dir !== null && !calm
        ? '<svg class="wx-wind-arrow" viewBox="0 0 24 24" aria-hidden="true" style="transform:rotate(' +
          compassInfo.turn + 'deg)"><path d="M12 4v13M12 17l-4-4M12 17l4-4"/></svg>'
        : "";

    var windSub = [];
    if (speed !== null) {
      windSub.push('<span class="wx-atmos-sub wx-wind-speed">' + speed + " km/h</span>");
    }
    var showGust = gust !== null && gust > 0 && (speed === null || gust > speed);
    if (showGust) {
      windSub.push('<span class="wx-atmos-sub wx-wind-gust">阵风 ' + gust + "</span>");
    }
    var windTitle =
      "风：" + windMain +
      (speed === null ? "" : " · 风速 " + speed + " km/h") +
      (showGust ? " · 阵风 " + gust + " km/h" : "") +
      (dir === null ? "" : " · 来向 " + Math.round(dir) + "°");

    var aqi = air && air.aqi !== null && air.aqi !== undefined ? round(air.aqi) : null;
    var airMain = aqi === null ? "AQI —" : "AQI " + aqi + " " + aqiWord(aqi);
    var airDot = aqi === null ? "is-none" : aqi <= 50 ? "is-good" : aqi <= 100 ? "is-moderate" : "is-bad";
    var airParts = [];
    if (air && air.pm25 !== null && air.pm25 !== undefined) {
      airParts.push("PM2.5 " + round(air.pm25));
    }
    if (air && air.pm10 !== null && air.pm10 !== undefined) {
      airParts.push("PM10 " + round(air.pm10));
    }
    if (air && air.o3 !== null && air.o3 !== undefined) {
      airParts.push("O₃ " + round(air.o3));
    }
    var airSub = airParts.length ? '<span class="wx-atmos-sub wx-air-parts">' + escapeHtml(airParts.join(" · ")) + "</span>" : "";
    // 接口字段是 us_aqi（美国 AQI 标准）；等级词沿用同一套粗粒度中文档位。
    var airTitle = "空气：US AQI " + (aqi === null ? "—" : aqi + " " + aqiWord(aqi)) +
      (airParts.length ? " · " + airParts.join(" · ") + "（污染物浓度单位 μg/m³）" : "");

    var html = [
      '<span class="wx-atmos-item" title="' + escapeHtml(windTitle) + '">',
      '<i class="wx-atmos-k">风</i>',
      arrow,
      '<b class="wx-atmos-main">' + escapeHtml(windMain) + "</b>",
      windSub.join(""),
      "</span>",
      '<span class="wx-atmos-item" title="' + escapeHtml(airTitle) + '">',
      '<i class="wx-atmos-k">空气</i>',
      '<i class="wx-air-dot ' + airDot + '" aria-hidden="true"></i>',
      '<b class="wx-atmos-main">' + escapeHtml(airMain) + "</b>",
      airSub,
      "</span>",
    ];
    var container = q(self, ".wx-atmos");
    container.innerHTML = html.join("");
    container.setAttribute("aria-label", windTitle + "；" + airTitle);
  }

  function renderMetrics(self, entry) {
    var model = entry.model;
    var vis = model.hours.length ? model.hours[0].vis : null;
    var visText = vis === null ? "—" : vis >= 10000 ? "10km+" : (vis / 1000).toFixed(1) + "km";
    var uv = model.days.length ? model.days[0].uv : null;

    function item(label, value) {
      return '<span class="wx-metric"><i>' + escapeHtml(label) + "</i><b>" + value + "</b></span>";
    }

    var html = [];
    html.push(item("湿度", escapeHtml(dash(round(model.now.hum) === null ? null : round(model.now.hum) + "%"))));
    html.push(item("能见度", escapeHtml(visText)));
    html.push(item("UV", escapeHtml(uv === null ? "—" : Math.round(uv) + " " + uvWord(uv))));
    html.push(item("气压", escapeHtml(dash(round(model.now.pressure) === null ? null : round(model.now.pressure) + "hPa"))));
    q(self, ".wx-metrics").innerHTML = html.join("");
  }

  function renderFoot(self, entry) {
    var model = entry.model;
    var day = model.days.length ? model.days[0] : null;
    var stale = entry.stale ? "缓存 · " : "";
    var left = day ? "日出 " + escapeHtml(day.rise) + " · 日落 " + escapeHtml(day.set) : "";
    q(self, ".wx-foot").innerHTML = [
      "<span>" + escapeHtml(left) + "</span>",
      '<span class="wx-foot-right">' + escapeHtml(stale + relTime(entry.at, Date.now())) + " · open-meteo</span>",
    ].join("");
  }

  /* ---- 尺寸 / 布局（块级降级）-------------------------------------------- */

  // 变体：保留哪些块（按价值从高到低）。丢弃顺序 = metrics → atmos → days → hours
  // （先丢湿度/能见度等辅助指标，再丢风/空气，然后 7 天，最后曲线）。
  // 多地点时最前面还有「其他地点」块：它比预报更晚才丢（最后只剩它与 Hero）。
  var VARIANT_SETS = [
    ["hours", "days", "atmos", "metrics"],
    ["hours", "days", "atmos"],
    ["hours", "days"],
    ["hours"],
    [],
  ];
  var VARIANT_SETS_PLACES = [
    ["places", "hours", "days", "atmos", "metrics"],
    ["places", "hours", "days", "atmos"],
    ["places", "hours", "days"],
    ["places", "hours"],
    ["places"],
    [],
  ];
  var ALL_BLOCKS = ["places", "hours", "days", "atmos", "metrics"];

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
    var out = { meta: 0, hero: 0, places: 0, hours: 0, days: 0, atmos: 0, metrics: 0, foot: 0 };
    var meta = q(self, ".wx-meta");
    var hero = q(self, ".wx-hero");
    var foot = q(self, ".wx-foot");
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
    if (foot) {
      out.foot = foot.getBoundingClientRect().height;
    }
    var blocks = ALL_BLOCKS;
    var hidden = [];
    for (var i = 0; i < blocks.length; i++) {
      var el = q(self, ".wx-" + blocks[i]);
      if (!el) {
        continue;
      }
      if (el.classList.contains("is-off")) {
        el.classList.remove("is-off");
        hidden.push(el);
      }
      out[blocks[i]] = el.getBoundingClientRect().height;
    }
    for (var h = 0; h < hidden.length; h++) {
      hidden[h].classList.add("is-off");
    }
    return out;
  }

  /// 某个块组合下，内容区需要的总高（累加各段 + 间隙 + 内边距）。
  function requiredHeight(pieces, set) {
    var h = pieces.meta + pieces.hero + pieces.foot;
    h += 32; // .wx-content 的上下内边距
    h += 8; // Hero 底部内边距
    h += 8; // 页脚顶部内边距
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
    applyScene(self);
  }

  /* ---- 外观 -------------------------------------------------------------- */

  function syncAppearance(self) {
    var a = self.ctx.appearance || {};
    self.el.classList.toggle("static", !!a.reducedMotion || !animationsOn(self.ctx));
    self.el.classList.toggle("saver", a.performanceTier === "saver");
    self.el.classList.toggle("hc", !!a.highContrast);
  }

  /* ---- 闪电节奏（局部、偶发）-------------------------------------------- */

  function lightningTick(self) {
    if (!self.el || self.el.classList.contains("static") || self.el.classList.contains("saver")) {
      return;
    }
    if (!self.scene || self.scene.storm !== 1) {
      return;
    }
    if (Math.random() > 0.05) {
      return;
    }
    if (self.flashTimer) {
      return;
    }
    self.el.classList.add("flashing");
    self.flashTimer = setTimeout(function () {
      self.flashTimer = null;
      if (self.el) {
        self.el.classList.remove("flashing");
      }
    }, 620);
  }

  /// 秒级节拍：1/30 拍做「过期重拉 + 脚注刷新」，其余拍只管闪电随机节奏。
  function tick(self) {
    self.ticks++;
    lightningTick(self);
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
    renderFoot(self, activeEntry(self) || { at: 0, stale: false });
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
          return fetchAir(self.ctx, place)
            .catch(function () {
              return entry.air || null;
            })
            .then(function (air) {
              entry.model = model;
              entry.air = air;
              entry.at = Date.now();
              entry.stale = false;
              entry.error = false;
              writeCache(self);
            });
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
        air: old ? old.air : null,
        at: old ? old.at : 0,
        stale: old ? old.stale : false,
        error: false,
        loading: false,
      };
    });

    var stillThere = self.entries.some(function (entry) {
      return entry.key === self.active;
    });
    if (!stillThere) {
      self.active = self.entries[0].key;
    }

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
        return self.ctx.storage
          .get(ACTIVE_KEY)
          .catch(function () {
            return null;
          })
          .then(function (active) {
            self.cache = map && typeof map === "object" ? map : {};
            if (typeof active === "string" && active) {
              self.active = active;
            }
          });
      });
  }

  function writeCache(self) {
    try {
      var map = {};
      self.entries.forEach(function (entry) {
        if (entry.model && entry.place) {
          map[entry.key] = { place: entry.place, model: entry.model, air: entry.air || null, at: entry.at };
        }
      });
      self.ctx.storage.set(CACHE_KEY, map).catch(function () {});
      self.ctx.storage.set(ACTIVE_KEY, self.active).catch(function () {});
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
        air: hit ? hit.air : null,
        at: hit ? hit.at : 0,
        stale: !!hit,
        error: false,
        loading: false,
      };
    });
    var stillThere = self.entries.some(function (entry) {
      return entry.key === self.active;
    });
    if (!stillThere) {
      self.active = self.entries[0].key;
    }
  }

  /* ---- 生命周期 ---------------------------------------------------------- */

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.entries = [];
      this.active = AUTO_KEY;
      this.cache = {};
      this.scene = null;
      this.sceneKey = null;
      this.sceneSeed = 0;
      this.activeModel = null;
      this.ticks = 0;
      this.flashTimer = null;
      this.variant = 0;
      this.blocks = VARIANT_SETS[0];
      this.skyHeight = 240;

      ctx.root.innerHTML = [
        '<div class="weather">',
        '  <div class="wx-scene" aria-hidden="true">',
        '    <div class="wx-clip">',
        '      <div class="wx-sky"></div>',
        '      <div class="wx-fx"></div>',
        '      <div class="wx-scrim"></div>',
        "    </div>",
        "  </div>",
        '  <div class="wx-content">',
        '    <div class="wx-meta"></div>',
        '    <div class="wx-hero" role="status"></div>',
        '    <div class="wx-data">',
        '      <div class="wx-places"></div>',
        '      <div class="wx-hours"></div>',
        '      <div class="wx-days"></div>',
        '      <div class="wx-atmos"></div>',
        '      <div class="wx-metrics"></div>',
        "    </div>",
        '    <div class="wx-foot"></div>',
        "  </div>",
        "</div>",
      ].join("");
      this.el = ctx.root.querySelector(".weather");

      var self = this;
      this.onPlacesClick = function (event) {
        var target = event.target;
        var button = target && target.closest ? target.closest(".wx-pcard") : null;
        if (!button || !self.el || !self.el.contains(button)) {
          return;
        }
        var key = button.getAttribute("data-key");
        if (!key || key === self.active) {
          return;
        }
        var previous = self.active;
        self.active = key;
        writeCache(self);
        renderAll(self);
        // 切换后原当前地点进入「其他地点」块：把键盘焦点交给它，别让焦点掉到 body。
        var cards = self.el.querySelectorAll ? self.el.querySelectorAll(".wx-pcard") : [];
        for (var i = 0; i < cards.length; i++) {
          if (cards[i].getAttribute("data-key") === previous && cards[i].focus) {
            cards[i].focus();
            break;
          }
        }
      };
      var placesBlock = this.el.querySelector(".wx-places");
      if (placesBlock) {
        placesBlock.addEventListener("click", this.onPlacesClick);
      }
    },

    start: function () {
      var self = this;
      syncAppearance(this);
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
      syncAppearance(this);
      if (locationsKey(settings) !== previous) {
        reloadLocations(this).catch(function () {});
      } else {
        renderAll(this);
      }
    },

    onSizeChanged: function () {
      syncLayout(this);
    },

    onAppearanceChanged: function () {
      syncAppearance(this);
    },

    dispose: function () {
      if (this.timer) {
        this.ctx.clearInterval(this.timer);
        this.timer = null;
      }
      if (this.flashTimer) {
        clearTimeout(this.flashTimer);
        this.flashTimer = null;
      }
      if (this.el && this.onPlacesClick) {
        var placesBlock = this.el.querySelector(".wx-places");
        if (placesBlock) {
          placesBlock.removeEventListener("click", this.onPlacesClick);
        }
      }
    },
  });
})();
