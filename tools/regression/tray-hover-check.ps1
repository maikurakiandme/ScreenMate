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
      2. 读它的可访问名 → 断言包含 ScreenMate 与预期内容。

    用法：
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\tray-hover-check.ps1
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\tray-hover-check.ps1 -ExpectContent '40%'
#>
param(
    [string]$ExpectContent = 'ScreenMate'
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
    # 只在顶层窗口的子树里找（不遍历全桌面子树 —— docs/design/27 的卡死根因）。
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
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class TrayClick {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
'@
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

    # 弹层可能本来就开着 → 先探测，开着就别点（点了反而会关掉）。
    $flyoutOpen = $false
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class Flyout {
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public static bool Open() {
        bool found = false;
        EnumWindows((h, l) => {
            var c = new StringBuilder(256); GetClassName(h, c, 256);
            if (c.ToString() == "TopLevelWindowForOverflowXamlIsland" && IsWindowVisible(h)) found = true;
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@
    $flyoutOpen = [Flyout]::Open()

    if (-not $flyoutOpen) {
        [TrayClick]::SetCursorPos($cx, $cy) | Out-Null
        Start-Sleep -Milliseconds 400
        [TrayClick]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
        Start-Sleep -Milliseconds 120
        [TrayClick]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
        Start-Sleep -Milliseconds 2500
    } else {
        Write-Host '溢出区弹层本来就开着 → 不点（点了反而会关掉）。'
    }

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

if ($text -notlike "*$ExpectContent*") {
    Write-Host "[FAIL] 提示文字里没有预期内容 '$ExpectContent'。"
    exit 1
}

Write-Host "[OK] 托盘提示正常：内容可读、长度在上限内（$total/127）。"
exit 0
