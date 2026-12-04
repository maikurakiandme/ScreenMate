<#
    托盘悬停回归：验证「悬停托盘图标 → 系统托盘 tooltip 有内容」这条链路正常。

    背景（2026-12-03，docs/design/29）：
    托盘信息区已从自绘浮窗回退成**系统托盘 tooltip**（纯文本）。
    这次回退顺带干掉了 v1.8.2 那条「UIA 遍历全桌面 → UI 线程卡死 9~20 秒」的风险链。

    ⚠️ 验证方式的坑（踩过）：
    · Win11 的托盘提示由 **XAML island** 渲染，**不产生经典 tooltips_class32 窗口**
      → 枚举那个类名永远是 0，不能用它判成败；
    · **合成鼠标移动（SetCursorPos / absolute mouse_event）驱动不了 XAML 弹层的悬停态**
      → 悬停测不出来，必须用真鼠标；
    · 可靠的判据 = **读 UIA 可访问名**：legacy 托盘图标的 accessible Name
      就是 NotifyIcon.Text 全文（实测）。

    本脚本做两件事（**不需要鼠标**）：
      1. 找到托盘里的 ScreenMate 图标（UIA，只查托盘窗口，不遍历全桌面）；
      2. 读它的可访问名 → 断言长度不超 127，且（可选）包含预期内容。

    用法：
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\tray-hover-check.ps1
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\tray-hover-check.ps1 -ExpectContent '40%'
#>
param(
    # 预期内容（子串）。默认空 = 只查长度上限；
    # ⚠️ 托盘提示里**没有**「ScreenMate」了（模式行已删，2026-12-05）→ 别再拿它当默认预期。
    [string]$ExpectContent = ''
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Get-AppProcess {
    Get-Process ScreenMate.App -ErrorAction SilentlyContinue |
        Sort-Object WorkingSet64 -Descending |
        Select-Object -First 1
}

function Find-TrayButton {
    # 托盘按钮的 UIA 类名是 SystemTray.*；只按名字找会命中同名的容器窗口。
    # 只在顶层窗口的子树里找（不遍历全桌面子树 —— docs/archive/27 的卡死根因）。
    #
    # 匹配：名字里含 'ScreenMate'。
    # 注意：shell 会在 accessible Name 前面加一段应用名（实测是 'ScreenMate '），
    # 再后面才是 NotifyIcon.Text 全文 —— 所以用「含」而不是「等于」。
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children,
                                 [System.Windows.Automation.Condition]::TrueCondition)) {
        foreach ($e in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                                   [System.Windows.Automation.Condition]::TrueCondition)) {
            try {
                if (-not $e.Current.ClassName.StartsWith('SystemTray')) { continue }
                $b = $e.Current.BoundingRectangle
                if ($b.Width -le 0 -or $b.Height -le 0) { continue }
                $name = $e.Current.Name
                if ([string]::IsNullOrEmpty($name)) { continue }
                if ($name -notlike '*ScreenMate*') { continue }
                return @{
                    Name = $name
                    Left = [int]$b.Left
                    Top = [int]$b.Top
                    Right = [int]$b.Right
                    Bottom = [int]$b.Bottom
                }
            } catch {
                # 元素在枚举过程中消失（弹层滚动/关闭）→ 跳过。
            }
        }
    }
    return $null
}

$app = Get-AppProcess
if (-not $app) {
    Write-Host '[FAIL] ScreenMate 没在运行 —— 先启动它（托盘图标存在才能测）。'
    exit 1
}

Write-Host ("应用 PID={0}" -f $app.Id)

# 图标可能在任务栏可见区，也可能在溢出区（`^` 弹层内）。
# 弹层没展开时 UIA 树里没有溢出区的图标 → 两种情况都要能测到。
$found = Find-TrayButton

