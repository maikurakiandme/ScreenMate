// 月历插件（内置 v2.1）：桌面纸质月历风格 + 可选节日 / 公休日标注 + 可选农历。
//
// 设计：一张装订的月历页 —— 左侧（宽卡）/ 顶部（窄卡）大号今日日期，右侧 / 下方是按当月周数的
// 整月网格（含相邻月灰字，月份切换时网格不跳）；今日用强调色圆点 + 加粗 + aria-current 三重标记。
// 两个独立开关（默认都开，互不抑制）：
// - showHolidays：格子下方标出节日名 + 「休」（法定放假、含调休）/「班」（调休上班），节日与休 / 班
//   同时显示（如「春节 休」）；今日大号日期下方也带一行说明；
// - showLunar：每个日期下方显示农历（普通日「初十」，初一显示月份「腊月」「闰六月」），
//   今日大号日期下方显示完整农历（如「冬月初十」）；与节日 / 公休各占一行，不互相隐藏。
// 窄卡（<24em）今日收起顶部横条，月网格放下方；<18em 有休 / 班的格子只留单字「休」/「班」，
// 纯节日保留 2 字简称，农历文字始终保留。
// 清明节气公式只适用于 2000–2099（更早 / 更晚不标清明）。
// 节日数据完全离线：公历固定节日 + 农历传统节日（内嵌 1901–2100 农历年表，含除夕）+ 清明（节气公式）+
// 官方年度放假安排（内嵌 2025–2027，来源与日期见下方表注）；未收录年份回退到法定节假日当天标「休」。
// 农历不用 Intl（Node v22.23.2 / ICU 78.2 实测中文历在 2027 / 2030 有差一天的毛病；浏览器 ICU 同源），
// 改用与 .NET ChineseLunisolarCalendar 生成并全表往返校验过的年表（tools/gen-lunar-table.ps1），
// 换算只看本地年月日，跨浏览器 / WebView2 一致。
// 「公休日」指法定节假日与官方调休放假日；普通周末不重复标「休」（否则会遮住农历，且周末列本身可辨）。
//
// 合规（docs/design/42）：
// - 颜色唯一来源 = manifest theme.providers + tokens.css；JS 源码里没有颜色字面量；
// - 日期比较一律用本地年月日（不用 toISOString()，避免 UTC 在清晨 / 跨时区时差一天）；
// - 定时器只用托管版 ctx.setInterval；状态挂在实例上（重挂不会沿用旧日期 key）；
// - 跨天 / 跨月才重建网格，每 30 秒的检查不做无谓重排。
(function () {
  "use strict";

  var WEEKDAYS = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];
  var WEEK_LABELS = ["日", "一", "二", "三", "四", "五", "六"];
  var CHECK_MS = 30000;
  // 行数：按当月实际周数取 5 或 6 行（至少 5 行保持版面饱满，不渲染无意义的整行次月日期；
  // 6 行只出现在需要 6 周的月份，比如 2026-05 / 2026-08）。

  // provider id → 注入到根节点的 CSS 变量（值来自 manifest 的 theme.providers）。
  var THEME_VARS = {
    "paper": "--cal-paper",
    "paper-edge": "--cal-paper-edge",
    "paper-shade": "--cal-paper-shade",
    "ink": "--cal-ink",
    "ink-muted": "--cal-ink-muted",
    "accent": "--cal-accent",
    "on-accent": "--cal-on-accent",
    "metal": "--cal-metal",
    "metal-hi": "--cal-metal-hi",
  };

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

  /// 本地日期 key（YYYY-M-D）：只用来判断「今天变了没有」。
  function dayKey(date) {
    return date.getFullYear() + "-" + (date.getMonth() + 1) + "-" + date.getDate();
  }

  function sameDay(a, b) {
    return (
      a.getFullYear() === b.getFullYear() &&
      a.getMonth() === b.getMonth() &&
      a.getDate() === b.getDate()
    );
  }

  /// 每周起始日：设置值 "一" = 周一开始；其它（含缺省）按星期日开始。
  function weekStartIndex(settings) {
    return settings && settings.weekStart === "一" ? 1 : 0;
  }

  function boolSetting(value, fallback) {
    if (value === true || value === "true") return true;
    if (value === false || value === "false") return false;
    return fallback;
  }

  // ---- 节日与公休日（离线数据） ----

  // 常见公历节日（键是本地日历的「月-日」）。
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

  // 传统节日（键是农历「月-日」，闰月不匹配）：除夕单独按「次日是正月初一」判定。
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

  // 官方年度放假安排（每年由国务院办公厅通知发布，逐年补充）：
  // 2025：国办发明电〔2024〕12号（2024-11-12）
  //   https://www.gov.cn/zhengce/zhengceku/202411/content_6986383.htm
  // 2026：〔2025〕7号（2025-11-04）
  //   https://www.gov.cn/zhengce/zhengceku/202511/content_7047091.htm
  // 2027：〔2026〕10号（2026-11-05）
  //   https://www.gov.cn/zhengce/content/202611/content_7085101.htm
  // rest = 放假（含调休放假日）；work = 调休上班日。格式「月-日」，区间用 ~ 连接。
  // 数值按通知逐项核对（2025–2027）；补新年份时照通知改这张表并补对应单测。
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

  // 格子里用简短节日名（2 字）给「休 / 班」留位置；完整名称用在今日标题与可访问文本。
  var FESTIVAL_SHORT = {
    "元旦": "元旦",
    "情人节": "情人",
    "妇女节": "妇女",
    "植树节": "植树",
    "愚人节": "愚人",
    "劳动节": "劳动",
    "青年节": "青年",
    "儿童节": "儿童",
    "建党节": "建党",
    "建军节": "建军",
    "教师节": "教师",
    "国庆节": "国庆",
    "万圣节": "万圣",
    "平安夜": "平安",
    "圣诞节": "圣诞",
    "春节": "春节",
    "元宵节": "元宵",
    "龙抬头": "龙抬",
    "端午节": "端午",
    "七夕节": "七夕",
    "中元节": "中元",
    "中秋节": "中秋",
    "重阳节": "重阳",
    "腊八节": "腊八",
    "小年": "小年",
    "除夕": "除夕",
    "清明节": "清明",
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
    lunarYearStarts[LUNAR_YEAR_INFO.length] = cursor; // 2101 年春节（年表末尾）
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

  /// 清明是节气不是固定日期：21 世纪公式 [Y×0.2422+4.81]−[Y/4]（Y 取年份后两位）。
  /// 21 世纪常数只适用于 2000–2099；插件显示当前月，范围外不标清明（避免套错世纪常数）。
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
    if (m === 5 && d === 2) return true; // 劳动节 5/1–5/2
    if (m === 10 && d >= 1 && d <= 3) return true; // 国庆节 10/1–10/3
    if (lunar && !lunar.leap && lunar.month === 1 && (lunar.day === 2 || lunar.day === 3)) return true;
    return false;
  }

  function lunarDayLabel(lunar) {
    if (!lunar) return "";
    if (lunar.day === 1) return (lunar.leap ? "闰" : "") + (LUNAR_MONTH_LABELS[lunar.month] || "");
    return LUNAR_DAY_LABELS[lunar.day] || "";
  }

  function lunarFullLabel(lunar) {
    if (!lunar) return "";
    var prefix = (lunar.leap ? "闰" : "") + (LUNAR_MONTH_LABELS[lunar.month] || "");
    return prefix + (LUNAR_DAY_LABELS[lunar.day] || "");
  }

  function shortFestival(name) {
    return FESTIVAL_SHORT[name] || name;
  }

  /// 返回 { festival, rest, work, lunar, lunarLabel }；showHolidays / showLunar 都关时返回 null。
  function dayInfo(date, showHolidays, showLunar) {
    if (!showHolidays && !showLunar) return null;
    var lunar = lunarParts(date);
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
      lunarLabel: lunarDayLabel(lunar),
    };
  }

  function hasHolidayEvent(info) {
    return !!(info && (info.festival || info.rest || info.work));
  }

  /// 节日 / 公休标签（只含事件，农历单独一行）；无事件返回空字符串。
  function tagMarkup(info) {
    if (!info) return "";
    var state = "";
    if (info.rest) state = '<span class="cal-state is-rest">休</span>';
    else if (info.work) state = '<span class="cal-state is-work">班</span>';
    if (info.festival) return '<span class="cal-fest">' + shortFestival(info.festival) + "</span>" + state;
    return state;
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

  /// 生成当月网格数据（含前后相邻月补位，本地日期构造自动处理跨年 / 闰年 / 月末）。
  /// 行数 = max(5, ceil((偏移 + 当月天数) / 7)) → 5 行或 6 行。
  function buildMonth(now, startIndex) {
    var year = now.getFullYear();
    var month = now.getMonth();
    var first = new Date(year, month, 1);
    var offset = (first.getDay() - startIndex + 7) % 7;
    var daysInMonth = new Date(year, month + 1, 0).getDate();
    var rows = Math.max(5, Math.ceil((offset + daysInMonth) / 7));
    var count = rows * 7;
    var cells = [];
    for (var i = 0; i < count; i++) {
      var date = new Date(year, month, 1 - offset + i);
      cells.push({
        date: date,
        day: date.getDate(),
        out: date.getMonth() !== month,
        today: sameDay(date, now),
      });
    }
    return { year: year, month: month, rows: rows, cells: cells };
  }

  function weekHeaderMarkup(startIndex) {
    var labels = [];
    for (var i = 0; i < 7; i++) {
      labels.push("<span>" + WEEK_LABELS[(startIndex + i) % 7] + "</span>");
    }
    return labels.join("");
  }

  function gridMarkup(monthData, showHolidays, showLunar) {
    var html = [];
    for (var i = 0; i < monthData.cells.length; i++) {
      var c = monthData.cells[i];
      var info = dayInfo(c.date, showHolidays, showLunar);
      var event = showHolidays && hasHolidayEvent(info);
      var tag = showHolidays ? tagMarkup(info) : "";
      var tagClass = "cal-tag" + (showHolidays && info && (info.rest || info.work) ? " is-with-state" : "");
      var lunarLabel = showLunar && info && info.lunarLabel ? info.lunarLabel : "";
      var cls =
        "cal-cell" +
        (c.out ? " is-out" : "") +
        (c.today ? " is-today" : "") +
        (event && info.festival ? " is-festival" : "") +
        (event && info.rest ? " is-rest" : "") +
        (event && info.work ? " is-work" : "") +
        (event ? " has-event" : "") +
        (tag ? " has-tag" : "") +
        (showLunar ? " has-lunar" : "");
      var label = c.date.getMonth() + 1 + "月" + c.day + "日";
      var notes = [];
      if (showHolidays) {
        var holiday = holidayNote(info);
        if (holiday) notes.push(holiday);
      }
      if (showLunar && info && info.lunar) notes.push("农历" + lunarFullLabel(info.lunar));
      var note = notes.join(" ");
      html.push(
        '<span class="' + cls + '" role="gridcell"' +
          (c.today ? ' aria-current="date"' : "") +
          (note ? ' title="' + note + '"' : "") +
          ' aria-label="' + label + (note ? " " + note : "") + '">' +
          '<span class="cal-num">' + c.day + "</span>" +
          (showLunar ? '<span class="cal-lunar">' + lunarLabel + "</span>" : "") +
          (showHolidays ? '<span class="' + tagClass + '">' + tag + "</span>" : "") +
          "</span>"
      );
    }
    return html.join("");
  }

  function setText(node, text) {
    if (node && node.textContent !== text) node.textContent = text;
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      this.lastKey = "";
      this.lastWeekStart = -1;
      ctx.root.innerHTML = [
        '<div class="calendar" role="group" aria-label="月历">',
        '<div class="cal-sheet">',
        '<div class="cal-rings" aria-hidden="true"><span class="cal-ring"></span><span class="cal-ring"></span></div>',
        '<div class="cal-inner">',
        '<div class="cal-hero" aria-hidden="true">',
        '<span class="cal-hero-month"></span>',
        '<span class="cal-hero-num"></span>',
        '<span class="cal-hero-week"></span>',
        '<span class="cal-hero-note"></span>',
        '<span class="cal-hero-lunar"></span>',
        '<span class="cal-hero-year"></span>',
        "</div>",
        '<div class="cal-main">',
        '<div class="cal-week" aria-hidden="true"></div>',
        '<div class="cal-grid" role="grid"></div>',
        "</div>",
        "</div>",
        "</div>",
        "</div>",
      ].join("");

      this.el = ctx.root.querySelector(".calendar");
      this.els = {
        sheet: ctx.root.querySelector(".cal-sheet"),
        heroNum: ctx.root.querySelector(".cal-hero-num"),
        heroMonth: ctx.root.querySelector(".cal-hero-month"),
        heroWeek: ctx.root.querySelector(".cal-hero-week"),
        heroNote: ctx.root.querySelector(".cal-hero-note"),
        heroLunar: ctx.root.querySelector(".cal-hero-lunar"),
        heroYear: ctx.root.querySelector(".cal-hero-year"),
        week: ctx.root.querySelector(".cal-week"),
        grid: ctx.root.querySelector(".cal-grid"),
      };
      applyTheme(this.el, ctx.theme);
      this.syncAppearance(ctx.appearance);
    },

    start: function () {
      applyTheme(this.el, this.ctx.theme);
      this.render(true);
      this.timer = this.ctx.setInterval(function () {
        this.tick();
      }.bind(this), CHECK_MS);
    },

    onSettingsChanged: function (settings) {
      this.ctx.settings = settings;
      this.render(true);
    },

    onAppearanceChanged: function (appearance) {
      this.syncAppearance(appearance);
      applyTheme(this.el, this.ctx.theme);
    },

    onVisibilityChanged: function (visible) {
      if (visible) this.tick();
    },

    syncAppearance: function (appearance) {
      var highContrast = !!(appearance && appearance.highContrast);
      if (this.el) this.el.classList.toggle("is-hc", highContrast);
    },

    /// 每 30 秒检查一次：日期没变就什么都不做。
    tick: function () {
      if (!this.el) return;
      var now = new Date();
      if (dayKey(now) === this.lastKey) return;
      this.render(false);
    },

    render: function (force) {
      if (!this.el) return;
      var now = new Date();
      var settings = this.ctx.settings || {};
      var startIndex = weekStartIndex(settings);
      var showHolidays = boolSetting(settings.showHolidays, true);
      var showLunar = boolSetting(settings.showLunar, true);
      var key = dayKey(now);

      if (!force && key === this.lastKey && startIndex === this.lastWeekStart) return;
      this.lastKey = key;
      this.lastWeekStart = startIndex;

      if (this.el.classList) {
        this.el.classList.toggle("is-plain", !showHolidays);
        this.el.classList.toggle("is-no-lunar", !showLunar);
        this.el.classList.toggle("has-notes", showHolidays || showLunar);
      }

      if (this.els.week) this.els.week.innerHTML = weekHeaderMarkup(startIndex);

      var data = buildMonth(now, startIndex);
      if (this.els.grid) {
        this.els.grid.innerHTML = gridMarkup(data, showHolidays, showLunar);
        if (this.els.grid.setAttribute) {
          this.els.grid.setAttribute("aria-label", data.year + "年" + (data.month + 1) + "月");
        }
      }

      var todayInfo = dayInfo(now, showHolidays, showLunar);
      var todayHoliday = showHolidays ? holidayNote(todayInfo) : "";
      var todayLunar = showLunar && todayInfo && todayInfo.lunar ? lunarFullLabel(todayInfo.lunar) : "";
      var todayParts = [];
      if (todayHoliday) todayParts.push(todayHoliday);
      if (todayLunar) todayParts.push(todayLunar);
      var todayNote = todayParts.join(" ");
      setText(this.els.heroNum, String(now.getDate()));
      setText(this.els.heroMonth, now.getMonth() + 1 + "月");
      setText(this.els.heroWeek, WEEKDAYS[now.getDay()]);
      setText(this.els.heroNote, todayHoliday);
      setText(this.els.heroLunar, todayLunar);
      setText(this.els.heroYear, now.getFullYear() + "年");

      if (this.el.setAttribute) {
        this.el.setAttribute(
          "aria-label",
          now.getFullYear() + "年" + (now.getMonth() + 1) + "月" + now.getDate() + "日 " + WEEKDAYS[now.getDay()] +
            (todayNote ? " " + todayNote : "")
        );
      }
    },

    dispose: function () {
      if (this.timer) {
        this.ctx.clearInterval(this.timer);
        this.timer = null;
      }
    },
  });
})();
