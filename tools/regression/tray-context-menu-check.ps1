<#
    托盘右键菜单回归：验证「右键托盘图标 → 菜单真的弹出来」。

    背景（2026-12-02 真机事故，docs/design/28）：
    GDI 对象泄漏打满 10000 → 托盘右键菜单的 ToolStrip 画不出来
    （ToolStrip.OnPaint → Graphics.FromHdc 抛 ExternalException）→
    用户看到的是「右键没反应」，随后信息区变白板、程序崩溃。
    这个脚本把「菜单窗口有没有真的出现」变成可自动断言的检查。

    用法：
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\tray-context-menu-check.ps1
#>
param(
    [int]$TimeoutSeconds = 6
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

public static class TrayMenuProbe
{
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr hProcess, uint flags);

    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public const uint LEFTDOWN = 0x0002, LEFTUP = 0x0004;
    public const uint RIGHTDOWN = 0x0008, RIGHTUP = 0x0010;
    public const uint KEYUP = 0x0002, VK_ESCAPE = 0x1B;

    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);

    /// <summary>Press ESC (close a menu left open by a previous run).</summary>
    public static void PressEscape()
    {
        keybd_event((byte)VK_ESCAPE, 0, 0, IntPtr.Zero);
        System.Threading.Thread.Sleep(60);
        keybd_event((byte)VK_ESCAPE, 0, KEYUP, IntPtr.Zero);
    }

    // List top-level windows of a process (class + title + visible).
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

    // GDI (0) / USER (1) object count of a process.
    public static uint GuiResources(IntPtr processHandle, uint flags)
    {
        return GetGuiResources(processHandle, flags);
    }
}
'@

function Get-TaskbarWindow {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    return $root.FindFirst(
        [System.Windows.Automation.TreeScope]::Children,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'Shell_TrayWnd')))
}

function Find-TrayButton {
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

function Find-OverflowButton {
    # 溢出区按钮（「显示隐藏的图标」）：任务栏里**最靠左**的 SystemTray.* 按钮。
    # 用位置而不是名字（名字是本地化的）。
    $bar = Get-TaskbarWindow
    if (-not $bar) { return $null }
    $best = $null
    $bestX = [int]::MaxValue
    foreach ($e in $bar.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                                [System.Windows.Automation.Condition]::TrueCondition)) {
        if (-not $e.Current.ClassName.StartsWith('SystemTray')) { continue }
        $b = $e.Current.BoundingRectangle
        if ($b.Width -le 0 -or $b.Height -le 0) { continue }
        if ($b.Left -lt $bestX) { $bestX = [int]$b.Left; $best = $b }
    }
    if (-not $best) { return $null }
    return @([int]$best.Left, [int]$best.Top, [int]($best.Left + $best.Width), [int]($best.Top + $best.Height))
}

