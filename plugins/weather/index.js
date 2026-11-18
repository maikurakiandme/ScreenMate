// 天气插件（内置）：走宿主数据桥 net.fetch（open-meteo 公开接口，无需密钥）。
// 注意：插件脚本要自包含——用 IIFE 包起来，避免顶层 let/const 与其他插件重名冲突。
(function () {
let timer = null;
let inFlight = false;

const CODES = {
  0: ["晴", "☀️"],
  1: ["大致晴朗", "🌤️"],
  2: ["局部多云", "⛅"],
  3: ["阴", "☁️"],
  45: ["有雾", "🌫️"],
  48: ["雾凇", "🌫️"],
  51: ["小毛毛雨", "🌦️"],
  53: ["毛毛雨", "🌦️"],
  55: ["大毛毛雨", "🌧️"],
  56: ["冻毛毛雨", "🌧️"],
  57: ["强冻毛毛雨", "🌧️"],
  61: ["小雨", "🌦️"],
  63: ["中雨", "🌧️"],
  65: ["大雨", "🌧️"],
  66: ["冻雨", "🌧️"],
  67: ["强冻雨", "🌧️"],
  71: ["小雪", "🌨️"],
  73: ["中雪", "🌨️"],
  75: ["大雪", "❄️"],
  77: ["米雪", "🌨️"],
  80: ["阵雨", "🌦️"],
  81: ["强阵雨", "🌧️"],
  82: ["暴雨", "⛈️"],
  85: ["阵雪", "🌨️"],
  86: ["强阵雪", "❄️"],
  95: ["雷阵雨", "⛈️"],
  96: ["雷暴伴冰雹", "⛈️"],
  99: ["强雷暴伴冰雹", "⛈️"],
};

function describe(code) {
  const hit = CODES[code];
  return hit ? hit : ["未知", "🌡️"];
}

function cityOf(ctx) {
  const settings = ctx.settings || {};
  const city = (settings.city || "北京").toString().trim();
  return city || "北京";
}

function cacheKey(city) {
  return "screenmate-weather:" + city;
}

function readCache(city) {
  try {
    const raw = window.localStorage.getItem(cacheKey(city));
    return raw ? JSON.parse(raw) : null;
  } catch (err) {
    return null;
  }
}

function writeCache(city, payload) {
  try {
    window.localStorage.setItem(cacheKey(city), JSON.stringify(payload));
  } catch (err) {
    // 缓存失败无所谓。
  }
}

function unitOf(ctx) {
  const settings = ctx.settings || {};
  return (settings.unit || "C").toString().toUpperCase() === "F" ? "F" : "C";
}

function show(el, html) {
  el.innerHTML = html;
}

async function fetchJson(ctx, url) {
  const response = await ctx.bridge.call("net.fetch", { url: url, method: "GET", timeoutMs: 12000 });
  if (!response || !response.ok) {
    throw new Error((response && response.error) || "请求失败");
  }

  try {
    return JSON.parse(response.body);
  } catch (err) {
    throw new Error("返回内容不是 JSON");
  }
}

async function update(ctx, el) {
  if (inFlight) {
    return;
  }

  inFlight = true;
  const city = cityOf(ctx);
  const unit = unitOf(ctx);

  try {
    const geo = await fetchJson(
      ctx,
      "https://geocoding-api.open-meteo.com/v1/search?count=1&language=zh&format=json&name=" + encodeURIComponent(city));

    const place = geo && geo.results && geo.results[0];
    if (!place) {
      show(el, [
        '<div class="wx-city">' + city + "</div>",
        '<div class="wx-main muted">没找到这个城市</div>',
      ].join(""));
      return;
    }

    const forecastUrl =
      "https://api.open-meteo.com/v1/forecast?timezone=auto&current=temperature_2m,weather_code&latitude="
      + place.latitude + "&longitude=" + place.longitude;

    const data = await fetchJson(ctx, forecastUrl);
    const current = (data && data.current) || {};
    let temp = typeof current.temperature_2m === "number" ? current.temperature_2m : null;
    if (temp !== null && unit === "F") {
      temp = temp * 9 / 5 + 32;
    }

    const info = describe(current.weather_code);
    const label = (place.name || city) + (place.admin1 && place.admin1 !== place.name ? " · " + place.admin1 : "");

    writeCache(city, {
      temp: temp === null ? null : Math.round(temp),
      unit: unit,
      text: info[0],
      icon: info[1],
      label: label,
      at: Date.now(),
    });

    show(el, [
      '<div class="wx-city">' + label + "</div>",
      '<div class="wx-main"><span class="wx-icon">' + info[1] + '</span><span class="wx-temp">'
        + (temp === null ? "--" : Math.round(temp)) + '<span class="wx-unit">°' + unit + "</span></span></div>",
      '<div class="wx-desc">' + info[0] + "</div>",
    ].join(""));
  } catch (err) {
    // 断网/接口不可达时：有缓存就显示上次结果，没有就显示占位（不空屏）。
    const cached = readCache(city);
    if (cached && cached.temp !== null && cached.temp !== undefined) {
      show(el, [
        '<div class="wx-city">' + (cached.label || city) + "</div>",
        '<div class="wx-main"><span class="wx-icon">' + (cached.icon || "🌡️") + '</span><span class="wx-temp">'
          + cached.temp + '<span class="wx-unit">°' + (cached.unit || unit) + "</span></span></div>",
        '<div class="wx-desc">' + (cached.text || "") + "（上次更新）</div>",
      ].join(""));
      return;
    }

    show(el, [
      '<div class="wx-city">' + city + "</div>",
      '<div class="wx-main muted">暂时拿不到天气</div>',
      '<div class="wx-desc">（检查网络或设置里的网络代理开关）</div>',
    ].join(""));
  } finally {
    inFlight = false;
  }
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = '<div class="weather"><div class="wx-main muted">加载中…</div></div>';
    this.el = ctx.root.querySelector(".weather");
  },

  start: function () {
    update(this.ctx, this.el);
    timer = setInterval(function () { update(this.ctx, this.el); }, 900000);
  },

  onSettingsChanged: function (settings) {
    this.ctx.settings = settings;
    update(this.ctx, this.el);
  },

  onVisibilityChanged: function (visible) {
    if (visible && !timer) {
      timer = setInterval(function () { update(this.ctx, this.el); }, 900000);
    } else if (!visible && timer) {
      clearInterval(timer);
      timer = null;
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
