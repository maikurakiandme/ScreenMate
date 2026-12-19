param(
  [switch]$Verify
)

# 生成 / 校验 plugins/calendar/index.js 里的农历年表（1901–2100，200 项 17 位码）。
# 数据源：.NET System.Globalization.ChineseLunisolarCalendar（.NET Framework / .NET 8+ 均自带）。
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\gen-lunar-table.ps1          # 打印年表
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\gen-lunar-table.ps1 -Verify  # 与仓库内年表逐项比对
#
# 注意：本文件必须保存为 UTF-8 with BOM（Windows PowerShell 5.1 会把无 BOM 的中文当 ANSI/GBK 读）。
#
# 编码：低 4 位 = 闰月位置（0 = 无闰月，否则为插在第 N 个常规月之后；.NET 的 GetLeapMonth 返回闰月索引，
# 即 leapAfter = index - 1）；bit4 = 闰月 30 天；bit5..16 = 常规 1..12 月是否 30 天（1 = 30 天，0 = 29 天）。

$ErrorActionPreference = "Stop"

$cal = [System.Globalization.ChineseLunisolarCalendar]::new()
$base = [datetime]::new(1901, 2, 19) # .NET ChineseLunisolarCalendar.MinSupportedDateTime = 农历 1901 正月初一
$max = [datetime]::new(2101, 1, 28)   # 2100 年腊月最后一天；下一天 2101-01-29 = 2101 春节
$last = [datetime]::new(2100, 12, 31) # 只编码到公历 2100 年末

if ($cal.GetYear($base) -ne 1901 -or $cal.GetMonth($base) -ne 1 -or $cal.GetDayOfMonth($base) -ne 1) {
  throw "基准日 1901-02-19 不是农历 1901 正月初一"
}
if ($cal.MinSupportedDateTime.Date -ne $base -or $cal.MaxSupportedDateTime.Date -ne $max) {
  throw "ChineseLunisolarCalendar 支持范围与预期不符：$($cal.MinSupportedDateTime.ToString('yyyy-MM-dd')) .. $($cal.MaxSupportedDateTime.ToString('yyyy-MM-dd'))"
}

$table = New-Object System.Collections.Generic.List[int]
$yearStarts = @{}
$leapStarts = @{}
$cursor = $base
$days = 0

for ($lunarYear = 1901; $lunarYear -le 2100; $lunarYear++) {
  if ($cal.GetYear($cursor) -ne $lunarYear) {
    throw "年表断档：期望农历 $lunarYear 年，游标 $($cursor.ToString('yyyy-MM-dd')) 属于 $($cal.GetYear($cursor)) 年"
  }
  if ($cal.GetMonth($cursor) -ne 1 -or $cal.GetDayOfMonth($cursor) -ne 1) {
    throw "农历 $lunarYear 年起点不是正月初一：$($cursor.ToString('yyyy-MM-dd'))"
  }
  $yearStarts[$lunarYear] = $cursor

  $leapIndex = $cal.GetLeapMonth($lunarYear) # 0 = 无闰月；否则闰月自身在 GetMonth 里的索引
  $leapAfter = if ($leapIndex -gt 0) { $leapIndex - 1 } else { 0 }
  $regular = @(0) * 13
  $leapDays = 0
  $guard = 0

  while ($guard -lt 14) {
    $monthIndex = $cal.GetMonth($cursor)
    $start = $cursor
    $length = 1
    $next = $cursor.AddDays(1)
    while ($next -le $max) {
      if ($cal.GetDayOfMonth($next) -eq 1) { break }
      $length++
      $next = $next.AddDays(1)
      if ($length -gt 31) { throw "农历 $lunarYear 年 $monthIndex 月长度异常" }
    }
    if ($length -ne 29 -and $length -ne 30) {
      throw "农历 $lunarYear 年 $monthIndex 月长度不是 29/30：$length"
    }
    if ($leapIndex -gt 0 -and $monthIndex -eq $leapIndex) {
      $leapDays = $length
      $leapStarts[$lunarYear] = $start
    } else {
      $regularMonth = if ($leapIndex -gt 0 -and $monthIndex -gt $leapIndex) { $monthIndex - 1 } else { $monthIndex }
      if ($regularMonth -lt 1 -or $regularMonth -gt 12 -or $regular[$regularMonth] -ne 0) {
        throw "农历 $lunarYear 年常规月 $regularMonth 重复或越界"
      }
      $regular[$regularMonth] = $length
    }
    $cursor = $next
    $days += $length
    $guard++
    if ($cursor -gt $max) { break }
    if ($cal.GetYear($cursor) -ne $lunarYear) { break }
  }

  $expectedMonths = if ($leapIndex -gt 0) { 13 } else { 12 }
  if ($guard -ne $expectedMonths) {
    throw "农历 $lunarYear 年月份数 $guard != $expectedMonths"
  }
  if ($leapIndex -gt 0 -and $leapDays -eq 0) {
    throw "农历 $lunarYear 年缺少闰月数据（leapIndex=$leapIndex）"
  }

  $info = $leapAfter
  if ($leapDays -eq 30) { $info = $info -bor 0x10 }
  for ($m = 1; $m -le 12; $m++) {
    if ($regular[$m] -eq 30) { $info = $info -bor (1 -shl (4 + $m)) }
    elseif ($regular[$m] -ne 29) { throw "农历 $lunarYear 年 $m 月长度缺失" }
  }
  $table.Add($info)
}