function Open-Overflow {
    $btn = Find-OverflowButton
    if (-not $btn) { return $false }
    $cx = [int](($btn[0] + $btn[2]) / 2)
    $cy = [int](($btn[1] + $btn[3]) / 2)
    [TrayMenuProbe]::SetCursorPos($cx, $cy) | Out-Null
    Start-Sleep -Milliseconds 300
    [TrayMenuProbe]::mouse_event([TrayMenuProbe]::LEFTDOWN, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    [TrayMenuProbe]::mouse_event([TrayMenuProbe]::LEFTUP, 0, 0, 0, [IntPtr]::Zero)
    return $true
}

$app = Get-Process ScreenMate.App -ErrorAction SilentlyContinue |
    Sort-Object WorkingSet64 -Descending | Select-Object -First 1
if (-not $app) {
    Write-Host '[FAIL] ScreenMate is not running.'
    exit 1
}

$pid0 = $app.Id
$gdiBefore = [TrayMenuProbe]::GuiResources($app.Handle, 0)
Write-Host ("app pid={0}, GDI objects={1}" -f $pid0, $gdiBefore)

# 0) 先按 ESC 关掉可能残留的菜单（上一轮测试留下的），否则「窗口早就可见」会掩盖本次结果。
#    注意：必须在打开溢出区**之前**按 —— ESC 同时也会关掉溢出区弹层。
[TrayMenuProbe]::PressEscape()
Start-Sleep -Milliseconds 500

# 1) 找托盘图标；找不到就打开溢出区（图标被折叠时它才出现在 UIA 树里）
$rect = Find-TrayButton
if (-not $rect) {
    Write-Host 'icon not in visible tray area -> open overflow panel.'
    # 溢出区弹层是「开关」：可能本来就开着（点一下反而关上）→ 最多试 3 轮。
    for ($round = 0; $round -lt 3 -and -not $rect; $round++) {
        if (Open-Overflow) {
            for ($i = 0; $i -lt 10 -and -not $rect; $i++) {
                Start-Sleep -Milliseconds 500
                $rect = Find-TrayButton
            }
        }

        if (-not $rect) {
            Write-Host '  still not found -> toggle overflow panel again.'
        }
    }
}

if (-not $rect) {
    Write-Host '[FAIL] cannot find ScreenMate tray icon (UIA).'
    exit 1
}

$cx = [int](($rect[0] + $rect[2]) / 2)
$cy = [int](($rect[1] + $rect[3]) / 2)
Write-Host ("tray icon rect: {0},{1} - {2},{3} (center {4},{5})" -f $rect[0], $rect[1], $rect[2], $rect[3], $cx, $cy)

$before = [TrayMenuProbe]::Windows([uint32]$pid0)

# 日志起点：只检查「这次右键之后」新增的日志（避免被当天更早的旧错误误伤）
$logDir = Join-Path $env:APPDATA 'ScreenMate\logs'
$logFile = Get-ChildItem $logDir -Filter 'screenmate-*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$logOffset = if ($logFile) { $logFile.Length } else { 0 }

# 2) 右键 → 菜单窗口（ToolStrip 的下拉窗口）应该出现
[TrayMenuProbe]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 300
[TrayMenuProbe]::mouse_event([TrayMenuProbe]::RIGHTDOWN, 0, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 120
[TrayMenuProbe]::mouse_event([TrayMenuProbe]::RIGHTUP, 0, 0, 0, [IntPtr]::Zero)

$menu = $null
for ($i = 0; $i -lt $TimeoutSeconds; $i++) {
    Start-Sleep -Milliseconds 500
    $now = [TrayMenuProbe]::Windows([uint32]$pid0)
    $menu = $now | Where-Object {
        $_ -like '*WindowsForms*' -and $_ -like '*visible=True*' -and ($before -notcontains $_)
    }
    if ($menu) { break }
}

Write-Host '--- top level windows ---'
[TrayMenuProbe]::Windows([uint32]$pid0) | ForEach-Object { Write-Host "  $_" }

$gdiAfter = [TrayMenuProbe]::GuiResources((Get-Process -Id $pid0).Handle, 0)
Write-Host ("GDI objects: {0} -> {1}" -f $gdiBefore, $gdiAfter)

# 3) 右键之后的新日志里不能有绘制类异常（ToolStrip 画不出来 / 渲染目标死掉）
$paintErrors = @()
if ($logFile) {
    $raw = [System.IO.File]::ReadAllText($logFile.FullName)
    if ($raw.Length -gt $logOffset) {
        $tail = $raw.Substring($logOffset)
        $paintErrors = ($tail -split "`r?`n") | Where-Object {
            $_ -match 'ToolStrip\.OnPaint|Graphics\.FromHdcInternal|HwndTarget|渲染目标'
        }
    }
}

if ($paintErrors) {
    Write-Host '[FAIL] paint errors in log after right click:'
    $paintErrors | ForEach-Object { Write-Host "  $_" }
    exit 1
}

if (-not $menu) {
    Write-Host '[FAIL] no menu window appeared after right click (ToolStrip drop-down).'
    exit 1
}

Write-Host "[OK] context menu appeared: $($menu -join ' | ')"
exit 0