if (-not $found) {
    Write-Host '托盘可见区没找到图标 → 打开溢出区弹层再找。'
    # 找「显示隐藏的图标」按钮（UIA，不写死坐标 —— 不同分辨率/任务栏布局位置不同）
    $chevron = $null
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children,
                                 [System.Windows.Automation.Condition]::TrueCondition)) {
        foreach ($e in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                                   [System.Windows.Automation.Condition]::TrueCondition)) {
            try {
                if (-not $e.Current.ClassName.StartsWith('SystemTray')) { continue }
                if ($e.Current.Name -notlike '*隐藏*') { continue }
                $b = $e.Current.BoundingRectangle
                if ($b.Width -le 0 -or $b.Height -le 0) { continue }
                $chevron = $b
                break
            } catch { }
        }
        if ($chevron) { break }
    }
    if (-not $chevron) {
        Write-Host '[FAIL] 找不到「显示隐藏的图标」按钮（溢出区弹层打不开）。'
        exit 1
    }
    $cx = [int](($chevron.Left + $chevron.Right) / 2)
    $cy = [int](($chevron.Top + $chevron.Bottom) / 2)
    Write-Host ("点开溢出区弹层：{0},{1}" -f $cx, $cy)

    # ⚠️ 不能用合成点击打开溢出区弹层：它是 XAML island，**只认真实指针输入**
    # （合成 SetCursorPos / mouse_event 打不开）——和「悬停 tooltip」是同一个坑
    # （docs/design/29 §测量方法教训）。
    # → 这里明确告诉用户手动开弹层，再重试。
    Write-Host ''
    Write-Host '[需要手动操作] 托盘图标在溢出区（^）里，而 Win11 的溢出区弹层是 XAML island，'
    Write-Host '                **不接受合成点击**（打不开）。请手动：'
    Write-Host '                  1) 点开任务栏右下角的「^」（显示隐藏的图标）；'
    Write-Host '                  2) 鼠标悬停在 ScreenMate 图标上；'
    Write-Host '                然后回车重试（脚本会重新读 UIA 可访问名）。'
    Write-Host ''
    Write-Host ("  溢出区按钮位置：{0},{1}（供你点开）" -f $cx, $cy)

    $answer = Read-Host '  手动操作完成了吗？输入 y 继续'
    if ($answer -notmatch '^[yY]') {
        Write-Host '[SKIP] 用户未确认手动打开溢出区弹层 → 跳过。'
        exit 2
    }

    Start-Sleep -Milliseconds 500
    $found = Find-TrayButton
}

if (-not $found) {
    Write-Host '[FAIL] 找不到托盘里的 ScreenMate 图标（UIA）。'
    exit 1
}

Write-Host ("托盘图标矩形：{0},{1} - {2},{3}" -f $found.Left, $found.Top, $found.Right, $found.Bottom)

# 图标的 accessible Name 就是 NotifyIcon.Text 全文 → 托盘提示的内容。
#
# ⚠️ 但 shell 会在前面加一段**应用名**（实测是 'ScreenMate '）→
#    量长度时必须先剥掉它，否则会把前缀算进去 → 误报「超过 127」。
$raw = $found.Name
$text = $raw
$appName = 'ScreenMate'
if ($text.StartsWith($appName + ' ')) {
    $text = $text.Substring($appName.Length + 1)
}

$lines = $text -split "`r?`n"
Write-Host '--- 托盘提示内容（UIA accessible Name，已剥掉 shell 前缀）---'
for ($i = 0; $i -lt $lines.Count; $i++) {
    $l = $lines[$i]
    $w = 0
    foreach ($ch in $l.ToCharArray()) {
        $c = [int]$ch
        if (($c -ge 0x1100 -and $c -le 0x115F) -or ($c -ge 0x2E80 -and $c -le 0xA4CF) -or
            ($c -ge 0xAC00 -and $c -le 0xD7A3) -or ($c -ge 0xF900 -and $c -le 0xFAFF) -or
            ($c -ge 0xFF00 -and $c -le 0xFF60) -or ($c -ge 0x3000 -and $c -le 0x303F)) { $w += 2 } else { $w += 1 }
    }
    Write-Host ("  [{0}] 宽 {1,3}  {2}" -f $i, $w, $l)
}

$total = $text.Length
Write-Host ("实际写入长度 {0}/127（shell 前缀 '{1} ' 不计入 NotifyIcon.Text 上限）" -f $total, $appName)

if ($total -gt 127) {
    Write-Host '[FAIL] 提示文字超过 NotifyIcon.Text 上限（127）→ 会被 .NET 抛异常。'
    exit 1
}

if ($ExpectContent -and $text -notlike "*$ExpectContent*") {
    Write-Host "[FAIL] 提示文字里没有预期内容 '$ExpectContent'。"
    exit 1
}

Write-Host "[OK] 托盘提示正常：内容可读、长度在上限内（$total/127）。"
exit 0