if ($cursor -ne $max.AddDays(1)) {
  throw "年表结束日 $($cursor.ToString('yyyy-MM-dd')) != 期望的 2101-01-29"
}
if ($table.Count -ne 200) { throw "年表项数 $($table.Count) != 200" }

# 独立基准向量（公开历表 / 国务院放假通知可核对）：春节与闰月起点
$vectors = @(
  @{ label = "2025 春节"; date = [datetime]::new(2025, 1, 29); month = 1; expect = "2025-01-29" },
  @{ label = "2025 闰六月初一"; date = [datetime]::new(2025, 7, 25); month = $cal.GetLeapMonth(2025); expect = "2025-07-25" },
  @{ label = "2026 春节"; date = [datetime]::new(2026, 2, 17); month = 1; expect = "2026-02-17" },
  @{ label = "2027 春节"; date = [datetime]::new(2027, 2, 6); month = 1; expect = "2027-02-06" },
  @{ label = "2028 春节"; date = [datetime]::new(2028, 1, 26); month = 1; expect = "2028-01-26" },
  @{ label = "2030 春节"; date = [datetime]::new(2030, 2, 3); month = 1; expect = "2030-02-03" }
)
foreach ($v in $vectors) {
  $d = $v.date
  if ($cal.GetMonth($d) -ne $v.month -or $cal.GetDayOfMonth($d) -ne 1) {
    throw "基准向量失败：$($v.label) 不是期望月初一（$($v.expect)）"
  }
}
if (-not $leapStarts.ContainsKey(2025) -or $leapStarts[2025] -ne [datetime]::new(2025, 7, 25)) {
  throw "基准向量失败：2025 闰六月起点不对"
}

if ($Verify) {
  $indexPath = Join-Path (Split-Path -Parent $PSScriptRoot) "plugins\calendar\index.js"
  $text = [System.IO.File]::ReadAllText($indexPath)
  $m = [regex]::Match($text, "var LUNAR_YEAR_INFO\s*=\s*\[(.*?)\];", [System.Text.RegularExpressions.RegexOptions]::Singleline)
  if (-not $m.Success) { throw "在 $indexPath 里找不到 LUNAR_YEAR_INFO 年表" }
  $hexes = [regex]::Matches($m.Groups[1].Value, "0x[0-9a-fA-F]+")
  if ($hexes.Count -ne $table.Count) {
    throw "年表项数不一致：仓库 $($hexes.Count) 项，.NET 生成 $($table.Count) 项"
  }
  for ($i = 0; $i -lt $table.Count; $i++) {
    $repo = [Convert]::ToInt32($hexes[$i].Value, 16)
    if ($repo -ne $table[$i]) {
      throw ("年表第 {0} 项不一致（农历 {1} 年）：仓库 0x{2:x}，.NET 0x{3:x}" -f ($i + 1), (1901 + $i), $repo, $table[$i])
    }
  }
  "年表校验通过：200 项与 .NET ChineseLunisolarCalendar 一致（农历 1901–2100，共 $days 天；基准向量全部通过）"
  exit 0
}

$lines = @()
for ($i = 0; $i -lt $table.Count; $i += 10) {
  $end = [Math]::Min($i + 9, $table.Count - 1)
  $chunk = for ($j = $i; $j -le $end; $j++) { "0x{0:x5}" -f $table[$j] }
  $lines += "    " + ($chunk -join ", ") + ","
}
$lines -join "`n"
