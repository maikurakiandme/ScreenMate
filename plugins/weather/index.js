// 天气插件（内置）：走宿主数据桥 net.fetch（open-meteo 公开接口，无需密钥）。
// 规范（docs/design/42）：缓存走 ctx.storage（不再用共享 localStorage）；设置/网络文本一律转义；
// 状态挂在实例上（重挂不沿用上一次的 inFlight）。
(function () {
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

  const CACHE_KEY = "weather.cache";
  const CACHE_LIMIT = 8;

  function escapeHtml(text) {
    return String(text == null ? "" : text)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function describe(code) {
    const hit = CODES[code];
    return hit ? hit : ["未知", "🌡️"];
  }

  function cityOf(ctx) {
    const settings = ctx.settings || {};
    const city = (settings.city || "北京").toString().trim();
    return city || "北京";
  }

  function unitOf(ctx) {
    const settings = ctx.settings || {};
    return (settings.unit || "C").toString().toUpperCase() === "F" ? "F" : "C";
  }

  async function readCache(ctx, city) {
    try {
      const map = await ctx.storage.get(CACHE_KEY);
      return map && typeof map === "object" && map[city] ? map[city] : null;
    } catch (err) {
      return null;
    }
  }

  async function writeCache(ctx, city, payload) {
    try {
      const previous = await ctx.storage.get(CACHE_KEY);
      const map = previous && typeof previous === "object" ? previous : {};
      map[city] = payload;
      const keys = Object.keys(map);
      if (keys.length > CACHE_LIMIT) {
        const oldest = keys.slice(0, keys.length - CACHE_LIMIT);
        oldest.forEach(function (key) {
          delete map[key];
        });
      }
      await ctx.storage.set(CACHE_KEY, map);
    } catch (err) {
      // 缓存失败无所谓：下次重新拉取。
    }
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

  function renderCached(el, cached) {
    show(el, [
      '<div class="wx-city">' + escapeHtml(cached.label) + "</div>",
      '<div class="wx-main"><span class="wx-icon">' + escapeHtml(cached.icon || "🌡️") + '</span><span class="wx-temp">'
        + escapeHtml(cached.temp) + '<span class="wx-unit">°' + escapeHtml(cached.unit) + "</span></span></div>",
      '<div class="wx-desc">' + escapeHtml(cached.text || "") + "（上次更新）</div>",
    ].join(""));
  }

  async function refresh(self) {
    if (self.inFlight) {
      return;
    }

    self.inFlight = true;
    const ctx = self.ctx;
    const el = self.el;
    const city = cityOf(ctx);
    const unit = unitOf(ctx);

    try {
      const geo = await fetchJson(
        ctx,
        "https://geocoding-api.open-meteo.com/v1/search?count=1&language=zh&format=json&name=" + encodeURIComponent(city));

      const place = geo && geo.results && geo.results[0];
      if (!place) {
        show(el, [
          '<div class="wx-city">' + escapeHtml(city) + "</div>",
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
      const rounded = temp === null ? null : Math.round(temp);

      await writeCache(ctx, city, {
        temp: rounded,
        unit: unit,
        text: info[0],
        icon: info[1],
        label: label,
        at: Date.now(),
      });

      show(el, [
        '<div class="wx-city">' + escapeHtml(label) + "</div>",
        '<div class="wx-main"><span class="wx-icon">' + info[1] + '</span><span class="wx-temp">'
          + (rounded === null ? "--" : rounded) + '<span class="wx-unit">°' + unit + "</span></span></div>",
        '<div class="wx-desc">' + escapeHtml(info[0]) + "</div>",
      ].join(""));
    } catch (err) {
      // 断网/接口不可达时：有缓存就显示上次结果，没有就显示占位（不空屏）。
      const cached = await readCache(ctx, city);
      if (cached && cached.temp !== null && cached.temp !== undefined) {
        renderCached(el, cached);
        return;
      }

      show(el, [
        '<div class="wx-city">' + escapeHtml(city) + "</div>",
        '<div class="wx-main muted">暂时拿不到天气</div>',
        '<div class="wx-desc">（检查网络或设置里的网络代理开关）</div>',
      ].join(""));
    } finally {
      self.inFlight = false;
    }
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.inFlight = false;
      ctx.root.innerHTML = '<div class="weather"><div class="wx-main muted">加载中…</div></div>';
      this.el = ctx.root.querySelector(".weather");
    },

    start: function () {
      refresh(this);
      this.timer = this.ctx.setInterval(function () {
        refresh(this);
      }.bind(this), 900000);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      refresh(this);
    },

    dispose: function () {
      if (this.timer) {
        this.ctx.clearInterval(this.timer);
        this.timer = null;
      }
    },
  });
})();
