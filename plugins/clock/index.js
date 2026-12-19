// 时钟插件（内置 v2.1）：机械翻页 + 极简大字两种样式。
//
// 设计：
// - 机械翻页（默认）：4 位翻页页片（HH:MM）+ 中缝铰链 + 秒窗 + 日期 / 星期；
//   分钟翻页只在数字变化时触发（transform/opacity 动画），首次渲染 / 设置变化 / 减少动效直接显示终值；
// - 极简大字：无机身 / 页片，超大数字 + 一行日期·星期·秒，字号随容器与高度自适应（比翻页版更大）。
//
// 样式用设置 style：flip（默认）/ minimal；两套 DOM 常驻、用根节点类名切换，翻页页片隐藏时不参与动画。
//
// 合规（docs/design/42）：
// - 颜色唯一来源 = manifest theme.providers + tokens.css；JS 源码里没有颜色字面量；
// - 定时器只用托管版 ctx.setInterval（回调 .bind(this) 双保险）；
// - 状态全部挂在注册对象实例上（重挂 = 全新实例）；
// - 12 小时制午夜显示 12，并在根节点 aria-label 里带上上午 / 下午。
(function () {
  "use strict";

  var WEEKDAYS = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];

  // provider id → 注入到根节点的 CSS 变量（值来自 manifest 的 theme.providers）。
  var THEME_VARS = {
    "case": "--ck-case",
    "case-edge": "--ck-case-edge",
    "flap-top": "--ck-flap-top",
    "flap-bottom": "--ck-flap-bottom",
    "hinge": "--ck-hinge",
    "ink": "--ck-ink",
    "ink-muted": "--ck-ink-muted",
    "accent": "--ck-accent",
    "on-accent": "--ck-on-accent",
  };

  // 翻页动画总时长（两段各 --duration-normal）之后收尾：不依赖 animationend，避免中断卡半页。
  var FLIP_SETTLE_MS = 450;
  // 定时器间隔：500ms 足够准点，又不会像 1s 定时器那样在分钟边界上最多迟一整秒。
  var TICK_MS = 500;

  function applyTheme(el, theme) {
    if (!el) return;
    var providers = (theme && theme.providers) || {};
    Object.keys(THEME_VARS).forEach(function (id) {
      var varName = THEME_VARS[id];
      var hit = providers[id];
      if (hit && typeof hit.accent === "string" && hit.accent) {
        el.style.setProperty(varName, hit.accent);
      } else if (el.style.removeProperty) {
        el.style.removeProperty(varName);
      }
    });
  }

  function boolSetting(value, fallback) {
    if (value === true || value === "true") return true;
    if (value === false || value === "false") return false;
    return fallback;
  }

  function pad2(value) {
    return value < 10 ? "0" + value : String(value);
  }

  /// 纯时间格式化：24h → 00..23；12h → 12, 01..11 + 上午 / 下午。
  function formatParts(now, format24h) {
    var hours = now.getHours();
    var ampm = "";
    if (!format24h) {
      ampm = hours < 12 ? "上午" : "下午";
      hours = hours % 12;
      if (hours === 0) hours = 12;
    }
    var hh = pad2(hours);
    var mm = pad2(now.getMinutes());
    var ss = pad2(now.getSeconds());
    return {
      digits: [hh.charAt(0), hh.charAt(1), mm.charAt(0), mm.charAt(1)],
      hh: hh,
      mm: mm,
      ampm: ampm,
      seconds: ss,
      date: now.getMonth() + 1 + "月" + now.getDate() + "日",
      week: WEEKDAYS[now.getDay()],
      full:
        now.getFullYear() + "年" + (now.getMonth() + 1) + "月" + now.getDate() + "日 " +
        WEEKDAYS[now.getDay()] + " " + (ampm ? ampm + " " : "") + hh + ":" + mm + ":" + ss,
    };
  }

  function setText(node, text) {
    if (node && node.textContent !== text) node.textContent = text;
  }

  /// 样式设置：缺省 / 未知值一律回落到机械翻页。
  function styleSetting(settings) {
    return settings && settings.style === "minimal" ? "minimal" : "flip";
  }

  function digitMarkup() {
    return [
      '<div class="ck-digit">',
      '<div class="ck-card">',
      '<div class="ck-half ck-top"><span class="ck-glyph"></span></div>',
      '<div class="ck-half ck-bottom"><span class="ck-glyph"></span></div>',
      '<span class="ck-seam" aria-hidden="true"></span>',
      '<div class="ck-flap ck-flap-top"><span class="ck-glyph"></span></div>',
      '<div class="ck-flap ck-flap-bottom"><span class="ck-glyph"></span></div>',
      "</div>",
      "</div>",
    ].join("");
  }

  function collectDigit(el) {
    return {
      el: el,
      topGlyph: el.querySelector(".ck-top .ck-glyph"),
      bottomGlyph: el.querySelector(".ck-bottom .ck-glyph"),
      flipTopGlyph: el.querySelector(".ck-flap-top .ck-glyph"),
      flipBottomGlyph: el.querySelector(".ck-flap-bottom .ck-glyph"),
      finishTimer: null,
    };
  }

  function clearFinish(d) {
    if (d && d.finishTimer) {
      clearTimeout(d.finishTimer);
      d.finishTimer = null;
    }
  }

  /// 直接写终值（无动画）：首次渲染 / 设置变化 / 减少动效 / 尺寸变化。
  function setDigitStatic(d, ch) {
    clearFinish(d);
    d.el.classList.remove("is-flip");
    setText(d.topGlyph, ch);
    setText(d.bottomGlyph, ch);
  }

  /// 翻页：静止层上半先换成新数字（被旧翻页盖住）、下半保持旧数字（被新翻页盖住）；
  /// 翻页结束后把静止层下半也换成新数字。收尾用一次性定时器 + 防重复。
  function startFlip(d, from, to) {
    clearFinish(d);
    d.el.classList.remove("is-flip");
    setText(d.topGlyph, to);
    setText(d.bottomGlyph, from);
    setText(d.flipTopGlyph, from);
    setText(d.flipBottomGlyph, to);

    // 强制重排：同一帧内移除再添加类名也能重新触发动画。
    void d.el.offsetWidth;
    d.el.classList.add("is-flip");

    d.finishTimer = setTimeout(function () {
      d.finishTimer = null;
      setText(d.topGlyph, to);
      setText(d.bottomGlyph, to);
      d.el.classList.remove("is-flip");
    }, FLIP_SETTLE_MS);
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.shown = ["", "", "", ""];
      this.lastKey = "";
      ctx.root.innerHTML = [
        '<div class="clock" role="timer" aria-live="off" aria-label="时钟">',
        '<div class="ck-plate">',
        '<div class="ck-display" aria-hidden="true">',
        '<div class="ck-pair">' + digitMarkup() + digitMarkup() + "</div>",
        '<div class="ck-colon"><span class="ck-dot"></span><span class="ck-dot"></span></div>',
        '<div class="ck-pair">' + digitMarkup() + digitMarkup() + "</div>",
        "</div>",
        '<div class="ck-side">',
        '<div class="ck-dateline">',
        '<span class="ck-date"></span>',
        '<span class="ck-week"></span>',
        "</div>",
        '<div class="ck-chips">',
        '<span class="ck-ampm ck-off"></span>',
        '<span class="ck-sec" aria-hidden="true"><span class="ck-sec-num">00</span><span class="ck-sec-unit">秒</span></span>',
        "</div>",
        "</div>",
        "</div>",
        '<div class="ck-minimal" aria-hidden="true">',
        '<div class="ck-min-time">',
        '<span class="ck-min-hh"></span>',
        '<span class="ck-min-colon">:</span>',
        '<span class="ck-min-mm"></span>',
        '<span class="ck-min-ampm ck-off"></span>',
        "</div>",
        '<div class="ck-min-meta">',
        '<span class="ck-min-date"></span>',
        '<span class="ck-min-week"></span>',
        '<span class="ck-min-sec"><span class="ck-min-sec-num">00</span><span class="ck-min-sec-unit">秒</span></span>',
        "</div>",
        "</div>",
        "</div>",
      ].join("");

      this.el = ctx.root.querySelector(".clock");
      var digitEls = ctx.root.querySelectorAll(".ck-digit");
      this.digits = [];
      for (var i = 0; i < digitEls.length; i++) {
        this.digits.push(collectDigit(digitEls[i]));
      }
      this.els = {
        date: ctx.root.querySelector(".ck-date"),
        week: ctx.root.querySelector(".ck-week"),
        ampm: ctx.root.querySelector(".ck-ampm"),
        secNum: ctx.root.querySelector(".ck-sec-num"),
        minHh: ctx.root.querySelector(".ck-min-hh"),
        minMm: ctx.root.querySelector(".ck-min-mm"),
        minDate: ctx.root.querySelector(".ck-min-date"),
        minWeek: ctx.root.querySelector(".ck-min-week"),
        minSecNum: ctx.root.querySelector(".ck-min-sec-num"),
        minAmpm: ctx.root.querySelector(".ck-min-ampm"),
      };
      this.el.classList.toggle("is-minimal", styleSetting(ctx.settings) === "minimal");
      this.animate = !(ctx.appearance && ctx.appearance.reducedMotion);
      this.syncAppearance(ctx.appearance);
      applyTheme(this.el, ctx.theme);
    },

    start: function () {
      applyTheme(this.el, this.ctx.theme);
      this.render(true);
      this.timer = this.ctx.setInterval(function () {
        this.render(false);
      }.bind(this), TICK_MS);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      this.render(true);
    },

    onAppearanceChanged: function (appearance) {
      this.syncAppearance(appearance);
      applyTheme(this.el, this.ctx.theme);
      this.render(false);
    },

    onSizeChanged: function (size) {
      var height = size && size.h ? size.h : 0;
      if (!this.el) return;
      this.el.classList.toggle("is-low", height > 0 && height < 140);
      this.el.classList.toggle("is-tight", height > 0 && height < 120);
      this.el.classList.toggle("is-short", height > 0 && height < 96);
    },

    onVisibilityChanged: function (visible) {
      if (visible) this.render(false);
    },

    syncAppearance: function (appearance) {
      var reduced = !!(appearance && appearance.reducedMotion);
      if (!reduced && typeof window !== "undefined" && window.matchMedia) {
        try {
          reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        } catch (err) {
          // 忽略：按未开启处理
        }
      }
      this.animate = !reduced;
      var highContrast = !!(appearance && appearance.highContrast);
      if (this.el) this.el.classList.toggle("is-hc", highContrast);
      if (reduced && this.digits) {
        // 减少动效：正在翻的页片直接落定。
        var shown = this.shown || [];
        for (var i = 0; i < this.digits.length; i++) {
          if (shown[i]) setDigitStatic(this.digits[i], shown[i]);
        }
      }
    },

    render: function (force) {
      if (!this.el) return;
      var settings = this.ctx.settings || {};
      var format24h = boolSetting(settings.format24h, true);
      var showSeconds = boolSetting(settings.showSeconds, true);
      var minimal = styleSetting(settings) === "minimal";
      var parts = formatParts(new Date(), format24h);

      this.el.classList.toggle("is-minimal", minimal);

      for (var i = 0; i < this.digits.length; i++) {
        var ch = parts.digits[i];
        var digit = this.digits[i];
        if (minimal) {
          // 极简样式下翻页页片不可见：同步状态并清掉在途动画，切回翻页时直接显示当前值。
          clearFinish(digit);
          digit.el.classList.remove("is-flip");
          this.shown[i] = ch;
        } else if (force) {
          setDigitStatic(digit, ch);
          this.shown[i] = ch;
        } else if (this.shown[i] !== ch) {
          var from = this.shown[i] || ch;
          if (this.animate) startFlip(digit, from, ch);
          else setDigitStatic(digit, ch);
          this.shown[i] = ch;
        }
      }

      setText(this.els.date, parts.date);
      setText(this.els.week, parts.week);
      setText(this.els.secNum, parts.seconds);
      if (this.els.ampm) {
        setText(this.els.ampm, parts.ampm);
        this.els.ampm.classList.toggle("ck-off", format24h);
      }
      setText(this.els.minHh, parts.hh);
      setText(this.els.minMm, parts.mm);
      setText(this.els.minDate, parts.date);
      setText(this.els.minWeek, parts.week);
      setText(this.els.minSecNum, parts.seconds);
      if (this.els.minAmpm) {
        setText(this.els.minAmpm, parts.ampm);
        this.els.minAmpm.classList.toggle("ck-off", format24h);
      }
      this.el.classList.toggle("ck-hide-sec", !showSeconds);
      if (this.el.setAttribute) this.el.setAttribute("aria-label", parts.full);
    },

    dispose: function () {
      if (this.timer) {
        this.ctx.clearInterval(this.timer);
        this.timer = null;
      }
      if (this.digits) {
        for (var i = 0; i < this.digits.length; i++) clearFinish(this.digits[i]);
      }
    },
  });
})();
