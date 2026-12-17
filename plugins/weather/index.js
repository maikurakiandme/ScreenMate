// 天气插件 v2（内置）：完整天气面板 + 随真实天气联动的分层场景动画。
// 方案与决策记录：docs/design/43；插件规范：docs/design/42。
//
// 数据源（全部免密钥 https，只走宿主数据桥 net.fetch）：
//   - 实况/逐时/逐日/日出日落/UV/分钟级降水：api.open-meteo.com（一次请求）
//   - 空气质量：air-quality-api.open-meteo.com
//   - 地理编码：geocoding-api.open-meteo.com → photon.komoot.io 兜底（CJK 查询 Photon 优先，
//     open-meteo 对中国区县覆盖差；「武侯区 / 朝阳区」只有 Photon 查得到）
//   - 自动定位：ipwho.is（IP → 坐标）→ bigdatacloud 反查（中文区县标签）
//
// 合规（规范 42 / 门禁）：
//   - 颜色唯一来源 = manifest theme.providers，经 ctx.theme 读；透明度变体 = hex + 两位 alpha
//     后缀（JS 源码里没有任何颜色字面量）；
//   - 定时器只用 ctx.setInterval（回调 .bind(this) 双保险）；缓存走 ctx.storage；
//   - 场景动画全部是 CSS（transform/opacity），JS 只写类与内联色；闪电 = 托管定时器随机调度
//     的一次性 class 切换；所有网络/设置文本拼 HTML 前转义。
(function () {
  "use strict";

  /* ---- 天气码：描述 / emoji / 场景族 ------------------------------------ */

  var CODES = {
    0: { t: "晴", e: "☀️", f: "clear" },
    1: { t: "大致晴朗", e: "🌤️", f: "partly" },
    2: { t: "局部多云", e: "⛅", f: "partly" },
    3: { t: "阴", e: "☁️", f: "cloudy" },
    45: { t: "有雾", e: "☁️", f: "fog" },
    48: { t: "雾凇", e: "☁️", f: "fog" },
    51: { t: "小毛毛雨", e: "🌦️", f: "rain" },
    53: { t: "毛毛雨", e: "🌦️", f: "rain" },
    55: { t: "大毛毛雨", e: "🌧️", f: "rain" },
    56: { t: "冻毛毛雨", e: "🌧️", f: "rain" },
    57: { t: "强冻毛毛雨", e: "🌧️", f: "rain" },
    61: { t: "小雨", e: "🌦️", f: "rain" },
    63: { t: "中雨", e: "🌧️", f: "rain" },
    65: { t: "大雨", e: "🌧️", f: "rain" },
    66: { t: "冻雨", e: "🌧️", f: "rain" },
    67: { t: "强冻雨", e: "🌧️", f: "rain" },
    71: { t: "小雪", e: "🌨️", f: "snow" },
    73: { t: "中雪", e: "🌨️", f: "snow" },
    75: { t: "大雪", e: "❄️", f: "snow" },
    77: { t: "米雪", e: "🌨️", f: "snow" },
    80: { t: "阵雨", e: "🌦️", f: "rain" },
    81: { t: "强阵雨", e: "🌧️", f: "rain" },
    82: { t: "暴雨", e: "⛈️", f: "storm" },
    85: { t: "阵雪", e: "🌨️", f: "snow" },
    86: { t: "强阵雪", e: "❄️", f: "snow" },
    95: { t: "雷阵雨", e: "⛈️", f: "storm" },
    96: { t: "雷暴伴冰雹", e: "⛈️", f: "storm" },
    99: { t: "强雷暴伴冰雹", e: "⛈️", f: "storm" },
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
  var MOON_ICONS = ["🌑", "🌒", "🌓", "🌔", "🌕", "🌖", "🌗", "🌘"];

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

  /// 主题色（manifest theme.providers）：拿不到就退回 token 引用（同样不是颜色字面量）。
  function themeColor(ctx, id, field, fallback) {
    var providers = (ctx.theme && ctx.theme.providers) || {};
    var hit = providers[id];
    var v = hit && hit[field];
    return typeof v === "string" && v.charAt(0) === "#" ? v : fallback;
  }

  /// 透明度变体 = 两位 alpha 后缀；非 hex（token 兜底）原样返回。
  function withAlpha(hex, alpha) {
    return hex.charAt(0) === "#" ? hex + alpha : hex;
  }

  /// 色相旋转（彩虹用）：运行时数值计算，源码里不出现颜色字面量。
  function hueRotate(hex, deg) {
    if (hex.charAt(0) !== "#" || hex.length < 7) {
      return hex;
    }
    var r = parseInt(hex.slice(1, 3), 16) / 255;
    var g = parseInt(hex.slice(3, 5), 16) / 255;
    var b = parseInt(hex.slice(5, 7), 16) / 255;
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
      var s = x.toString(16);
      return s.length < 2 ? "0" + s : s;
    }
    return "#" + ch(hue2rgb(p, q, h + 1 / 3)) + ch(hue2rgb(p, q, h)) + ch(hue2rgb(p, q, h - 1 / 3));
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

  /// 月相（本地推算，不发请求）：返回相位 0..1（0 = 新月）、照明比例与名称/图标。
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
    return { phase: phase, illum: illum, waxing: phase < 0.5, name: MOON_NAMES[index], icon: MOON_ICONS[index] };
  }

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
      return {
        label: joinLabel(hit.admin2 || hit.admin1, hit.name),
        lat: hit.latitude,
        lon: hit.longitude,
      };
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
      return {
        label: joinLabel(prop.city || prop.state, prop.name),
        lat: hit.geometry.coordinates[1],
        lon: hit.geometry.coordinates[0],
      };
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

    // 逐时从「当前小时」开始取 24 档。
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
      sun: {
        rise: days.length ? days[0].rise : "—",
        set: days.length ? days[0].set : "—",
      },
    };
  }

  function fetchAir(ctx, place) {
    var url =
      "https://air-quality-api.open-meteo.com/v1/air-quality?timezone=auto" +
      "&latitude=" + place.lat + "&longitude=" + place.lon +
      "&current=pm10,pm2_5,ozone,us_aqi";
    return fetchJson(ctx, url).then(function (data) {
      var cur = (data && data.current) || {};
      return {
        aqi: num(cur.us_aqi),
        pm25: num(cur.pm2_5),
        pm10: num(cur.pm10),
        o3: num(cur.ozone),
      };
    });
  }

  /* ---- 场景 -------------------------------------------------------------- */

  /// 实况 → 场景描述（族 / 降水强度 / 星月云雾）：只有描述变化时才重刷场景色。
  function sceneOf(model) {
    var now = model.now;
    var info = CODES[now.code] || { t: "未知", e: "🌡️", f: "cloudy" };
    var family = info.f;
    var night = now.isDay === 0;

    var rain = 0;
    var snow = 0;
    if (family === "rain" || family === "storm") {
      var base = Math.max(now.precip || 0, model.m15 || 0);
      rain = base < 0.3 ? 1 : base < 2 ? 2 : 3;
      if (family === "storm") {
        rain = Math.max(2, rain);
      }
    }
    if (family === "snow") {
      var s = now.snow || 0;
      snow = s < 1 ? 1 : s < 4 ? 2 : 3;
    }

    var riseMin = minutesOf(model.sun.rise);
    var setMin = minutesOf(model.sun.set);
    var nowMin = minutesOf(now.time.slice(11));
    var dusk = false;
    if (riseMin !== null && setMin !== null && nowMin !== null) {
      dusk = Math.abs(nowMin - riseMin) <= 40 || Math.abs(nowMin - setMin) <= 40;
    }

    return {
      family: family,
      codeText: info.t,
      icon: info.e,
      night: night,
      dusk: dusk && !night,
      rain: rain,
      snow: snow,
      stars: night && (family === "clear" || family === "partly") ? (family === "clear" ? 2 : 1) : 0,
      sun: !night && family !== "storm" && rain < 2 && snow < 2 ? (family === "clear" ? 2 : 1) : 0,
      moon: night && (family === "clear" || family === "partly" || family === "cloudy") ? 1 : 0,
      clouds: family === "clear" ? 1 : family === "partly" ? 1 : 2,
      fog: family === "fog" ? 1 : 0,
      rainbow: !night && rain === 1 && family !== "storm" ? 1 : 0,
      windy: (now.gust || 0) >= 45 ? 1 : 0,
      moonInfo: moonPhase(new Date()),
    };
  }

  function skyProviderOf(scene) {
    if (scene.night) {
      return "sky-night";
    }
    if (scene.family === "storm") {
      return "sky-storm";
    }
    if (scene.rain > 0) {
      return "sky-rain";
    }
    if (scene.snow > 0) {
      return "sky-snow";
    }
    if (scene.family === "cloudy" || scene.family === "fog") {
      return "sky-overcast";
    }
    return scene.dusk ? "sky-dusk" : "sky-day";
  }

  /// 日月位置：沿日弧（8%..92% 横向、竖向抛物线）。
  function arcPos(frac) {
    var f = Math.max(0, Math.min(1, frac));
    return { x: 8 + 84 * f, y: 26 - 18 * Math.sin(Math.PI * f) };
  }

  function applyScene(self) {
    var el = self.el;
    if (!el) {
      return;
    }
    var scene = self.scene;
    if (!scene) {
      el.setAttribute("data-scene", "cloudy");
      el.setAttribute("data-stars", "0");
      el.setAttribute("data-sun", "0");
      el.setAttribute("data-moon", "0");
      el.setAttribute("data-clouds", "1");
      el.setAttribute("data-rain", "0");
      el.setAttribute("data-snow", "0");
      el.setAttribute("data-fog", "0");
      el.setAttribute("data-rainbow", "0");
      return;
    }

    el.setAttribute("data-scene", scene.family);
    el.setAttribute("data-stars", String(scene.stars));
    el.setAttribute("data-sun", String(scene.sun));
    el.setAttribute("data-moon", String(scene.moon));
    el.setAttribute("data-clouds", String(scene.clouds));
    el.setAttribute("data-rain", String(scene.rain));
    el.setAttribute("data-snow", String(scene.snow));
    el.setAttribute("data-fog", String(scene.fog));
    el.setAttribute("data-rainbow", String(scene.rainbow));

    var key = [skyProviderOf(scene), scene.rain, scene.snow, scene.family, scene.night].join("|");
    if (key !== self.sceneKey) {
      self.sceneKey = key;
      applyPalette(self, scene);
    }

    // 日月位置随时间走（纯内联百分比，不触碰渐变）。
    var nowMin = minutesOf(String(self.activeNowTime || "").slice(11));
    var sun = q(self, ".wx-sun");
    var rays = q(self, ".wx-rays");
    var moon = q(self, ".wx-moon");
    if (scene.sun && nowMin !== null) {
      var model = activeEntry(self) && activeEntry(self).model;
      var riseMin = minutesOf(model && model.sun.rise);
      var setMin = minutesOf(model && model.sun.set);
      if (riseMin !== null && setMin !== null && setMin > riseMin) {
        var pos = arcPos((nowMin - riseMin) / (setMin - riseMin));
        sun.style.left = pos.x.toFixed(1) + "%";
        sun.style.top = pos.y.toFixed(1) + "%";
        rays.style.left = pos.x.toFixed(1) + "%";
        rays.style.top = pos.y.toFixed(1) + "%";
      }
    }
    if (scene.moon && nowMin !== null) {
      var model2 = activeEntry(self) && activeEntry(self).model;
      var setM = minutesOf(model2 && model2.sun.set);
      var riseM = minutesOf(model2 && model2.sun.rise);
      if (setM !== null && riseM !== null) {
        var nightLen = 1440 - setM + riseM;
        var into = nowMin >= setM ? nowMin - setM : nowMin + 1440 - setM;
        var mpos = arcPos(nightLen > 0 ? into / nightLen : 0.5);
        moon.style.left = mpos.x.toFixed(1) + "%";
        moon.style.top = mpos.y.toFixed(1) + "%";
      }
    }
  }

  /// 场景色（manifest theme.providers）写内联样式；透明度 = hex + 两位 alpha 后缀。
  function applyPalette(self, scene) {
    var ctx = self.ctx;

    var skyId = skyProviderOf(scene);
    var skyTop = themeColor(ctx, skyId, "accent", "var(--surface-tertiary)");
    var skyBottom = themeColor(ctx, skyId, "accentTo", skyTop);
    q(self, ".wx-sky").style.backgroundImage =
      "linear-gradient(180deg, " + skyTop + " 0%, " + skyBottom + " 100%)";

    // 星光。
    var starColor = themeColor(ctx, "moon", "accent", "var(--text-primary)");
    var starA = q(self, ".wx-stars-a");
    starA.style.backgroundImage = "radial-gradient(circle, " + withAlpha(starColor, "cc") + " 1px, transparent 2px)";
    starA.style.backgroundSize = "28px 28px";
    var starB = q(self, ".wx-stars-b");
    starB.style.backgroundImage = "radial-gradient(circle, " + withAlpha(starColor, "77") + " 1px, transparent 2px)";
    starB.style.backgroundSize = "40px 40px";

    // 日 / 月。
    var sunColor = themeColor(ctx, "sun", "accent", "var(--text-primary)");
    var sunTo = themeColor(ctx, "sun", "accentTo", sunColor);
    var sunEl = q(self, ".wx-sun");
    sunEl.style.backgroundImage =
      "radial-gradient(circle, " + withAlpha(sunColor, "ee") + " 0%, " + withAlpha(sunTo, "99") + " 22%, " +
      withAlpha(sunTo, "44") + " 44%, transparent 68%)";

    var rayStops = [];
    for (var r = 0; r < 8; r++) {
      rayStops.push(
        withAlpha(sunColor, "22") + " " + r * 45 + "deg " + (r * 45 + 7) + "deg, transparent " + (r * 45 + 7) + "deg " + (r + 1) * 45 + "deg");
    }
    q(self, ".wx-rays").style.backgroundImage = "conic-gradient(" + rayStops.join(", ") + ")";

    var moonColor = themeColor(ctx, "moon", "accent", "var(--text-primary)");
    var moonTo = themeColor(ctx, "moon", "accentTo", moonColor);
    var shadowColor = themeColor(ctx, "sky-night", "accent", "var(--surface-tertiary)");
    var info = scene.moonInfo;
    var shadowX = 50 + (1 - info.illum) * 100 * (info.waxing ? -1 : 1);
    q(self, ".wx-moon").style.backgroundImage = [
      "radial-gradient(circle at " + shadowX.toFixed(1) + "% 50%, " + shadowColor + " 0 44%, transparent 48%)",
      "radial-gradient(circle at 50% 50%, " + moonColor + " 0 42%, " + withAlpha(moonTo, "cc") + " 52%, transparent 62%)",
    ].join(", ");

    // 云（两块渐变自我重复成 tile，横向漂移无缝）。
    var stormy = scene.family === "storm";
    var cloudColor = stormy
      ? themeColor(ctx, "sky-storm", "accentTo", "var(--text-tertiary)")
      : themeColor(ctx, "cloud", "accent", "var(--text-tertiary)");
    var cloudTo = themeColor(ctx, "cloud", "accentTo", cloudColor);
    var cloudA = q(self, ".wx-clouds-a");
    cloudA.style.backgroundImage = [
      "radial-gradient(ellipse 62% 36% at 50% 30%, " + withAlpha(cloudColor, "c4") + ", transparent 72%)",
      "radial-gradient(ellipse 44% 26% at 26% 64%, " + withAlpha(cloudTo, "a8") + ", transparent 74%)",
    ].join(", ");
    cloudA.style.backgroundSize = "50% 100%";
    cloudA.style.backgroundRepeat = "repeat-x";
    var cloudB = q(self, ".wx-clouds-b");
    cloudB.style.backgroundImage = [
      "radial-gradient(ellipse 52% 30% at 50% 58%, " + withAlpha(cloudTo, "88") + ", transparent 72%)",
      "radial-gradient(ellipse 36% 22% at 78% 26%, " + withAlpha(cloudColor, "77") + ", transparent 74%)",
    ].join(", ");
    cloudB.style.backgroundSize = "50% 100%";
    cloudB.style.backgroundRepeat = "repeat-x";

    // 雨丝：斜度随风（风向 = 风吹来的方向）；条纹垂直于渐变方向 → 垂直雨丝用 ~96deg 而不是 180deg。
    // 周期与 CSS keyframes 严格一致（48 / 32 / 56）。
    var rainColor = themeColor(ctx, "rain", "accent", "var(--text-primary)");
    var gust = (activeEntry(self) && activeEntry(self).model && activeEntry(self).model.now.gust) || 0;
    var slant = Math.min(14, Math.round(gust / 5));
    var angle = 96 + slant;
    rainLayer(q(self, ".wx-rain-a"), angle, 48, 8, 2, rainColor, "44");
    rainLayer(q(self, ".wx-rain-b"), angle - 5, 32, 6, 2, rainColor, "36");
    rainLayer(q(self, ".wx-rain-c"), angle + 4, 56, 12, 3, rainColor, "2a");

    // 雪花（tile 周期 28 / 48，与 keyframes 的 56 / 48 对齐；粒径小、透明度低，
    // 文字区由 scrim 压暗顺带把雪淡出，不遮读数）。
    var snowColor = themeColor(ctx, "snow", "accent", "var(--text-primary)");
    snowLayer(q(self, ".wx-snow-a"), 28, 2, snowColor, "99");
    snowLayer(q(self, ".wx-snow-b"), 48, 2, snowColor, "77");

    // 雾带。
    var fogColor = themeColor(ctx, "fog", "accent", "var(--text-tertiary)");
    var fogTo = themeColor(ctx, "fog", "accentTo", fogColor);
    var fogEl = q(self, ".wx-fog");
    fogEl.style.backgroundImage = [
      "radial-gradient(ellipse 58% 28% at 50% 42%, " + withAlpha(fogColor, "4a") + ", transparent 76%)",
      "radial-gradient(ellipse 48% 24% at 30% 70%, " + withAlpha(fogTo, "3c") + ", transparent 78%)",
    ].join(", ");
    fogEl.style.backgroundSize = "50% 100%";
    fogEl.style.backgroundRepeat = "repeat-x";

    // 闪电（闪光层 + 雷光轮廓）。
    var boltColor = themeColor(ctx, "bolt", "accent", "var(--text-primary)");
    var boltTo = themeColor(ctx, "bolt", "accentTo", boltColor);
    q(self, ".wx-lightning").style.backgroundImage =
      "radial-gradient(ellipse at 50% 10%, " + withAlpha(boltColor, "99") + " 0%, " + withAlpha(boltTo, "55") + " 46%, transparent 78%)";
    q(self, ".wx-bolt").style.backgroundImage = "linear-gradient(180deg, " + boltColor + ", " + boltTo + ")";

    // 彩虹：色相从日光色板派生（运行时计算，无颜色字面量）。
    var arcs = self.el.querySelectorAll(".wx-rainbow i");
    var offsets = [0, 36, 82, 150, 198, 242];
    for (var a = 0; a < arcs.length && a < offsets.length; a++) {
      var c = hueRotate(sunColor, offsets[a]);
      arcs[a].style.borderTopColor = c;
      arcs[a].style.borderLeftColor = c;
      arcs[a].style.borderRightColor = c;
    }
  }

  function rainLayer(el, angle, period, gap, width, color, alpha) {
    el.style.backgroundImage =
      "repeating-linear-gradient(" + angle + "deg, transparent 0 " + gap + "px, " +
      withAlpha(color, alpha) + " " + gap + "px " + (gap + width) + "px, transparent " +
      (gap + width) + "px " + period + "px)";
  }

  function snowLayer(el, tile, dot, color, alpha) {
    function blob(x, y) {
      return "radial-gradient(circle at " + x + "% " + y + "%, " + withAlpha(color, alpha) + " " + dot + "px, transparent " + (dot + 1) + "px)";
    }
    el.style.backgroundImage = [blob(22, 32), blob(68, 64), blob(46, 88)].join(", ");
    el.style.backgroundSize = tile + "px " + tile + "px";
  }

  function q(self, selector) {
    return self.el.querySelector(selector);
  }

  /* ---- 渲染 -------------------------------------------------------------- */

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
    renderPlaces(self);
    if (!entry || !entry.model) {
      renderEmpty(self, entry);
      self.scene = null;
      applyScene(self);
      return;
    }
    self.activeNowTime = entry.model.now.time;
    self.scene = sceneOf(entry.model);
    renderNow(self, entry);
    renderHours(self, entry);
    renderDays(self, entry);
    renderDetails(self, entry);
    renderFoot(self, entry);
    applyScene(self);
  }

  function renderEmpty(self, entry) {
    q(self, ".wx-hours").innerHTML = "";
    q(self, ".wx-days").innerHTML = "";
    q(self, ".wx-details").innerHTML = "";
    q(self, ".wx-foot").innerHTML = "";
    var msg = entry && entry.error ? "暂时拿不到天气（检查网络）" : "加载中…";
    q(self, ".wx-now").innerHTML = '<div class="wx-empty">' + escapeHtml(msg) + "</div>";
  }

  function renderPlaces(self) {
    var container = q(self, ".wx-places");
    if (self.entries.length <= 1) {
      container.innerHTML = "";
      return;
    }
    var unit = unitOf(self.ctx);
    var html = [];
    for (var i = 0; i < self.entries.length; i++) {
      var entry = self.entries[i];
      var label = (entry.place && entry.place.label) || entry.query;
      var temp = entry.model ? fmtTemp(entry.model.now.temp, unit) + "°" : "--°";
      html.push(
        '<button class="wx-place" type="button" role="tab" data-key="' + escapeHtml(entry.key) + '"' +
        ' aria-selected="' + (entry.key === self.active ? "true" : "false") + '"' +
        ' title="切换到 ' + escapeHtml(label) + '">' +
        '<span class="wx-place-name">' + escapeHtml(label) + "</span>" +
        '<span class="wx-place-temp">' + escapeHtml(temp) + "</span></button>");
    }
    container.innerHTML = html.join("");
  }

  /// 天气字形（自绘 SVG 线性图标，单色 currentColor）：emoji 是廉价感的头号来源，不再用。
  var GLYPHS = {
    sun: '<circle cx="12" cy="12" r="4.2"/><path d="M12 2.6v2.2M12 19.2v2.2M2.6 12h2.2M19.2 12h2.2M5.4 5.4l1.6 1.6M17 17l1.6 1.6M18.6 5.4L17 7M7 17l-1.6 1.6"/>',
    moon: '<path d="M20 14.7A8.5 8.5 0 0 1 9.3 4 8.5 8.5 0 1 0 20 14.7z"/>',
    cloud: '<path d="M7.2 18.6h9.6a3.9 3.9 0 0 0 .5-7.8 5.9 5.9 0 0 0-11.2 1.5 3.4 3.4 0 0 0 1.1 6.3z"/>',
    suncloud: '<circle cx="8.8" cy="7.4" r="3"/><path d="M8.8 2.2v1.4M8.8 11.2v1.4M3.6 7.4h1.4M12.6 7.4h1.4"/><path d="M8.4 19.6h8a3.6 3.6 0 0 0 .4-7.1 5.5 5.5 0 0 0-10.2 1.3 3.2 3.2 0 0 0 1.8 5.8z"/>',
    rain: '<path d="M7.2 15.2h9.6a3.9 3.9 0 0 0 .5-7.8 5.9 5.9 0 0 0-11.2 1.5 3.4 3.4 0 0 0 1.1 6.3z"/><path d="M8.7 18.2l-1.1 2.6M12.6 18.2l-1.1 2.6M16.5 18.2l-1.1 2.6"/>',
    snow: '<path d="M7.2 15.2h9.6a3.9 3.9 0 0 0 .5-7.8 5.9 5.9 0 0 0-11.2 1.5 3.4 3.4 0 0 0 1.1 6.3z"/><circle cx="8.7" cy="19.3" r="0.9"/><circle cx="12.6" cy="20.7" r="0.9"/><circle cx="16.5" cy="19.3" r="0.9"/>',
    storm: '<path d="M7.2 15.2h9.6a3.9 3.9 0 0 0 .5-7.8 5.9 5.9 0 0 0-11.2 1.5 3.4 3.4 0 0 0 1.1 6.3z"/><path d="M13.2 17.4l-2.7 3.9h3.1l-2.1 3.2"/>',
    fog: '<path d="M4.6 9.2c2-1.2 4 .9 6 0s4-1.1 6 0M5.6 13c2-1.2 4 .9 6 0s4-1.1 6 0M4.6 16.8c2-1.2 4 .9 6 0s4-1.1 6 0"/>',
  };

  function glyph(name) {
    return '<span class="wx-glyph" aria-hidden="true"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" ' +
      'stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round">' + (GLYPHS[name] || GLYPHS.cloud) + "</svg></span>";
  }

  function glyphFor(code, isDay) {
    if (code === 0) {
      return isDay ? "sun" : "moon";
    }
    if (code === 1 || code === 2) {
      return isDay ? "suncloud" : "cloud";
    }
    if (code === 3) {
      return "cloud";
    }
    if (code === 45 || code === 48) {
      return "fog";
    }
    if ((code >= 71 && code <= 77) || code === 85 || code === 86) {
      return "snow";
    }
    if (code >= 95) {
      return "storm";
    }
    return "rain";
  }

  /// 温度曲线的平滑路径（中点二次贝塞尔）：数据变成形状，一眼感受到冷暖起伏。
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

  function renderNow(self, entry) {
    var model = entry.model;
    var unit = unitOf(self.ctx);
    var info = CODES[model.now.code] || { t: "未知" };
    var day = model.days.length ? model.days[0] : null;

    var hilo = day
      ? '<div class="wx-now-hilo"><span class="wx-hilo-label">高</span> <b>' + escapeHtml(fmtTemp(day.tmax, unit)) +
        '\u00b0</b><span class="wx-hilo-gap"></span><span class="wx-hilo-label">低</span> <b>' + escapeHtml(fmtTemp(day.tmin, unit)) + '\u00b0</b></div>'
      : "";

    q(self, ".wx-now").innerHTML = [
      '<div class="wx-now-main">',
      '  <div class="wx-now-temp"><span>' + escapeHtml(fmtTemp(model.now.temp, unit)) + '</span><span class="wx-now-unit">\u00b0' + unit + "</span></div>",
      '  <div class="wx-now-desc">' + escapeHtml(info.t) + " \u00b7 \u4f53\u611f " + escapeHtml(fmtTemp(model.now.feels, unit)) + "\u00b0</div>",
      "</div>",
      hilo,
    ].join("");
    q(self, ".wx-now").setAttribute(
      "aria-label",
      "\u5f53\u524d\u5929\u6c14\uff1a" + info.t + " " + fmtTemp(model.now.temp, unit) + " \u5ea6\uff0c\u4f53\u611f " + fmtTemp(model.now.feels, unit) + " \u5ea6" +
      (day ? "\uff0c\u6700\u9ad8 " + fmtTemp(day.tmax, unit) + " \u6700\u4f4e " + fmtTemp(day.tmin, unit) : ""));
  }

  /// 24 \u5c0f\u65f6 = \u6e29\u5ea6\u66f2\u7ebf + \u964d\u6c34\u67f1 + \u300c\u73b0\u5728\u300d\u6807\u8bb0\u3002
  function renderHours(self, entry) {
    var model = entry.model;
    var unit = unitOf(self.ctx);
    var hours = model.hours;
    if (!hours.length) {
      q(self, ".wx-hours").innerHTML = "";
      return;
    }

    var lo = Infinity;
    var hi = -Infinity;
    hours.forEach(function (h) {
      var t = toUnit(h.temp, unit);
      if (t === null) {
        return;
      }
      lo = Math.min(lo, t);
      hi = Math.max(hi, t);
    });
    if (!isFinite(lo) || !isFinite(hi) || hi - lo < 1) {
      hi = lo + 1;
    }

    var n = hours.length;
    var span = Math.max(1, n - 1);
    var pts = [];
    for (var i = 0; i < n; i++) {
      var t = toUnit(hours[i].temp, unit);
      var y = t === null ? 46 : 78 - ((t - lo) / (hi - lo)) * 64;
      pts.push([Math.round(((i * 230) / span + 5) * 10) / 10, Math.round(y * 10) / 10]);
    }
    var line = smoothPath(pts);
    var area = line + " L" + pts[n - 1][0] + ",100 L" + pts[0][0] + ",100 Z";

    var rainColor = themeColor(self.ctx, "rain", "accentTo", "var(--accent-foreground)");
    var bars = [];
    for (var k = 0; k < n; k++) {
      var pop = hours[k].pop === null ? 0 : Math.max(0, Math.min(100, hours[k].pop));
      if (pop < 10) {
        continue;
      }
      var barH = Math.max(3, (pop / 100) * 34);
      bars.push('<rect x="' + ((k * 230) / span).toFixed(1) + '" y="' + (98 - barH).toFixed(1) +
        '" width="5" height="' + barH.toFixed(1) + '" rx="2" fill="' + rainColor + '"/>');
    }

    var ticks = [];
    for (var j = 0; j < n; j += 3) {
      var left = (((j * 230) / span + 5) / 240) * 100;
      ticks.push(
        '<span class="wx-tick t' + ticks.length + (j === 0 ? " is-now" : "") + '" style="left:' + left.toFixed(1) + '%">' +
        escapeHtml(j === 0 ? "\u73b0\u5728" : hours[j].label) + "<i>" + escapeHtml(fmtTemp(hours[j].temp, unit)) + "\u00b0</i></span>");
    }

    q(self, ".wx-hours").innerHTML = [
      '<div class="wx-chart" aria-hidden="true">',
      '  <svg class="wx-chart-svg" viewBox="0 0 240 100" preserveAspectRatio="none">',
      '    <defs><linearGradient id="wx-area-fade" x1="0" y1="0" x2="0" y2="1">',
      '      <stop class="wx-area-stop" offset="0"/>',
      '      <stop class="wx-area-stop-end" offset="1"/>',
      "    </linearGradient></defs>",
      '    <path class="wx-chart-area" d="' + area + '"/>',
      '    <path class="wx-chart-line" d="' + line + '" vector-effect="non-scaling-stroke"/>',
      bars.join(""),
      "  </svg>",
      '  <div class="wx-now-dot" style="left:' + ((pts[0][0] / 240) * 100).toFixed(1) + "%;top:" + pts[0][1] + '%"></div>',
      "</div>",
      '<div class="wx-chart-axis">' + ticks.join("") + "</div>",
    ].join("");

    q(self, ".wx-hours").setAttribute("aria-label", "24 \u5c0f\u65f6\u9884\u62a5\uff1a" +
      hours.slice(0, 6).map(function (h) {
        return h.label + " " + fmtTemp(h.temp, unit) + " \u5ea6";
      }).join("\uff0c") + "\uff0c\u540e\u7eed\u7701\u7565");
  }

  function renderDays(self, entry) {
    var model = entry.model;
    var unit = unitOf(self.ctx);
    var warm = themeColor(self.ctx, "temp-warm", "accent", themeColor(self.ctx, "sun", "accent", "var(--text-primary)"));
    var cool = themeColor(self.ctx, "temp-cool", "accent", themeColor(self.ctx, "rain", "accentTo", "var(--text-secondary)"));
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
      hi = lo + 1;
    }

    var html = [];
    for (var i = 0; i < model.days.length; i++) {
      var d = model.days[i];
      var low = toUnit(d.tmin, unit);
      var high = toUnit(d.tmax, unit);
      var left = low === null ? 0 : ((low - lo) / (hi - lo)) * 100;
      var width = low === null || high === null ? 40 : Math.max(6, ((high - low) / (hi - lo)) * 100);
      var nowT = i === 0 ? toUnit(model.now.temp, unit) : null;
      var dot = nowT === null
        ? ""
        : '<b class="wx-day-now" style="left:' + (((nowT - lo) / (hi - lo)) * 100).toFixed(1) + '%"></b>';
      html.push(
        '<div class="wx-day">' +
        '<div class="wx-day-name">' + escapeHtml(i === 0 ? "\u4eca\u5929" : weekDayOf(d.date)) + "</div>" +
        glyph(glyphFor(d.code, true)) +
        '<div class="wx-day-min">' + escapeHtml(fmtTemp(d.tmin, unit)) + "\u00b0</div>" +
        '<div class="wx-day-bar"><i style="left:' + left.toFixed(1) + "%;width:" + width.toFixed(1) +
        "%;background:linear-gradient(90deg, " + cool + ", " + warm + ')"></i>' + dot + "</div>" +
        '<div class="wx-day-max">' + escapeHtml(fmtTemp(d.tmax, unit)) + "\u00b0</div>" +
        '<div class="wx-day-pop">' + (d.pop === null || d.pop < 20 ? "" : Math.round(d.pop) + "%") + "</div>" +
        "</div>");
    }
    q(self, ".wx-days").innerHTML = html.join("");
    q(self, ".wx-days").setAttribute("aria-label", "7 \u5929\u9884\u62a5");
  }

  /// \u8be6\u60c5 = \u65e0\u76d2\u74f7\u7816\uff08\u6807\u7b7e + \u6570\u503c\u7684\u6392\u7248\u5bf9\u9f50\uff0c\u4e0d\u9760\u7070\u5e95 chip\uff09\u3002
  function renderDetails(self, entry) {
    var model = entry.model;
    var air = entry.air;
    var unit = unitOf(self.ctx);
    var vis = model.hours.length ? model.hours[0].vis : null;
    var visText = vis === null ? "\u2014" : vis >= 10000 ? "10km+" : (vis / 1000).toFixed(1) + "km";
    var dew = model.hours.length ? model.hours[0].dew : null;
    var uv = model.days.length ? model.days[0].uv : null;
    var info = moonPhase(new Date());
    var wind = compass(model.now.dir);
    var level = windLevel(model.now.wind);

    function tile(label, value) {
      return '<div class="wx-tile"><div class="wx-tile-label">' + escapeHtml(label) + '</div><div class="wx-tile-value">' + value + "</div></div>";
    }

    var ARROWS = ["\u2191", "\u2197", "\u2192", "\u2198", "\u2193", "\u2199", "\u2190", "\u2196"];
    var toDir = model.now.dir === null ? 0 : (Math.round(model.now.dir / 45) + 4) % 8;
    var windValue = escapeHtml(dash(level === null ? null : level + " \u7ea7")) +
      " " + ARROWS[toDir] + " " + escapeHtml(wind.name);

    var html = [];
    html.push(tile("AQI", escapeHtml(air && air.aqi !== null ? Math.round(air.aqi) + " " + aqiWord(air.aqi) : "\u2014")));
    html.push(tile("湿度", escapeHtml(dash(round(model.now.hum) === null ? null : round(model.now.hum) + "%"))));
    html.push(tile("风", windValue));
    html.push(tile("能见度", escapeHtml(visText)));
    html.push(tile("UV", escapeHtml(uv === null ? "\u2014" : Math.round(uv) + " " + uvWord(uv))));
    html.push(tile("PM2.5", escapeHtml(air && air.pm25 !== null ? String(Math.round(air.pm25)) : "\u2014") + '<span class="wx-tile-unit">\u03bcg/m\u00b3</span>'));
    html.push(tile("阵风", escapeHtml(dash(round(model.now.gust) === null ? null : round(model.now.gust) + "km/h"))));
    html.push(tile("气压", escapeHtml(dash(round(model.now.pressure) === null ? null : round(model.now.pressure) + "hPa"))));
    html.push(tile("露点", escapeHtml(dash(round(dew) === null ? null : round(dew) + "\u00b0"))));
    html.push(tile("日出", escapeHtml(fmtClock(model.sun.rise))));
    html.push(tile("日落", escapeHtml(fmtClock(model.sun.set))));
    html.push(tile("月相", escapeHtml(info.name) + '<span class="wx-tile-unit">' + Math.round(info.illum * 100) + "%</span>"));
    q(self, ".wx-details").innerHTML = html.join("");
  }

  function renderFoot(self, entry) {
    var now = Date.now();
    var stale = entry.stale ? "缓存 · " : "";
    q(self, ".wx-foot").innerHTML = [
      "<span>" + escapeHtml(stale + relTime(entry.at, now)) + "</span>",
      '<span class="wx-mute wx-hide-tight">数据 open-meteo</span>',
    ].join("");
  }

  /* ---- 数据调度 ---------------------------------------------------------- */

  function parseLocations(settings) {
    var raw = String((settings || {}).locations || "");
    var parts = raw.split(/[,，、;；\n]/);
    var out = [];
    var seen = {};
    for (var i = 0; i < parts.length; i++) {
      var item = parts[i].trim();
      if (!item) {
        continue;
      }
      var isAuto = AUTO_ALIASES.indexOf(item.toLowerCase()) >= 0 || AUTO_ALIASES.indexOf(item) >= 0;
      var key = isAuto ? AUTO_KEY : item;
      if (seen[key]) {
        continue;
      }
      seen[key] = true;
      out.push({ key: key, query: isAuto ? "自动定位" : item, auto: isAuto });
      if (out.length >= 8) {
        break;
      }
    }
    if (!out.length) {
      out.push({ key: AUTO_KEY, query: "自动定位", auto: true });
    }
    return out;
  }

  function resolvePlace(self, spec, cachedPlace) {
    if (spec.auto) {
      return locateAuto(self.ctx).then(function (place) {
        return { key: spec.key, query: spec.query, label: place.label, lat: place.lat, lon: place.lon };
      }).catch(function (err) {
        if (cachedPlace) {
          return cachedPlace;
        }
        throw err;
      });
    }
    return geocode(self.ctx, spec.query).then(function (place) {
      return { key: spec.key, query: spec.query, label: place.label, lat: place.lat, lon: place.lon };
    });
  }

  /// 拉一个地点的天气 + 空气（空气失败不连坐）。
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

  /// 设置里的地点列表变化 → 重建条目（保留同 key 的缓存），再逐个拉数据。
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
        return self.ctx.storage.get(ACTIVE_KEY).catch(function () {
          return null;
        }).then(function (active) {
          self.cache = map && typeof map === "object" ? map : {};
          if (typeof active === "string" && active) {
            self.active = active;
          }
        });
      });
  }

  /// 缓存 = 每个地点的上次结果（上限 8，单值 16KB 内的紧凑模型）。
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

  /* ---- 外观 / 尺寸 / 闪电 ------------------------------------------------ */

  function syncAppearance(self) {
    var a = self.ctx.appearance || {};
    self.el.classList.toggle("static", !!a.reducedMotion || !animationsOn(self.ctx));
    self.el.classList.toggle("saver", a.performanceTier === "saver");
    self.el.classList.toggle("hc", !!a.highContrast);
  }

  /* 尺寸自适应 = 变体阶梯（0=完整 → 1=h-md → 2=h-sm → 3=h-xs，隐藏规则在 CSS）。
     只选「塞得进当前高度」的最大变体：
     - 挤压超出预算才降档（预算 = max(24px, 高度×22%)；小挤压靠渐隐收边不丢内容）；
     - 富余超 PROMOTE_SLACK 才升档（迟滞，防边界上反复抖）。
     阶梯跟着**实际栈高**走（宽度变化会改栈高），不写死高度阈值 ——
     旧实现的固定阈值（560/420/220）比各变体的自然高度高一截，内容提前降级、
     剩下的内容只占上方，卡片下方出现大片空白（2026-12-17 拖拽目检）。 */
  var VARIANT_MAX = 3;
  var SQUEEZE_BUDGET = 24;
  var SQUEEZE_RATIO = 0.28;
  var PROMOTE_SLACK = 48;

  function setVariant(self, level) {
    self.el.classList.toggle("h-md", level >= 1);
    self.el.classList.toggle("h-sm", level >= 2);
    self.el.classList.toggle("h-xs", level >= 3);
  }

  /// 变体栈高：临时脱钩 flex 拉伸（flex: 0 0 auto + height: auto）同步量一次再恢复。
  /// 只设 height:auto 不够 —— 父链是 flex 列布局，拉伸会压过 inline height，
  /// 量到的是「被压扁的高」（降级阶梯会永不降档）。
  function stackHeight(el) {
    var prevFlex = el.style.flex;
    var prevHeight = el.style.height;
    el.style.flex = "0 0 auto";
    el.style.height = "auto";
    var h = el.scrollHeight;
    el.style.flex = prevFlex;
    el.style.height = prevHeight;
    return Math.ceil(h);
  }

  /// 被裁掉的段尾挂 .clipped（CSS 渐隐收边）。
  function syncClipped(self) {
    [".wx-hours", ".wx-days", ".wx-details"].forEach(function (sel) {
      var node = self.el.querySelector(sel);
      if (!node) return;
      node.classList.toggle("clipped", node.scrollHeight > node.clientHeight + 1);
    });
  }

  function syncSize(self) {
    var el = self.el;
    if (!el) return;
    var size = self.ctx.size || {};
    var bodyH = size.h || 0;
    if (bodyH <= 0) return;
    var level = self.variantLevel == null ? 0 : self.variantLevel;
    var budget = Math.max(SQUEEZE_BUDGET, Math.round(bodyH * SQUEEZE_RATIO));
    if (stackHeight(el) > bodyH + budget) {
      while (level < VARIANT_MAX && stackHeight(el) > bodyH + budget) {
        level++;
        setVariant(self, level);
      }
    } else {
      while (level > 0) {
        setVariant(self, level - 1);
        if (stackHeight(el) + PROMOTE_SLACK <= bodyH) {
          level--;
        } else {
          setVariant(self, level);
          break;
        }
      }
    }
    self.variantLevel = level;
    syncClipped(self);
  }

  /// 雷暴的随机闪电节奏：托管定时器按概率触发一次性 class（dispose 清理）。
  function lightningTick(self) {
    if (!self.el || self.el.classList.contains("static") || self.el.classList.contains("saver")) {
      return;
    }
    if (!self.scene || self.scene.family !== "storm") {
      return;
    }
    if (Math.random() > 0.045) {
      return;
    }
    if (self.flashTimer) {
      return;
    }
    self.el.classList.add("flashing");
    if (Math.random() < 0.35) {
      self.el.classList.add("bolting");
      var bolt = q(self, ".wx-bolt");
      if (bolt) {
        bolt.style.left = (10 + 55 * Math.random()).toFixed(1) + "%";
      }
    }
    self.flashTimer = setTimeout(function () {
      self.flashTimer = null;
      if (self.el) {
        self.el.classList.remove("flashing");
        self.el.classList.remove("bolting");
      }
    }, 760);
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

  /* ---- 生命周期 ---------------------------------------------------------- */

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.entries = [];
      this.active = AUTO_KEY;
      this.cache = {};
      this.scene = null;
      this.sceneKey = null;
      this.ticks = 0;
      this.flashTimer = null;
      this.activeNowTime = null;
      this.variantLevel = 0;

      ctx.root.innerHTML = [
        '<div class="weather">',
        '  <div class="wx-scene" aria-hidden="true">',
        '    <div class="wx-sky"></div>',
        '    <div class="wx-stars wx-stars-a"></div>',
        '    <div class="wx-stars wx-stars-b"></div>',
        '    <div class="wx-sun"></div>',
        '    <div class="wx-rays"></div>',
        '    <div class="wx-moon"></div>',
        '    <div class="wx-clouds wx-clouds-a"></div>',
        '    <div class="wx-clouds wx-clouds-b"></div>',
        '    <div class="wx-rain wx-rain-a"></div>',
        '    <div class="wx-rain wx-rain-b"></div>',
        '    <div class="wx-rain wx-rain-c"></div>',
        '    <div class="wx-snow wx-snow-a"></div>',
        '    <div class="wx-snow wx-snow-b"></div>',
        '    <div class="wx-fog"></div>',
        '    <div class="wx-lightning"></div>',
        '    <div class="wx-bolt"></div>',
        '    <div class="wx-rainbow"><i></i><i></i><i></i><i></i><i></i><i></i></div>',
        '    <div class="wx-scrim"></div>',
        "  </div>",
        '  <div class="wx-content">',
        '    <div class="wx-places" role="tablist" aria-label="地点"></div>',
        '    <div class="wx-now" role="status"></div>',
        '    <div class="wx-hours"></div>',
        '    <div class="wx-days"></div>',
        '    <div class="wx-details"></div>',
        '    <div class="wx-foot"></div>',
        "  </div>",
        "</div>",
      ].join("");
      this.el = ctx.root.querySelector(".weather");

      var self = this;
      this.onPlacesClick = function (event) {
        var target = event.target;
        var button = target && target.closest ? target.closest(".wx-place") : null;
        if (!button || !self.el || !self.el.contains(button)) {
          return;
        }
        var key = button.getAttribute("data-key");
        if (!key || key === self.active) {
          return;
        }
        self.active = key;
        writeCache(self);
        renderAll(self);
      };
      this.el.querySelector(".wx-places").addEventListener("click", this.onPlacesClick);
    },

    start: function () {
      var self = this;
      syncAppearance(this);
      syncSize(this);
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
      var previous = String((this.ctx.settings || {}).locations || "");
      this.ctx.settings = settings;
      syncAppearance(this);
      if (String((settings || {}).locations || "") !== previous) {
        reloadLocations(this).catch(function () {});
      } else {
        renderAll(this);
      }
    },

    onSizeChanged: function () {
      syncSize(this);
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
        var places = this.el.querySelector(".wx-places");
        if (places) {
          places.removeEventListener("click", this.onPlacesClick);
        }
      }
    },
  });
})();
