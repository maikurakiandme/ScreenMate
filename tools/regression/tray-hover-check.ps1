<#
    托盘悬停回归：验证「鼠标悬停托盘图标 → 信息区浮窗出现」这条链路没有卡死。

    背景（2026-12-02 真机事故，docs/design/27）：
    旧实现为了找托盘图标，会在 UI 线程上遍历**整个桌面**的 UIA 子树；
    第三方窗口的 UIA provider 慢一点（本机实测 9.2 秒）就把界面卡死 →
    浮窗永远弹不出来、系统整体发卡、程序被判「未响应」。

    本脚本做三件事：
      1. 打开托盘溢出区（图标被折叠时）并把光标移到 ScreenMate 图标上；
      2. 盯住 ScreenMate 进程的 CPU：悬停期间不允许出现「UI 线程被卡住」的尖峰；
      3. 检查信息区浮窗是否出现（顶层窗口里有一个 ScreenMate 托盘信息区窗口）。

    用法：
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\tray-hover-check.ps1
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\tray-hover-check.ps1 -Seconds 20
#>
param(
    [int]$Seconds = 12,
    [int]$HoverX = -1,
    [int]$HoverY = -1
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;

public static class TrayProbe
{
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);

    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public const uint LEFTDOWN = 0x0002, LEFTUP = 0x0004;

    /// 列出某个进程的所有顶层窗口（类名 + 标题 + 是否可见）。
    public static List<string> Windows(uint want)
    {
        var list = new List<string>();
        EnumWindows((h, l) => {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != want) { return true; }
            var t = new StringBuilder(256); GetWindowText(h, t, 256);
            var c = new StringBuilder(256); GetClassName(h, c, 256);
            list.Add(string.Format("[{0}] '{1}' visible={2}", c, t, IsWindowVisible(h)));
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
'@

function Find-TrayButton {
    # 托盘按钮的 UIA 类名是 SystemTray.*；只按名字找会命中同名的容器窗口。
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $byName = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'ScreenMate')
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children,
                                 [System.Windows.Automation.Condition]::TrueCondition)) {
        foreach ($e in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $byName)) {
            if (-not $e.Current.ClassName.StartsWith('SystemTray')) { continue }
            $b = $e.Current.BoundingRectangle
            if ($b.Width -le 0 -or $b.Height -le 0) { continue }
            return @([int]$b.Left, [int]$b.Top, [int]$b.Right, [int]$b.Bottom)
        }
    }
    return $null
}

function Get-AppProcess {
    Get-Process ScreenMate.App -ErrorAction SilentlyContinue |
        Sort-Object WorkingSet64 -Descending |
        Select-Object -First 1
}

$app = Get-AppProcess
if (-not $app) {
    Write-Host '[FAIL] ScreenMate 没在运行 —— 先启动它（托盘图标存在才能测）。'
    exit 1
}

$pid0 = $app.Id
Write-Host ("应用 PID={0}，初始 CPU={1}s" -f $pid0, [math]::Round($app.CPU, 2))

# 1) 找托盘图标；找不到就打开溢出区（图标被折叠时它才出现在 UIA 树里）
$rect = Find-TrayButton
if (-not $rect) {
    Write-Host '托盘可见区没有 ScreenMate 图标 → 打开溢出区弹层。'
    # 溢出区按钮（「显示隐藏的图标」）在任务栏右下角
    [TrayProbe]::SetCursorPos(2348, 1752) | Out-Null
    Start-Sleep -Milliseconds 400
    [TrayProbe]::mouse_event([TrayProbe]::LEFTDOWN, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    [TrayProbe]::mouse_event([TrayProbe]::LEFTUP, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 1500
    $rect = Find-TrayButton
}

if (-not $rect) {
    Write-Host '[FAIL] 找不到托盘里的 ScreenMate 图标（UIA）。'
    exit 1
}

Write-Host ("托盘图标矩形：{0},{1} - {2},{3}" -f $rect[0], $rect[1], $rect[2], $rect[3])

$cx = if ($HoverX -ge 0) { $HoverX } else { [int](($rect[0] + $rect[2]) / 2) }
$cy = if ($HoverY -ge 0) { $HoverY } else { [int](($rect[1] + $rect[3]) / 2) }
[TrayProbe]::SetCursorPos($cx, $cy) | Out-Null
Write-Host "光标已移到 $cx,$cy，开始盯 CPU…"

# 2) 盯 CPU：悬停期间不该出现「UI 线程被卡住」的尖峰
$prev = (Get-Process -Id $pid0).CPU
$maxDelta = 0.0
for ($i = 1; $i -le $Seconds; $i++) {
    Start-Sleep -Seconds 1
    $p = Get-Process -Id $pid0 -ErrorAction SilentlyContinue
    if (-not $p) {
        Write-Host "[FAIL] 第 $i 秒进程没了（崩了？）"
        exit 1
    }
    $delta = [math]::Round($p.CPU - $prev, 2)
    $prev = $p.CPU
    if ($delta -gt $maxDelta) { $maxDelta = $delta }
    Write-Host ("  t={0}s  CPU 增量={1}s  累计={2}s" -f $i, $delta, [math]::Round($p.CPU, 2))
}

# 3) 信息区浮窗是否出现（托盘信息区是个独立顶层窗口，标题 ScreenMate）
$windows = [TrayProbe]::Windows([uint32]$pid0)
$panel = $windows | Where-Object { $_ -like '*ScreenMate*' -and $_ -like '*visible=True*' }
Write-Host '--- 进程顶层窗口 ---'
$windows | ForEach-Object { Write-Host "  $_" }

if ($maxDelta -gt 1.5) {
    Write-Host ("[FAIL] 悬停期间 CPU 尖峰 {0}s/秒 —— UI 线程又被卡住了。" -f $maxDelta)
    exit 1
}

if (-not $panel) {
    Write-Host '[WARN] 没检测到可见的托盘信息区窗口（浮窗可能被别的同名窗口掩盖，或图标不在悬停位置）。'
    exit 1
}

Write-Host '[OK] 悬停链路正常：没有卡顿，信息区浮窗已出现。'
exit 0
