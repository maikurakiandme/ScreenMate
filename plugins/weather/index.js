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
  var CACHE_LIMIT = 8;
  // 其他地点块：最多同屏 2 行、每 8 个托管节拍（≈8 秒）轮换一页（副屏不能点击，只能自动轮换）。
  var PLACES_PAGE_SIZE = 2;
  var PLACES_ROTATE_TICKS = 8;
  var WEEK = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];
  var MOON_NAMES = ["新月", "娥眉月", "上弦月", "盈凸月", "满月", "亏凸月", "下弦月", "残月"];

  // 高度降级：块级（不是行级）→ 不可能露半行（变体集合定义见「尺寸 / 布局」段）。
  var FIT_TOLERANCE = 8;
  // 日月弧：早晚在天区下沿（24%），正午抬到 12% 左右 → 见 lightPos。
  // 日 / 月（及其光晕）允许到达的最低位置（天区下沿，百分比）→ 不得掉进数据区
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

  function pick(list, index) {
    return list && list.length > index ? list[index] : null;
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
        time: String(hTimes[idx]),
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

  /// 云光 = **柔和云纱**（不是剪影）：几枚重叠的径向渐变椭圆，边缘自然消散。
  ///
  /// v11（2026-12-26）：旧版是描边清晰的卡通云块，贴在玻璃上像「贴纸」，
  /// 与宿主深色玻璃的质感割裂。现在只留一团缓慢漂移的云气（光，而不是形状），
  /// viewBox 固定比例（240×84）→ 不会随卡片宽高比被拉扁；颜色仍来自 manifest provider。
  function cloudSvg(uid, top, base) {
    return (
      "<svg class=\"wx-cloud-inner\" viewBox=\"0 0 240 84\" preserveAspectRatio=\"xMidYMid meet\" aria-hidden=\"true\">" +
      "<defs>" +
      "<radialGradient id=\"wx-cloud-a-" + uid + "\" cx=\"50%\" cy=\"50%\" r=\"50%\">" +
      "<stop offset=\"0\" stop-color=\"" + alpha(top, "78") + "\"/>" +
      "<stop offset=\"0.55\" stop-color=\"" + alpha(top, "36") + "\"/>" +
      "<stop offset=\"1\" stop-color=\"" + alpha(top, "00") + "\"/>" +
      "</radialGradient>" +
      "<radialGradient id=\"wx-cloud-b-" + uid + "\" cx=\"50%\" cy=\"50%\" r=\"50%\">" +
      "<stop offset=\"0\" stop-color=\"" + alpha(base || top, "5c") + "\"/>" +
      "<stop offset=\"0.6\" stop-color=\"" + alpha(base || top, "20") + "\"/>" +
      "<stop offset=\"1\" stop-color=\"" + alpha(base || top, "00") + "\"/>" +
      "</radialGradient>" +
      "</defs>" +
      "<ellipse cx=\"120\" cy=\"46\" rx=\"116\" ry=\"32\" fill=\"url(#wx-cloud-a-" + uid + ")\"/>" +
      "<ellipse cx=\"84\" cy=\"36\" rx=\"78\" ry=\"30\" fill=\"url(#wx-cloud-a-" + uid + ")\"/>" +
      "<ellipse cx=\"164\" cy=\"40\" rx=\"66\" ry=\"24\" fill=\"url(#wx-cloud-b-" + uid + ")\"/>" +
      "</svg>"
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
    var d = dotsTilePath(rand, saver ? 32 : 52, 0.45, 1.25, w, h);
    return svgDataUri(
      "<svg xmlns='http://www.w3.org/2000/svg' width='" + w + "' height='" + h + "' viewBox='0 0 " + w + " " + h + "'>" +
      "<path d='" + d + "' fill='" + alpha(color, layer === 0 ? "e6" : "8c") + "'/></svg>"
    );
  }

  /// 雨丝瓦片：固定像素尺寸 + 平铺 → 卡片再宽再窄，雨丝粗细与倾角都不变。
  function rainTile(color, layer, rain, slant) {
    var rand = rng(seedOf(layer, 701));
    var dens = rain >= 3 ? 22 : rain === 2 ? 16 : 10;
    var count = Math.round(dens * (RAIN_TILE_W / 260));
    var d = rainTilePath(rand, count, RAIN_TILE_W, TILE, slant, 8 + layer * 2, 20 + layer * 8);
    var a = layer === 0 ? "78" : layer === 1 ? "48" : "2c";
    var sw = (1.1 - layer * 0.22).toFixed(2);
    return svgDataUri(
      "<svg xmlns='http://www.w3.org/2000/svg' width='" + RAIN_TILE_W + "' height='" + TILE + "' viewBox='0 0 " + RAIN_TILE_W + " " + TILE + "'>" +
      "<path d='" + d + "' fill='none' stroke='" + alpha(color, a) + "' stroke-width='" + sw + "' stroke-linecap='round'/></svg>"
    );
  }

  /// 雪点瓦片：同上，固定像素平铺。
  function snowTile(color, layer, snow) {
    var rand = rng(seedOf(layer, 907));
    var dens = snow >= 3 ? 40 : snow === 2 ? 30 : 20;
    var count = Math.round(dens * (SNOW_TILE_W / 200));
    var d = dotsTilePath(rand, count, 0.8, 2.0, SNOW_TILE_W, TILE);
    return svgDataUri(
      "<svg xmlns='http://www.w3.org/2000/svg' width='" + SNOW_TILE_W + "' height='" + TILE + "' viewBox='0 0 " + SNOW_TILE_W + " " + TILE + "'>" +
      "<path d='" + d + "' fill='" + alpha(color, layer === 0 ? "dc" : "9c") + "'/></svg>"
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
      cloudDur: Math.round(64 - 36 * strength * factor),
      fogDur: Math.round(52 - 24 * strength * factor),
      slant: dirKnown ? horizontal * (0.10 + 0.28 * strength) : 0.12,
      rainK: (1 - 0.22 * strength).toFixed(2),
      swayX: (swayDir * swayAmp).toFixed(2) + "em",
    };
  }

  /// 日 / 月（光源）在卡片上的位置（百分比）：沿日弧横移 + 纵向在天区上下移动。
  /// 天空辉光 / 光晕 / 日月光盘共用同一坐标，不会各算各的。
  function lightPos(scene) {
    var p = scene.progress;
    return {
      x: 62 + 26 * p,
      y: clamp(28 - 16 * Math.sin(Math.PI * p), 10, SKY_MAX_PCT),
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
          '<stop offset="0.18" stop-color="' + alpha(disc, "d8") + '"/>',
          '<stop offset="0.42" stop-color="' + alpha(disc, "5c") + '"/>',
          '<stop offset="0.72" stop-color="' + alpha(disc, "1c") + '"/>',
          '<stop offset="1" stop-color="' + alpha(disc, "00") + '"/>',
          "</radialGradient></defs>",
          '<circle cx="50" cy="50" r="50" fill="url(#wx-sun-glow)"/>',
          '<circle cx="50" cy="50" r="20" fill="' + alpha(disc, "ff") + '"/>',
          '<circle cx="42" cy="42" r="6" fill="' + alpha(disc, "ff") + '" fill-opacity="0.45"/>',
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
          '<stop offset="0" stop-color="' + alpha(moonColor, "8c") + '"/>',
          '<stop offset="0.4" stop-color="' + alpha(moonColor, "2e") + '"/>',
          '<stop offset="0.75" stop-color="' + alpha(moonColor, "10") + '"/>',
          '<stop offset="1" stop-color="' + alpha(moonColor, "00") + '"/>',
          "</radialGradient></defs>",
          '<circle cx="50" cy="50" r="50" fill="url(#wx-moon-glow)"/>',
          '<circle cx="50" cy="50" r="26" fill="' + dark + '"/>',
          '<g transform="translate(50,50)"><path d="' + moonPhasePath(26, scene.moonInfo.phase) + '" fill="' + alpha(moonColor, "f8") + '"/></g>',
          "</svg>"
        );
      }
    }

    // ---- 光源呼吸圈（柔光，只动 transform / opacity）：给整卡一点「活着」的呼吸感 ----
    if (scene.sun || scene.moon) {
      var lp = lightPos(scene);
      var auraColor = scene.night ? providerHex(ctx, "moon") : scene.dusk ? providerToHex(ctx, "sun") : providerHex(ctx, "sun");
      if (auraColor) {
        html.push(
          '<div class="wx-aura" style="left:' + lp.x.toFixed(1) + "%;top:" + lp.y.toFixed(1) +
          "%;background-image:radial-gradient(circle at 50% 50%," + alpha(auraColor, scene.night ? "3a" : "40") +
          " 0%," + alpha(auraColor, "16") + " 40%," + alpha(auraColor, "00") + ' 72%)"></div>'
        );
      }
    }

    // ---- 云（柔和云纱：固定宽高比盒子 + 径向渐变椭圆，无描边）----
    if (scene.clouds > 0) {
      var cloudTop = providerHex(ctx, "cloud");
      var cloudBase = providerToHex(ctx, "cloud");
      if (scene.storm === 1) {
        cloudTop = providerHex(ctx, "sky-storm") || cloudTop;
        cloudBase = providerToHex(ctx, "cloud") || cloudBase;
      }
      if (cloudTop) {
        var cloudCount = scene.clouds >= 3 ? 4 : scene.clouds === 2 ? 3 : 1;
        for (var c = 0; c < cloudCount; c++) {
          var rand2 = rng(sceneSeedGlobal + 401 + c * 53);
          // 横向铺开（−6%..80%）：每一团都在画面里，只做小幅度慢漂（云停在原地呼吸）。
          var left = -6 + (c / Math.max(1, cloudCount)) * 86 + (rand2() - 0.5) * 10;
          var isBack = c % 2 === 1;
          var top = isBack ? 2 + rand2() * 14 : 6 + rand2() * 22;
          var width = isBack ? 44 + rand2() * 16 : 54 + rand2() * 20;
          var opacity = isBack ? 0.52 : 0.88;
          var delay = -(10 + rand2() * 120);
          html.push(
            '<div class="wx-cloud" style="left:' + left.toFixed(1) + "%;top:" + top.toFixed(1) +
            "%;width:" + width.toFixed(1) + "%;opacity:" + opacity.toFixed(2) +
            ";animation-delay:" + delay.toFixed(0) +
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
            alpha(fogColor, "14") + " 0%," +
            alpha(fogTo || fogColor, "28") + " 26%," +
            alpha(fogColor, "32") + " 52%," +
            alpha(fogTo || fogColor, "00") + " 86%)",
          "radial-gradient(70% 40% at 28% 52%," + alpha(fogTo || fogColor, "2a") + " 0%," + alpha(fogColor, "00") + " 100%)",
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
            alpha(hueRotate(base, a * 40), "30") + '" stroke-width="2.2"/>';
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
          '<ellipse cx="' + bx.toFixed(0) + '" cy="16" rx="36" ry="26" fill="' + alpha(boltColor, "66") + '"/>',
          '<path class="wx-bolt" d="' + boltPath(rand6, bx, 2, 58, 14) + '" fill="none" stroke="' + alpha(boltColor, "ff") +
          '" stroke-width="1.9" stroke-linejoin="round" stroke-linecap="round"/>',
          "</g></svg>"
        );
      }
    }

    return html.join("");
  }

  /// 天气形态没变、只有风况刷新时：**原地改 CSS 变量与雨丝瓦片**，
  /// 不重建 fx 子树 → 云/雨/雪的动画相位不重来、不跳。
  function updateWindVisuals(self) {
    var fx = activeFxLayer(self);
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

  /// 交叉淡入淡出（v8）：天空与粒子层各拆两个槽（a / b），新内容写到另一槽并切 is-on，
  /// CSS 用 opacity + visibility 过渡（淡入 0.8s；淡出结束后 visibility:hidden 不再绘制）。
  /// 以前直接 fx.innerHTML = 新场景 → 云/雨/雪瞬间旧灭新出（「云突然消失」的根因）。
  function activeFxLayer(self) {
    return q(self, self.fxSlot ? ".wx-fx-b" : ".wx-fx-a");
  }

  function swapSlot(self, kind, value) {
    var key = kind + "Slot";
    var next = self[key] ? 0 : 1;
    self[key] = next;
    var nextEl = q(self, ".wx-" + kind + "-" + (next ? "b" : "a"));
    var prevEl = q(self, ".wx-" + kind + "-" + (next ? "a" : "b"));
    if (kind === "sky") {
      nextEl.style.backgroundImage = value;
    } else {
      nextEl.innerHTML = value;
    }
    nextEl.classList.add("is-on");
    prevEl.classList.remove("is-on");
  }

  function applyScene(self) {
    var el = self.el;
    if (!el) {
      return;
    }
    var scene = self.scene;
    var ctx = self.ctx;

    if (!scene) {
      if (self.skyValue !== "") {
        self.skyValue = "";
        swapSlot(self, "sky", "");
      }
      if (self.fxHasContent) {
        self.fxHasContent = false;
        self.sceneKey = null;
        self.sceneBaseKey = null;
        swapSlot(self, "fx", "");
      }
      return;
    }

    // 「玻璃里的天光」（v11）：不再画一整块不透明天空板。
    // 玻璃质感就是卡片本身（可调不透明度 / 模糊 / 智能底色），场景只往上叠**会消散的光**：
    // 顶部一片淡入淡出的天光洗染 + 光源附近一团辉光。所有层都渐隐到透明，
    // 再加上 .wx-scene / .wx-clip 的柔边遮罩 → 四周没有矩形切线，亮壁纸下也还是同一块玻璃。
    var zenith = providerHex(ctx, scene.skyId);
    var horizon = providerToHex(ctx, scene.skyId);
    if (!zenith || !horizon) {
      zenith = zenith || horizon;
      horizon = horizon || zenith;
    }
    var mid = mix(zenith, horizon, 0.5);
    var deep = shade(zenith, 0.5);

    var lp = lightPos(scene);
    var lightX = lp.x;
    var lightY = lp.y;

    var glowColor = scene.night ? providerHex(ctx, "moon") : scene.dusk ? providerToHex(ctx, "sun") : providerHex(ctx, "sun");
    var glow = glowColor || horizon;
    var hasLight = !!(scene.sun || scene.moon);

    var layers = [];
    // ① 光源辉光（有日 / 月时才画）：大椭圆柔光，跟着光源走。
    if (hasLight) {
      layers.push(
        "radial-gradient(58% 46% at " + lightX.toFixed(1) + "% " + lightY.toFixed(1) + "%," +
        alpha(glow, scene.night ? "5c" : scene.dusk ? "7a" : "72") + " 0%," +
        alpha(glow, "28") + " 40%," +
        alpha(glow, "00") + " 78%)"
      );
    }
    // ①′ 云后薄光（没有日 / 月时）：画面右上方留一团柔光当作视觉落点，上半部不至于一片平。
    if (!hasLight) {
      layers.push(
        "radial-gradient(46% 34% at 70% 16%," +
        alpha(horizon, "3e") + " 0%," +
        alpha(horizon, "18") + " 42%," +
        alpha(horizon, "00") + " 78%)"
      );
    }
    // ② 天光洗染：以光源（或顶部中央）为心的大椭圆，向外自然消散到透明。
    //    越夜 / 雷暴越深一点；数据区（~75% 以下）完全露宿主玻璃。
    var washX = hasLight ? lightX.toFixed(1) : "50";
    var washY = hasLight ? lightY.toFixed(1) : "10";
    var lead = scene.night || scene.storm ? deep : zenith;
    var leadAlpha = scene.storm ? "80" : scene.night ? "7c" : scene.dusk ? "88" : scene.rain > 0 ? "60" : scene.skyId === "sky-overcast" ? "5a" : "70";
    layers.push(
      "radial-gradient(126% 96% at " + washX + "% " + washY + "%," +
      alpha(lead, leadAlpha) + " 0%," +
      alpha(mid, "40") + " 34%," +
      alpha(mid, "18") + " 56%," +
      alpha(mid, "00") + " 78%)"
    );
    // ③ 上沿薄光：给玻璃顶边一点受光（首尾透明 → 不会形成横带）。
    layers.push(
      "linear-gradient(180deg," +
      alpha(mid, "00") + " 0%," +
      alpha(mid, "2e") + " 12%," +
      alpha(horizon, "18") + " 30%," +
      alpha(horizon, "00") + " 54%)"
    );
    var skyValue = layers.join(",");
    if (skyValue !== self.skyValue) {
      self.skyValue = skyValue;
      swapSlot(self, "sky", skyValue);
    }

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
      var windOnly = baseKey === self.sceneBaseKey && self.fxHasContent;
      self.sceneKey = key;
      if (windOnly) {
        // 风况刷新：原地更新变量/瓦片，保留现有节点与动画相位。
        updateWindVisuals(self);
      } else {
        self.sceneBaseKey = baseKey;
        self.sceneSeed = hashKey(baseKey);
        swapSlot(self, "fx", sceneSvg(self));
        self.fxHasContent = true;
      }
    }

    // 日 / 月本体与光晕：落在辉光中心（只动活动层里的节点，淡出中的旧层不管）。
    var layer = activeFxLayer(self);
    var sunEl = layer.querySelector(".wx-sun");
    var moonEl = layer.querySelector(".wx-moon");
    if (sunEl) {
      sunEl.style.left = lightX.toFixed(1) + "%";
      sunEl.style.top = lightY.toFixed(1) + "%";
    }
    if (moonEl) {
      moonEl.style.left = lightX.toFixed(1) + "%";
      moonEl.style.top = lightY.toFixed(1) + "%";
    }
    var auraEl = layer.querySelector(".wx-aura");
    if (auraEl) {
      auraEl.style.left = lightX.toFixed(1) + "%";
      auraEl.style.top = lightY.toFixed(1) + "%";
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
    applyScene(self);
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
      var scene = hasModel ? sceneOf(e.model) : null;
      var day = hasModel && e.model.days && e.model.days.length ? e.model.days[0] : null;
      var tint = scene ? providerHex(self.ctx, scene.tint) : null;
      var glyph = scene
        ? '<span class="wx-prow-glyph"' + (tint ? ' style="color:' + tint + '"' : "") +
          ">" + glyphSvg(scene.glyph, "wx-glyph-svg") + "</span>"
        : "";
      var desc = hasModel ? scene.label : e.error ? "暂无数据" : "获取中…";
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
      "  " + hilo,
      "</div>",
    ].join("");

    q(self, ".wx-hero").setAttribute(
      "aria-label",
      "当前天气：" + scene.label + " " + fmtTemp(model.now.temp, unit) + " 度" +
      (day ? "，最高 " + fmtTemp(day.tmax, unit) + " 最低 " + fmtTemp(day.tmin, unit) : "")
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

    // 图表坐标系：viewBox 240×72（高 72px）——曲线带 y 6..36，刻度标签带 y 44..64。
    var n = hours.length;
    var span = Math.max(1, n - 1);
    var pts = [];
    for (var i = 0; i < n; i++) {
      var t = toUnit(hours[i].temp, unit);
      var y = t === null ? 22 : 36 - ((t - lo) / (hi - lo)) * 30;
      pts.push([Math.round(((i * 232) / span + 4) * 10) / 10, Math.round(y * 10) / 10]);
    }
    var line = smoothPath(pts);
    var area = line + " L" + pts[n - 1][0] + ",40 L" + pts[0][0] + ",40 Z";

    // 刻度索引：每 6 小时一个（含末项）→ 4~5 个标签。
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
      '  <svg class="wx-chart-svg" viewBox="0 0 240 72" preserveAspectRatio="none" aria-hidden="true">',
      '    <defs><linearGradient id="wx-area-fade" x1="0" y1="0" x2="0" y2="1">',
      '      <stop class="wx-area-stop" offset="0"/>',
      '      <stop class="wx-area-stop-end" offset="1"/>',
      "    </linearGradient></defs>",
      '    <path class="wx-chart-area" d="' + area + '"/>',
      '    <path class="wx-chart-line" d="' + line + '" vector-effect="non-scaling-stroke"/>',
      "  </svg>",
      '  <span class="wx-now-dot" aria-hidden="true" style="left:' + ((pts[0][0] / 240) * 100).toFixed(1) + "%;top:" + ((pts[0][1] / 72) * 100).toFixed(1) + '%"></span>',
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

  /// 7 天：横向 7 格，每格改**左右式**（v8）：
  /// - 左：星期 + 天气图标 + 降水概率（堆叠，省横向空间）；
  /// - 右：竖条 = 全周公共温标里的当日温区段（低温在下、高温在上，冷蓝暖橙）+ 高低温数字；
  ///   竖条位置直接可看出冷热与相对变化，颜色只做辅助，数字独立可读。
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
      // 竖条：全周最低 = 0%、最高 = 100%（bottom 定位，0 = 最冷）。
      var bottom = low === null ? 0 : clamp(((low - lo) / range) * 100, 0, 100);
      var height = low === null || high === null ? 8 : Math.max(6, ((high - low) / range) * 100);
      if (bottom + height > 100) {
        height = Math.max(4, 100 - bottom);
      }
      var fill = low === null && high === null ? "var(--text-tertiary)" : colorFor(low, high);
      var pop = d.pop === null || d.pop < 20 ? "" : '<span class="wx-day-pop" title="降水概率 ' + Math.round(d.pop) + '%"><i class="wx-drop"></i>' + Math.round(d.pop) + "%</span>";
      cells.push(
        '<div class="wx-day' + (i === 0 ? " is-today" : "") + '" role="listitem">',
        '<div class="wx-day-info">',
        '<span class="wx-day-name">' + escapeHtml(i === 0 ? "今天" : weekDayOf(d.date)) + "</span>",
        '<span class="wx-day-glyph">' + glyphSvg(glyphFor(d.code, true), "wx-glyph-svg") + "</span>",
        pop,
        "</div>",
        '<div class="wx-day-vwrap">',
        '<span class="wx-day-vbar" role="img" aria-label="当天气温范围 ' + escapeHtml(fmtTemp(d.tmin, unit)) + " 到 " +
          escapeHtml(fmtTemp(d.tmax, unit)) + ' 度"><i class="wx-day-vfill" style="bottom:' + bottom.toFixed(1) +
          "%;height:" + height.toFixed(1) + "%;background:" + fill + '"></i></span>',
        '<span class="wx-day-vnums">',
        '<span class="wx-day-high">' + escapeHtml(fmtTemp(d.tmax, unit)) + "°</span>",
        '<span class="wx-day-low">' + escapeHtml(fmtTemp(d.tmin, unit)) + "°</span>",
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
  /// 天光区的下沿（百分比）= Hero 底边：场景只在「天空区」（顶栏 + Hero）里出现，
  /// 到数据区之前淡出。卡片被压矮时数据区上移 → 淡出线跟着上移，雨雪不会飘到图表上。
  function updateSkyEnd(self) {
    var el = self.el;
    if (!el) {
      return;
    }
    var hero = q(self, ".wx-hero");
    var rootRect = el.getBoundingClientRect ? el.getBoundingClientRect() : null;
    var heroRect = hero && hero.getBoundingClientRect ? hero.getBoundingClientRect() : null;
    var end = 0.78;
    if (rootRect && heroRect && rootRect.height > 0) {
      end = clamp((heroRect.bottom - rootRect.top) / rootRect.height, 0.3, 0.82);
    }
    if (!el.style || typeof el.style.setProperty !== "function") {
      return;
    }
    var fade = Math.max(0.06, end - 0.2);
    el.style.setProperty("--wx-sky-fade", (fade * 100).toFixed(1) + "%");
    el.style.setProperty("--wx-sky-end", (end * 100).toFixed(1) + "%");
  }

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
    updateSkyEnd(self);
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

  /// 秒级节拍：1/30 拍做「过期重拉」，其余拍只管闪电随机节奏与地点轮换。
  function tick(self) {
    self.ticks++;
    lightningTick(self);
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
      this.scene = null;
      this.sceneKey = null;
      this.sceneBaseKey = null;
      this.sceneSeed = 0;
      this.activeModel = null;
      this.ticks = 0;
      this.flashTimer = null;
      this.variant = 0;
      this.blocks = VARIANT_SETS[0];
      this.skyHeight = 240;
      // 交叉淡入淡出的两个槽（0 = a / 1 = b）与当前值（只在值真的变了才切槽）。
      this.skySlot = 1;
      this.fxSlot = 1;
      this.skyValue = null;
      this.fxHasContent = false;
      // 其他地点轮换页码。
      this.placesPage = 0;

      ctx.root.innerHTML = [
        '<div class="weather">',
        '  <div class="wx-scene" aria-hidden="true">',
        '    <div class="wx-clip">',
        '      <div class="wx-sky"><div class="wx-sky-layer wx-sky-a"></div><div class="wx-sky-layer wx-sky-b"></div></div>',
        '      <div class="wx-fx"><div class="wx-fx-layer wx-fx-a"></div><div class="wx-fx-layer wx-fx-b"></div></div>',
        "    </div>",
        "  </div>",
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
    },
  });
})();
