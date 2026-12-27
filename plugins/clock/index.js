// 时间插件（内置 v3.0）：日期海报（默认）+ 机械翻页 + 极简大字。
//
// 2026-12-24：原「月历」插件并入本插件（docs/design/46 §六）——
// - 日期能力（农历 1901–2100 年表 / 公历与农历节日 / 清明 / 2025–2027 官方放假安排）迁到这里；
// - 新增 `poster` 样式（默认）：超大日号 + 时间 + 月份 / 年份 / 星期 + 农历 / 节日 + 年度进度细条；
// - `flip`（机械翻页）与 `minimal`（极简大字）保留原样；
// - 删除整月网格与 `weekStart` 设置。
//
// 合规（docs/design/40 / 42）：
// - 颜色唯一来源 = manifest theme.providers + tokens.css；JS 源码里没有颜色字面量；
// - 定时器只用托管版 ctx.setInterval（回调 .bind(this) 双保险）；
// - 状态全部挂在注册对象实例上（重挂 = 全新实例）；
// - 日期比较一律本地年月日（不用 toISOString()）；跨天才会重算今日信息。
(function () {
  "use strict";

  var WEEKDAYS = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];
  var CHECK_MS = 500;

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

  // ---- 日期数据（原月历插件，离线、无网络权限） ----

  var SOLAR_FESTIVALS = {
    "1-1": "元旦",
    "2-14": "情人节",
    "3-8": "妇女节",
    "3-12": "植树节",
    "4-1": "愚人节",
    "5-1": "劳动节",
    "5-4": "青年节",
    "6-1": "儿童节",
    "7-1": "建党节",
    "8-1": "建军节",
    "9-10": "教师节",
    "10-1": "国庆节",
    "10-31": "万圣节",
    "12-24": "平安夜",
    "12-25": "圣诞节",
  };

  var LUNAR_FESTIVALS = {
    "1-1": "春节",
    "1-15": "元宵节",
    "2-2": "龙抬头",
    "5-5": "端午节",
    "7-7": "七夕节",
    "7-15": "中元节",
    "8-15": "中秋节",
    "9-9": "重阳节",
    "12-8": "腊八节",
    "12-23": "小年",
  };

  // 官方年度放假安排（国务院办公厅通知；来源与日期见 docs/design/46）：
  // rest = 放假（含调休放假日）；work = 调休上班日。格式「月-日」，区间用 ~ 连接。
  var HOLIDAY_SCHEDULES = {
    2025: {
      rest: ["1-1", "1-28~2-4", "4-4~4-6", "5-1~5-5", "5-31~6-2", "10-1~10-8"],
      work: ["1-26", "2-8", "4-27", "9-28", "10-11"],
    },
    2026: {
      rest: ["1-1~1-3", "2-15~2-23", "4-4~4-6", "5-1~5-5", "6-19~6-21", "9-25~9-27", "10-1~10-7"],
      work: ["1-4", "2-14", "2-28", "5-9", "9-20", "10-10"],
    },
    2027: {
      rest: ["1-1~1-3", "2-5~2-13", "4-3~4-5", "5-1~5-5", "6-9", "9-15", "10-1~10-7"],
      work: ["1-31", "2-14", "5-8", "9-26", "10-9"],
    },
  };

  // 农历显示：初一显示月份（如「腊月」「闰六月」），其它显示农历日（「初五」「廿三」「三十」）。
  var LUNAR_MONTH_LABELS = ["", "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月"];
  var LUNAR_DAY_LABELS = [
    "",
    "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
    "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
    "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十",
  ];

  // 农历年表（1901–2100，共 200 年；由 .NET ChineseLunisolarCalendar 1901-02-19 起生成，
  // tools/gen-lunar-table.ps1 -Verify 逐项比对；年表实现与浏览器 ICU 无关）。
  // 每年一个 17 位码：低 4 位 = 闰月位置（0 = 无闰月，否则插在第 N 个常规月之后）；
  // bit4 = 闰月有 30 天；bit5..16 = 常规 1..12 月是否 30 天（1 = 30 天，0 = 29 天）。
  var LUNAR_FIRST_YEAR = 1901;
  var LUNAR_BASE_UTC = Date.UTC(1901, 1, 19);
  var LUNAR_YEAR_INFO = [
    0x0ea40, 0x1d4a0, 0x16545, 0x0c960, 0x15360, 0x154d4, 0x0ad40, 0x16b20, 0x17542, 0x0ea40,
    0x1b4a6, 0x164a0, 0x14960, 0x14975, 0x055a0, 0x0ad60, 0x0b6a2, 0x1b520, 0x1d257, 0x1d240,
    0x1a4a0, 0x1a5a5, 0x14ac0, 0x056c0, 0x15ab4, 0x0da80, 0x1d520, 0x1e942, 0x1d240, 0x0d4c6,
    0x0a560, 0x14ae0, 0x12ad5, 0x16b40, 0x0da80, 0x0ec33, 0x0e920, 0x16277, 0x15260, 0x0a560,
    0x0a376, 0x155a0, 0x0ad40, 0x1b4b4, 0x17480, 0x16920, 0x1a962, 0x152a0, 0x155a7, 0x0a6c0,
    0x155a0, 0x15955, 0x0b640, 0x1b4a0, 0x1d453, 0x1a940, 0x0b2a8, 0x152e0, 0x0aac0, 0x0aea6,
    0x15aa0, 0x0da40, 0x0eaa4, 0x1d4a0, 0x0c940, 0x0c9e3, 0x15360, 0x15b47, 0x0ad40, 0x16d20,
    0x17645, 0x16a40, 0x164a0, 0x16564, 0x14960, 0x15568, 0x055a0, 0x0ada0, 0x0b536, 0x1b520,
    0x1b240, 0x1d2a4, 0x1a4a0, 0x1c9aa, 0x14ac0, 0x056c0, 0x05ea6, 0x0daa0, 0x1d520, 0x1ea45,
    0x1d240, 0x1a4c0, 0x0a5c3, 0x14ae0, 0x15ac8, 0x06b40, 0x0daa0, 0x16d25, 0x0e920, 0x0d260,
    0x15364, 0x0a560, 0x14b60, 0x155c2, 0x0ad40, 0x1baa7, 0x17480, 0x16920, 0x1aa65, 0x152a0,
    0x0a5a0, 0x0aba4, 0x156a0, 0x17549, 0x0ba40, 0x1b4a0, 0x1d156, 0x1a940, 0x192a0, 0x153c4,
    0x0aac0, 0x156a0, 0x15b42, 0x0da40, 0x0eca6, 0x0e4a0, 0x0c960, 0x0cae5, 0x19560, 0x0ab40,
    0x0adc3, 0x16d20, 0x1ea4b, 0x16a40, 0x164a0, 0x1a176, 0x14960, 0x09560, 0x05765, 0x0b5a0,
    0x16d40, 0x1b542, 0x1b240, 0x1d4a7, 0x1a4a0, 0x14aa0, 0x149b5, 0x096c0, 0x0b6a0, 0x0da53,
    0x1d920, 0x1f248, 0x1d240, 0x1a4c0, 0x0a2d6, 0x14ae0, 0x09ac0, 0x06cb4, 0x0eaa0, 0x0e920,
    0x0e963, 0x0d260, 0x15567, 0x0a560, 0x14b60, 0x15745, 0x0ad40, 0x16ca0, 0x17544, 0x16940,
    0x1b2a8, 0x152a0, 0x0a5a0, 0x0ada6, 0x156a0, 0x0b540, 0x0baa4, 0x1b4a0, 0x1a940, 0x1c9a3,
    0x192c0, 0x199c7, 0x0aac0, 0x156a0, 0x15a55, 0x0da40, 0x1d4a0, 0x0e544, 0x0c960, 0x0d2e8,
    0x09560, 0x0ab60, 0x0aad6, 0x16d40, 0x0ea40, 0x172a4, 0x164a0, 0x15160, 0x149e2, 0x09560,
  ];

  var scheduleCache = {};
  var lunarCache = {};
  var lunarCacheSize = 0;
  var lunarYearStarts = null;

  function dayKey(date) {
    return date.getFullYear() + "-" + (date.getMonth() + 1) + "-" + date.getDate();
  }

  function addScheduleRange(target, year, range) {
    var parts = range.split("~");
    var startParts = parts[0].split("-");
    var endParts = (parts[1] || parts[0]).split("-");
    var cursor = new Date(year, Number(startParts[0]) - 1, Number(startParts[1]), 12, 0, 0);
    var end = new Date(year, Number(endParts[0]) - 1, Number(endParts[1]), 12, 0, 0);
    var guard = 0;
    while (cursor.getTime() <= end.getTime() && guard < 400) {
      target[dayKey(cursor)] = true;
      cursor.setDate(cursor.getDate() + 1);
      guard++;
    }
  }

  function yearSchedule(year) {
    if (Object.prototype.hasOwnProperty.call(scheduleCache, year)) return scheduleCache[year];
    var table = HOLIDAY_SCHEDULES[year];
    var map = { rest: {}, work: {} };
    if (table) {
      for (var i = 0; i < table.rest.length; i++) addScheduleRange(map.rest, year, table.rest[i]);
      for (var j = 0; j < table.work.length; j++) addScheduleRange(map.work, year, table.work[j]);
    }
    scheduleCache[year] = map;
    return map;
  }

  function lunarMonthLength(info, month) {
    return (info >> (4 + month)) & 1 ? 30 : 29;
  }

  function lunarLeapAfter(info) {
    return info & 0x0f;
  }

  function lunarLeapLength(info) {
    return (info & 0x10) ? 30 : 29;
  }

  function lunarYearDays(info) {
    var total = 0;
    for (var m = 1; m <= 12; m++) total += lunarMonthLength(info, m);
    if (lunarLeapAfter(info)) total += lunarLeapLength(info);
    return total;
  }

  function ensureLunarYearStarts() {
    if (lunarYearStarts) return;
    lunarYearStarts = new Array(LUNAR_YEAR_INFO.length + 1);
    var cursor = Math.floor(LUNAR_BASE_UTC / 86400000);
    for (var i = 0; i < LUNAR_YEAR_INFO.length; i++) {
      lunarYearStarts[i] = cursor;
      cursor += lunarYearDays(LUNAR_YEAR_INFO[i]);
    }
    lunarYearStarts[LUNAR_YEAR_INFO.length] = cursor;
  }

  /// 农历月日：按内嵌年表换算（只看本地年月日，不用 Intl）；超出 1901–2100 返回 null。
  function lunarParts(date) {
    var key = dayKey(date);
    if (Object.prototype.hasOwnProperty.call(lunarCache, key)) return lunarCache[key];
    var result = null;
    ensureLunarYearStarts();
    var abs = Math.floor(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / 86400000);
    if (abs >= lunarYearStarts[0] && abs < lunarYearStarts[LUNAR_YEAR_INFO.length]) {
      var lo = 0;
      var hi = LUNAR_YEAR_INFO.length - 1;
      while (lo < hi) {
        var mid = (lo + hi + 1) >> 1;
        if (lunarYearStarts[mid] <= abs) lo = mid;
        else hi = mid - 1;
      }
      var offset = abs - lunarYearStarts[lo];
      var info = LUNAR_YEAR_INFO[lo];
      var leapAfter = lunarLeapAfter(info);
      for (var month = 1; month <= 12; month++) {
        var len = lunarMonthLength(info, month);
        if (offset < len) {
          result = { month: month, day: offset + 1, leap: false };
          break;
        }
        offset -= len;
        if (leapAfter === month) {
          var leapLen = lunarLeapLength(info);
          if (offset < leapLen) {
            result = { month: month, day: offset + 1, leap: true };
            break;
          }
          offset -= leapLen;
        }
      }
      if (result) result.year = LUNAR_FIRST_YEAR + lo;
    }
    if (lunarCacheSize > 1200) {
      lunarCache = {};
      lunarCacheSize = 0;
    }
    lunarCache[key] = result;
    lunarCacheSize++;
    return result;
  }

  /// 清明是节气不是固定日期：21 世纪公式 [Y×0.2422+4.81]−[Y/4]（只用于 2000–2099）。
  function qingmingDay(year) {
    if (year < 2000 || year > 2099) return 0;
    var y = year % 100;
    return Math.floor(y * 0.2422 + 4.81) - Math.floor(y / 4);
  }

  function festivalOf(date, lunar) {
    if (date.getMonth() === 3 && date.getDate() === qingmingDay(date.getFullYear())) return "清明节";
    if (lunar && !lunar.leap) {
      if (lunar.month === 12 && lunar.day >= 29) {
        var next = lunarParts(new Date(date.getFullYear(), date.getMonth(), date.getDate() + 1, 12, 0, 0));
        if (next && !next.leap && next.month === 1 && next.day === 1) return "除夕";
      }
      var lunarFestival = LUNAR_FESTIVALS[lunar.month + "-" + lunar.day];
      if (lunarFestival) return lunarFestival;
    }
    return SOLAR_FESTIVALS[date.getMonth() + 1 + "-" + date.getDate()] || "";
  }

  /// 未收录年度放假安排的年份：只按现行法定节假日规则（2025 年起共 13 天）标出放假当天。
  function statutoryRest(date, lunar, festival) {
    var m = date.getMonth() + 1;
    var d = date.getDate();
    if (
      festival === "元旦" ||
      festival === "清明节" ||
      festival === "劳动节" ||
      festival === "端午节" ||
      festival === "中秋节" ||
      festival === "除夕" ||
      festival === "春节"
    ) {
      return true;
    }
    if (m === 5 && d === 2) return true;
    if (m === 10 && d >= 1 && d <= 3) return true;
    if (lunar && !lunar.leap && lunar.month === 1 && (lunar.day === 2 || lunar.day === 3)) return true;
    return false;
  }

  function lunarFullLabel(lunar) {
    if (!lunar) return "";
    var prefix = (lunar.leap ? "闰" : "") + (LUNAR_MONTH_LABELS[lunar.month] || "");
    return prefix + (LUNAR_DAY_LABELS[lunar.day] || "");
  }

  /// 今日日期信息；showHolidays / showLunar 都关时只返回原始 lunar（用于可访问名之外不生成文本）。
  function todayInfo(date, showHolidays, showLunar) {
    var lunar = showLunar || showHolidays ? lunarParts(date) : null;
    var festival = "";
    var rest = false;
    var work = false;
    if (showHolidays) {
      festival = festivalOf(date, lunar);
      var year = date.getFullYear();
      var hasSchedule = Object.prototype.hasOwnProperty.call(HOLIDAY_SCHEDULES, year);
      var schedule = yearSchedule(year);
      var key = dayKey(date);
      rest = hasSchedule ? !!schedule.rest[key] : statutoryRest(date, lunar, festival);
      work = hasSchedule ? !!schedule.work[key] : false;
    }
    return {
      festival: festival,
      rest: rest,
      work: work,
      lunar: lunar,
      lunarFull: lunarFullLabel(lunar),
    };
  }

  function holidayNote(info) {
    if (!info) return "";
    if (info.festival && info.rest) return info.festival + " · 休";
    if (info.festival && info.work) return info.festival + " · 班";
    if (info.festival) return info.festival;
    if (info.rest) return "休";
    if (info.work) return "班";
    return "";
  }

  function dayOfYear(date) {
    var start = Date.UTC(date.getFullYear(), 0, 1);
    var cur = Date.UTC(date.getFullYear(), date.getMonth(), date.getDate());
    return Math.floor((cur - start) / 86400000) + 1;
  }

  function daysInYear(year) {
    var leap = (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
    return leap ? 366 : 365;
  }

  // ---- 通用 ----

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

  /// 样式设置：缺省 / 未知值一律回落到日期海报（v3 默认）。
  function styleSetting(settings) {
    var value = settings && settings.style;
    if (value === "flip" || value === "minimal" || value === "poster") return value;
    return "poster";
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
      this.lastDateKey = "";
      this.todayCache = null;
      ctx.root.innerHTML = [
        '<div class="clock" role="timer" aria-live="off" aria-label="时间">',
        // ---- 日期海报（style = poster，默认）----
        '<div class="ck-poster" aria-hidden="true">',
        '<div class="ck-po-head">',
        '<span class="ck-po-month"></span>',
        '<span class="ck-po-year"></span>',
        '<span class="ck-po-week"></span>',
        "</div>",
        '<div class="ck-po-main">',
        '<span class="ck-po-dial">',
        '<span class="ck-po-day"></span>',
        '<svg class="ck-po-ring" viewBox="0 0 120 120" aria-hidden="true">',
        '<circle class="ck-ring-ticks" cx="60" cy="60" r="54" pathLength="100" stroke-dasharray="0.6 4.4"></circle>',
        '<circle class="ck-ring-track" cx="60" cy="60" r="46" pathLength="100" transform="rotate(-90 60 60)"></circle>',
        '<circle class="ck-ring-fill" cx="60" cy="60" r="46" pathLength="100" stroke-dasharray="100 100" stroke-dashoffset="100" transform="rotate(-90 60 60)"></circle>',
        '</svg>',
        '</span>',
        '<div class="ck-po-side">',
        '<span class="ck-po-time">',
        '<span class="ck-po-hh"></span><span class="ck-po-colon">:</span><span class="ck-po-mm"></span>',
        '<span class="ck-po-sec"><span class="ck-po-sec-num">00</span><span class="ck-po-sec-unit">秒</span></span>',
        "</span>",
        '<span class="ck-po-ampm ck-off"></span>',
        '<span class="ck-po-fest"></span>',
        '<span class="ck-po-lunar"></span>',
        "</div>",
        "</div>",
        '<div class="ck-po-foot">',
        '<span class="ck-po-progress-text"></span>',
        '<span class="ck-po-bar"><i class="ck-po-fill"></i></span>',
        "</div>",
        "</div>",
        // ---- 机械翻页（style = flip）----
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
        // ---- 极简大字（style = minimal）----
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
        poMonth: ctx.root.querySelector(".ck-po-month"),
        poYear: ctx.root.querySelector(".ck-po-year"),
        poWeek: ctx.root.querySelector(".ck-po-week"),
        poDay: ctx.root.querySelector(".ck-po-day"),
        poRingFill: ctx.root.querySelector(".ck-ring-fill"),
        poHh: ctx.root.querySelector(".ck-po-hh"),
        poMm: ctx.root.querySelector(".ck-po-mm"),
        poSecNum: ctx.root.querySelector(".ck-po-sec-num"),
        poAmpm: ctx.root.querySelector(".ck-po-ampm"),
        poFest: ctx.root.querySelector(".ck-po-fest"),
        poLunar: ctx.root.querySelector(".ck-po-lunar"),
        poProgressText: ctx.root.querySelector(".ck-po-progress-text"),
        poFill: ctx.root.querySelector(".ck-po-fill"),
      };
      this.el.classList.toggle("is-poster", styleSetting(ctx.settings) === "poster");
      this.animate = !(ctx.appearance && ctx.appearance.reducedMotion);
      this.syncAppearance(ctx.appearance);
      applyTheme(this.el, ctx.theme);
    },

    start: function () {
      applyTheme(this.el, this.ctx.theme);
      this.render(true);
      this.timer = this.ctx.setInterval(function () {
        this.render(false);
      }.bind(this), CHECK_MS);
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
      this.el.classList.toggle("is-mid", height > 0 && height < 260);
      this.el.classList.toggle("is-tall", height >= 480);
      this.el.classList.toggle("is-xtall", height >= 760);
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
        var shown = this.shown || [];
        for (var i = 0; i < this.digits.length; i++) {
          if (shown[i]) setDigitStatic(this.digits[i], shown[i]);
        }
      }
    },

    /// 今日信息按日期 key 缓存：500ms 节拍（秒变化）不重算农历 / 节日。
    todayFor: function (now, showHolidays, showLunar) {
      var key = dayKey(now);
      if (this.todayCache && this.todayCache.key === key && this.todayCache.holidays === showHolidays && this.todayCache.lunar === showLunar) {
        return this.todayCache.info;
      }
      var info = todayInfo(now, showHolidays, showLunar);
      this.todayCache = { key: key, holidays: showHolidays, lunar: showLunar, info: info };
      return info;
    },

    render: function (force) {
      if (!this.el) return;
      var now = new Date();
      var settings = this.ctx.settings || {};
      var format24h = boolSetting(settings.format24h, true);
      var showSeconds = boolSetting(settings.showSeconds, true);
      var showHolidays = boolSetting(settings.showHolidays, true);
      var showLunar = boolSetting(settings.showLunar, true);
      var style = styleSetting(settings);
      var minimal = style === "minimal";
      var poster = style === "poster";
      var parts = formatParts(now, format24h);

      this.el.classList.toggle("is-poster", poster);
      this.el.classList.toggle("is-minimal", minimal);
      this.el.classList.toggle("is-plain", !showHolidays);
      this.el.classList.toggle("is-no-lunar", !showLunar);
      this.el.classList.toggle("has-notes", showHolidays || showLunar);

      for (var i = 0; i < this.digits.length; i++) {
        var ch = parts.digits[i];
        var digit = this.digits[i];
        if (minimal || poster) {
          // 极简 / 海报样式下翻页页片不可见：同步状态并清掉在途动画，切回翻页时直接显示当前值。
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

      // ---- 日期海报 ----
      var info = this.todayFor(now, showHolidays, showLunar);
      var holiday = showHolidays ? holidayNote(info) : "";
      var lunarText = showLunar ? info.lunarFull : "";
      var doy = dayOfYear(now);
      var yearDays = daysInYear(now.getFullYear());
      var progress = doy / yearDays;
      var progressPct = Math.round(progress * 100);
      var progressText = "第 " + doy + " 天 · 已过 " + progressPct + "%";
      setText(this.els.poMonth, now.getMonth() + 1 + "月");
      setText(this.els.poYear, String(now.getFullYear()));
      setText(this.els.poWeek, parts.week);
      setText(this.els.poDay, String(now.getDate()));
      if (this.els.poRingFill && this.els.poRingFill.style) {
        this.els.poRingFill.style.strokeDashoffset = (100 - (now.getSeconds() / 60) * 100).toFixed(2);
      }
      setText(this.els.poHh, parts.hh);
      setText(this.els.poMm, parts.mm);
      setText(this.els.poSecNum, parts.seconds);
      if (this.els.poAmpm) {
        setText(this.els.poAmpm, parts.ampm);
        this.els.poAmpm.classList.toggle("ck-off", format24h);
      }
      setText(this.els.poFest, holiday);
      setText(this.els.poLunar, lunarText);
      setText(this.els.poProgressText, progressText);
      if (this.els.poFill && this.els.poFill.style) {
        this.els.poFill.style.width = (progress * 100).toFixed(2) + "%";
      }

      this.el.classList.toggle("ck-hide-sec", !showSeconds);
      var noteBits = [];
      if (holiday) noteBits.push(holiday);
      if (lunarText) noteBits.push(lunarText);
      noteBits.push(progressText);
      if (this.el.setAttribute) {
        this.el.setAttribute("aria-label", parts.full + " " + noteBits.join(" "));
      }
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
