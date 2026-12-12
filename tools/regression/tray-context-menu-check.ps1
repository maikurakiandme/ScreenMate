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
    [int]$TimeoutSeconds = 6,
    # 菜单出现后截一张图（光标附近），用于人工目检菜单形态；不给就不截。
    [string]$Shot = '',
    # 菜单弹出后**连拍** N 帧（每帧一张 PNG）——用来抓「弹层首帧的渲染瑕疵」。
    # 2026-12-12 追查「菜单边框出现黑色点线」时发现：瑕疵只在弹出后的头几帧里出现，
    # 肉眼看是一闪而过，截图才留得住。帧文件落在 -Shot 同目录（tray-menu-frame-XX.png）。
    [int]$Frames = 0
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
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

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
    # 不能按 Name 精确等于 'ScreenMate' 找：shell 会把整个 NotifyIcon.Text
    # 当 accessible Name（实测形如 'ScreenMate — 接管模式已启用…'）→ 精确匹配永远命中不了。
    # 必须用「含 ScreenMate」（与 tray-hover-check.ps1 同一口径；踩过：2026-12-03）。
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children,
                                 [System.Windows.Automation.Condition]::TrueCondition)) {
        foreach ($e in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                                   [System.Windows.Automation.Condition]::TrueCondition)) {
            try {
                if (-not $e.Current.ClassName.StartsWith('SystemTray')) { continue }
                if ($e.Current.Name -notlike '*ScreenMate*') { continue }
                $b = $e.Current.BoundingRectangle
                if ($b.Width -le 0 -or $b.Height -le 0) { continue }
                return @([int]$b.Left, [int]$b.Top, [int]$b.Right, [int]$b.Bottom)
            } catch {
                # 元素在枚举过程中消失（弹层收起）→ 跳过
            }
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

# 截图与光标坐标都按物理像素：脚本进程默认不感知 DPI，坐标系会被虚拟化（菜单看起来被屏幕切掉）。
[void][TrayMenuProbe]::SetProcessDPIAware()

$app = Get-Process ScreenMate.App -ErrorAction SilentlyContinue |
    Sort-Object WorkingSet64 -Descending | Select-Object -First 1
if (-not $app) {
    Write-Host '[FAIL] ScreenMate is not running.'
    exit 1
}

$pid0 = $app.Id
$gdiBefore = [TrayMenuProbe]::GuiResources($app.Handle, 0)
Write-Host ("app pid={0}, GDI objects={1}" -f $pid0, $gdiBefore)

# 0) 只在「残留菜单还开着」时才按 ESC 关它。
#    不能无条件按 ESC：ESC 同时会关掉用户刚点开的溢出区弹层 —— 而溢出区弹层是
#    XAML island，只认真实指针输入，合成点击打不开（docs/design/29 的老坑），
#    关掉就再也找不到图标了（真机踩过：2026-12-03）。
function Test-MenuWindowOpen {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children,
                                 [System.Windows.Automation.Condition]::TrueCondition)) {
        try {
            if ($w.Current.ProcessId -ne $pid0) { continue }
            if ($w.Current.ClassName -like '#32768*') { return $true }

            # WPF 弹层：应用里还有隐藏的 HwndSource（主题监听窗摆在 -32000），
            # 所以必须「可见 + 位置正常」才算残留菜单（踩过：2026-12-10 误判）。
            if ($w.Current.ClassName -like 'HwndWrapper*' -and -not $w.Current.IsOffscreen) {
                $b = $w.Current.BoundingRectangle
                if ($b.Width -gt 0 -and $b.Left -gt -10000) { return $true }
            }
        } catch { }
    }
    return $false
}

if (Test-MenuWindowOpen) {
    Write-Host '检测到残留的右键菜单 → 按 ESC 清掉（这会连溢出区弹层一起关掉）。'
    [TrayMenuProbe]::PressEscape()
    Start-Sleep -Milliseconds 500
    Write-Host '[NEED] 请重新点开任务栏「^」溢出区弹层后再跑本脚本。'
    exit 3
}

# 1) 找托盘图标（图标在溢出区时，需要用户先点开「^」弹层 —— 合成点击打不开）
$rect = Find-TrayButton
if (-not $rect) {
    # 合成点击对 XAML island 无效，但仍然试一次（有的任务栏布局允许）——失败就明确交还人工。
    Write-Host 'icon not in visible tray area -> try opening overflow panel.'
    if (Open-Overflow) {
        for ($i = 0; $i -lt 6 -and -not $rect; $i++) {
            Start-Sleep -Milliseconds 500
            $rect = Find-TrayButton
        }
    }
}

if (-not $rect) {
    Write-Host '[NEED] 找不到托盘图标 —— 图标在溢出区弹层里，而合成点击打不开它。'
    Write-Host '       请**手动点开任务栏「^」弹层**（让 ScreenMate 图标可见），立刻重跑本脚本。'
    exit 3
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

# 3.1) 连拍：必须**紧跟右键**拍（菜单首帧只存在几十毫秒，晚拍就只剩稳定态）。
#     抓帧要快 → 先在内存里抓（每帧 ~10ms），抓完再统一存盘（存盘很慢，不能放循环里）。
if ($Frames -gt 0) {
    $frameDir = if ($Shot) { Split-Path -Parent $Shot } else { Join-Path (Get-Location) '.' }
    if (-not (Test-Path $frameDir)) { New-Item -ItemType Directory -Path $frameDir -Force | Out-Null }
    $originX = [Math]::Max(0, $cx - 450)
    $originY = [Math]::Max(0, $cy - 650)
    $shots = New-Object System.Collections.ArrayList
    for ($i = 0; $i -lt $Frames; $i++) {
        $bmp = New-Object System.Drawing.Bitmap(900, 700)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($originX, $originY, 0, 0, (New-Object System.Drawing.Size(900, 700)))
        $g.Dispose()
        [void]$shots.Add($bmp)
    }
    for ($i = 0; $i -lt $shots.Count; $i++) {
        $shots[$i].Save((Join-Path $frameDir ("tray-menu-frame-{0:D2}.png" -f $i)), [System.Drawing.Imaging.ImageFormat]::Png)
        $shots[$i].Dispose()
    }
    Write-Host ("frames: {0} 张 → {1}（区域 {2},{3} 900x700）" -f $Frames, $frameDir, $originX, $originY)
}

$menu = $null
for ($i = 0; $i -lt $TimeoutSeconds; $i++) {
    Start-Sleep -Milliseconds 500
    $now = [TrayMenuProbe]::Windows([uint32]$pid0)
    # 两种画法都算「菜单真的弹出来了」：
    #   · WinForms 回退菜单：ToolStrip 的下拉窗口（类名含 WindowsForms）
    #   · Fluent 菜单（默认）：WPF Popup 的窗口（类名含 HwndWrapper）
    $menu = $now | Where-Object {
        $_ -like '*visible=True*' -and ($before -notcontains $_) -and
        (($_ -like '*WindowsForms*') -or ($_ -like '*HwndWrapper*'))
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

if ($Shot) {
    $x = [Math]::Max(0, $cx - 600)
    $y = [Math]::Max(0, $cy - 800)
    $bmp = New-Object System.Drawing.Bitmap(1200, 900)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size(1200, 900)))
    $g.Dispose()
    $dir = Split-Path -Parent $Shot
    if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $bmp.Save((Join-Path (Get-Location) $Shot), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host ("screenshot: {0}" -f $Shot)
}
exit 0
