<#
.SYNOPSIS
    ScreenMate 真机回归脚本（混合 DPI：主屏 2880x1800@200% + 副屏 2560x1080@100%）。

.DESCRIPTION
    脚本本身是「预言机」：显示器矩形用 EnumDisplayMonitors 独立枚举，
    不依赖 ScreenMate 自己的日志，避免「自己证明自己」。

    Phase basic  : 接管闭环（容器覆盖 / 仪表盘 / 裁剪 / 守卫 / 外部干扰 / 紧急恢复）+ 壁纸（图片 + 视频帧率）
    Phase hosted : 宿主应用窗口搬运到副屏 + 退出接管后还原（含 topmost 层还原）
    Phase hotplug: 真机拔插副屏（需要人操作线缆）→ 降级 + 自动恢复
    Phase reset  : 停止应用并还原 settings.json

    用法：
        powershell -NoProfile -ExecutionPolicy Bypass -File tools/regression/real-screen-regression.ps1 -Phase basic
#>
[CmdletBinding()]
param(
    [ValidateSet('basic', 'hosted', 'hotplug-unplug', 'hotplug-replug', 'hotplug-watch', 'zorder', 'interact', 'reset')]
    [string]$Phase = 'basic',

    # hotplug 阶段等待人操作的最长秒数
    [int]$WaitSeconds = 90,

    # 被测程序路径（默认 Debug 产物；验发布包时指向 dist\ScreenMate\ScreenMate.App.exe）
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$DefaultExe = Join-Path $RepoRoot 'src/ScreenMate.App/bin/Debug/net10.0-windows/ScreenMate.App.exe'
$AppExe = if ($Exe) { [System.IO.Path]::GetFullPath($Exe) } else { $DefaultExe }
if (-not (Test-Path $AppExe)) {
    throw "被测程序不存在：$AppExe"
}
Write-Host "被测程序：$AppExe"
$AppDataRoot = Join-Path $env:APPDATA 'ScreenMate'
$SettingsFile = Join-Path $AppDataRoot 'settings.json'
$SettingsBackup = Join-Path $AppDataRoot 'settings.json.regression-bak'
$LogDir = Join-Path $AppDataRoot 'logs'
$OutDir = Join-Path $RepoRoot '.pi/generated-regression'
# 报告直接写进版本库（2026-12-04）：以前写在 .pi/ 里，跑完要人手动拄进 docs/，
# 忘一次就等于这次回归没记录。图片/视频等大产物仍然只放 .pi/。
$ReportDir = Join-Path $RepoRoot ("docs/research/regression-reports/" + (Get-Date -Format 'yyyy-MM-dd'))
$ImageWallpaper = Join-Path $RepoRoot '.pi/generated-images/webwall-smoke.png'
$VideoWallpaper = Join-Path $OutDir 'wallpaper-test.mp4'

# ── 原生互操作 ────────────────────────────────────────────────────────────────
if (-not ('SmNative' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class SmNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder s, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr hWnd, StringBuilder s, int max);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetClipCursor(out RECT rect);
    [DllImport("user32.dll")] public static extern bool ClipCursor(ref RECT rect);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX info);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint = "SetProcessDpiAwarenessContext")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
}
'@
}

# 脚本进程必须 Per-Monitor V2，否则 GetWindowRect / 显示器枚举会被 DPI 虚拟化。
[void][SmNative]::SetProcessDpiAwarenessContext([IntPtr](-4))

# ── 小工具 ──────────────────────────────────────────────────────────────────
$script:Results = New-Object System.Collections.Generic.List[object]
$script:LogOffset = 0

function Add-Result {
    param([string]$Item, [string]$Expect, [string]$Actual, [bool]$Pass, [string]$Note = '', [switch]$Skip, [switch]$Info)
    $verdict = $(if ($Info) { '信息' } elseif ($Skip) { '跳过' } elseif ($Pass) { '通过' } else { '不通过' })
    $script:Results.Add([pscustomobject]@{
            项目 = $Item
            期望 = $Expect
            实测 = $Actual
            结论 = $verdict
            备注 = $Note
        })
    $mark = $(if ($Info) { '[INFO]' } elseif ($Skip) { '[SKIP]' } elseif ($Pass) { '[PASS]' } else { '[FAIL]' })
    $color = $(if ($Info) { 'Cyan' } elseif ($Skip) { 'DarkYellow' } elseif ($Pass) { 'Green' } else { 'Red' })
    Write-Host "$mark $Item | 期望: $Expect | 实测: $Actual $(if ($Note) { "| $Note" })" -ForegroundColor $color
}

function Add-Skip {
    param([string]$Item, [string]$Expect, [string]$Reason)
    Add-Result -Item $Item -Expect $Expect -Actual '跳过' -Pass $false -Note $Reason -Skip
}

# ── 测试素材自给自足 ─────────────────────────────────────────────────────────
# 素材放在 .pi/ 下（产物目录，会被清）→ 脚本必须能自己生成，不能依赖手工准备。
function Ensure-TestAssets {
    # 图片壁纸：用 System.Drawing 画一张（零外部依赖）
    if (-not (Test-Path $ImageWallpaper)) {
        New-Item -ItemType Directory -Force -Path (Split-Path $ImageWallpaper) | Out-Null
        Add-Type -AssemblyName System.Drawing
        $bmp = New-Object System.Drawing.Bitmap 1920, 1080
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.Point 0, 0),
            (New-Object System.Drawing.Point 1920, 1080),
            [System.Drawing.Color]::FromArgb(32, 64, 128),
            [System.Drawing.Color]::FromArgb(96, 160, 220))
        $g.FillRectangle($brush, 0, 0, 1920, 1080)
        $g.DrawString('ScreenMate 回归测试壁纸', (New-Object System.Drawing.Font 'Microsoft YaHei', 72), [System.Drawing.Brushes]::White, 200, 450)
        $g.Dispose(); $brush.Dispose()
        $bmp.Save($ImageWallpaper, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Write-Host "已生成图片壁纸素材：$ImageWallpaper" -ForegroundColor DarkGray
    }

    # 视频壁纸：需要 ffmpeg；没有就跳过视频相关断言（而不是判 FAIL）
    if (-not (Test-Path $VideoWallpaper)) {
        $ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
        if (-not $ffmpeg) {
            Write-Host '没装 ffmpeg → 视频壁纸相关断言将标记为「跳过」' -ForegroundColor DarkYellow
            return $false
        }
        New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
        & $ffmpeg.Source -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=size=1280x720:rate=30' -t 10 -c:v libx264 -preset veryfast -pix_fmt yuv420p $VideoWallpaper
        if ($LASTEXITCODE -ne 0) {
            Write-Host "生成视频素材失败（exit $LASTEXITCODE）→ 视频断言将标记为「跳过」" -ForegroundColor DarkYellow
            return $false
        }
        Write-Host "已生成视频壁纸素材：$VideoWallpaper" -ForegroundColor DarkGray
    }
    return $true
}

function Get-SmDisplays {
    $list = New-Object System.Collections.Generic.List[object]
    $cb = [SmNative+MonitorEnumProc] {
        param($hMon, $hdc, $rect, $data)
        $info = New-Object SmNative+MONITORINFOEX
        $info.cbSize = [System.Runtime.InteropServices.Marshal]::SizeOf([type]'SmNative+MONITORINFOEX')
        if ([SmNative]::GetMonitorInfoW($hMon, [ref]$info)) {
            $list.Add([pscustomobject]@{
                    Id        = $info.szDevice
                    IsPrimary = ($info.dwFlags -band 0x00000001) -ne 0
                    X         = $info.rcMonitor.Left
                    Y         = $info.rcMonitor.Top
                    Width     = $info.rcMonitor.Right - $info.rcMonitor.Left
                    Height    = $info.rcMonitor.Bottom - $info.rcMonitor.Top
                })
        }
        return $true
    }
    [void][SmNative]::EnumDisplayMonitors([IntPtr]::Zero, [IntPtr]::Zero, $cb, [IntPtr]::Zero)
    return $list
}

function Get-SmWindows {
    param([string]$ProcessName)
    $procIds = @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $found = New-Object System.Collections.Generic.List[object]
    if ($procIds.Count -eq 0) { return $found }
    $cb = [SmNative+EnumWindowsProc] {
        param($h, $l)
        $ownerId = 0
        [void][SmNative]::GetWindowThreadProcessId($h, [ref]$ownerId)
        if ($procIds -contains [int]$ownerId) {
            $r = New-Object SmNative+RECT
            [void][SmNative]::GetWindowRect($h, [ref]$r)
            $title = New-Object System.Text.StringBuilder 512
            [void][SmNative]::GetWindowTextW($h, $title, 512)
            $class = New-Object System.Text.StringBuilder 256
            [void][SmNative]::GetClassNameW($h, $class, 256)
            $exStyle = [SmNative]::GetWindowLongPtrW($h, [SmNative]::GWL_EXSTYLE)
            $found.Add([pscustomobject]@{
                    Handle    = $h
                    Title     = $title.ToString()
                    Class     = $class.ToString()
                    Visible   = [SmNative]::IsWindowVisible($h)
                    Minimized = [SmNative]::IsIconic($h)
                    TopMost   = (($exStyle.ToInt64()) -band [SmNative]::WS_EX_TOPMOST) -ne 0
                    X         = $r.Left
                    Y         = $r.Top
                    Width     = $r.Right - $r.Left
                    Height    = $r.Bottom - $r.Top
                })
        }
        return $true
    }
    [void][SmNative]::EnumWindows($cb, [IntPtr]::Zero)
    return $found
}

function Get-SmTopWindows {
    # 全部顶层窗口，按 z 序自上而下（EnumWindows 的枚举顺序就是 z 序）。
    $found = New-Object System.Collections.Generic.List[object]
    $cb = [SmNative+EnumWindowsProc] {
        param($h, $l)
        $r = New-Object SmNative+RECT
        [void][SmNative]::GetWindowRect($h, [ref]$r)
        $title = New-Object System.Text.StringBuilder 512
        [void][SmNative]::GetWindowTextW($h, $title, 512)
        $class = New-Object System.Text.StringBuilder 256
        [void][SmNative]::GetClassNameW($h, $class, 256)
        $found.Add([pscustomobject]@{
                Handle    = $h
                Title     = $title.ToString()
                Class     = $class.ToString()
                Visible   = [SmNative]::IsWindowVisible($h)
                X         = $r.Left
                Y         = $r.Top
                Width     = $r.Right - $r.Left
                Height    = $r.Bottom - $r.Top
            })
        return $true
    }
    [void][SmNative]::EnumWindows($cb, [IntPtr]::Zero)
    return $found
}

function Get-SmVirtualScreen {
    return [pscustomobject]@{
        X      = [SmNative]::GetSystemMetrics(76)
        Y      = [SmNative]::GetSystemMetrics(77)
        Width  = [SmNative]::GetSystemMetrics(78)
        Height = [SmNative]::GetSystemMetrics(79)
    }
}

function Get-SmClipRect {
    $r = New-Object SmNative+RECT
    if (-not [SmNative]::GetClipCursor([ref]$r)) { return $null }
    # 解除裁剪时 Win32 返回 (-32000,-32000,-32000,-32000)。
    if ($r.Left -le -32000 -and $r.Top -le -32000) { return $null }
    return [pscustomobject]@{ X = $r.Left; Y = $r.Top; Width = $r.Right - $r.Left; Height = $r.Bottom - $r.Top }
}

function Test-SmClipReleased {
    $clip = Get-SmClipRect
    if ($null -eq $clip) { return $true }
    $virtual = Get-SmVirtualScreen
    return ($clip.X -eq $virtual.X -and $clip.Y -eq $virtual.Y -and
    $clip.Width -eq $virtual.Width -and $clip.Height -eq $virtual.Height)
}

function Set-SmClipToDesktop {
    $virtual = Get-SmVirtualScreen
    $r = New-Object SmNative+RECT
    $r.Left = $virtual.X
    $r.Top = $virtual.Y
    $r.Right = $virtual.X + $virtual.Width
    $r.Bottom = $virtual.Y + $virtual.Height
    return [SmNative]::ClipCursor([ref]$r)
}

function Get-SmLog {
    # 只返回「本轮开始之后」的日志行：日志按天累积，跨轮次匹配会拿到上一轮的旧行。
    $file = Get-ChildItem $LogDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $file) { return @() }
    $all = @(Get-Content $file.FullName -Encoding UTF8)
    if ($all.Count -le $script:LogOffset) { return @() }
    return $all[$script:LogOffset..($all.Count - 1)]
}

function Reset-SmLogCursor {
    $file = Get-ChildItem $LogDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $script:LogOffset = if ($file) { @(Get-Content $file.FullName -Encoding UTF8).Count } else { 0 }
}

function Wait-Log {
    param([string]$Pattern, [int]$TimeoutSec = 25)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        $hit = @(Get-SmLog | Where-Object { $_ -match $Pattern })
        if ($hit.Count -gt 0) { return $hit[$hit.Count - 1] }
        Start-Sleep -Milliseconds 400
    }
    return $null
}

# 自检日志里的 JSON 是 WebView2 返回的「JSON 编码过的字符串」，需要解两次。
function ConvertFrom-SmJsonLog {
    param([string]$Line)
    if (-not $Line) { return $null }
    $text = ($Line -split '：', 2)[-1].Trim()
    try {
        $outer = $text | ConvertFrom-Json
        if ($outer -is [string]) { return ($outer | ConvertFrom-Json) }
        return $outer
    }
    catch {
        return $null
    }
}

function Stop-SmApp {
    # **只杀主实例**：看门狗子进程（--cursor-guard）也是 ScreenMate.App，按镜像名一刀切会把它一起杀掉
    # → 主进程被强杀时没人还原显示布局（2026-12-10 真机踩到：副屏停在「无接缝」位置回不来）。
    Get-CimInstance Win32_Process -Filter "Name = 'ScreenMate.App.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -notlike '*--cursor-guard*' } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }

    # 等看门狗把光标与显示布局还原完（它等主进程句柄结束 → 立刻还原）。
    Start-Sleep -Milliseconds 2500

    # 兜底：看门狗没起来 / 也被杀了 → 用还原记录再还原一次（幂等）。
    if (Test-Path (Join-Path $LogDir 'seam-restore.bin')) {
        Write-Host '  （发现显示布局还原记录 → 兜底还原一次）'
        & $AppExe --seam-restore | Out-Null
    }
}

function Start-SmApp {
    param([string[]]$Arguments = @())
    # 回归断言依赖「仪表盘自检 / 数据桥自检 / 视频帧率」这些诊断输出，
    # 而诊断能力默认关闭（docs/design/15 §P1-2）→ 这里强制带上 --diagnostics。
    $all = @('--diagnostics') + $Arguments
    return Start-Process -FilePath $AppExe -ArgumentList $all -PassThru
}

# 启动一个全新的实例：先停旧实例、把日志游标归零（只认本次启动的日志），再等它真正起来。
function Start-SmAppFresh {
    param([string[]]$Arguments = @())
    Stop-SmApp
    Reset-SmLogCursor
    $all = @('--diagnostics') + $Arguments
    $proc = Start-Process -FilePath $AppExe -ArgumentList $all -PassThru
    $line = Wait-Log 'ScreenMate 启动' 15
    return [pscustomobject]@{ Proc = $proc; Started = ($null -ne $line); Line = $line }
}

function Backup-Settings {
    if (Test-Path $SettingsFile) {
        Copy-Item $SettingsFile $SettingsBackup -Force
        return $true
    }
    return $false
}

function Restore-Settings {
    if (Test-Path $SettingsBackup) {
        Move-Item $SettingsBackup $SettingsFile -Force
    }
}

function Get-SmSetting([string]$Name, $Default = '') {
    if (-not (Test-Path $SettingsFile)) { return $Default }
    try {
        $existing = Get-Content $SettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
        $prop = $existing.PSObject.Properties[$Name]
        if ($null -eq $prop) { return $Default }
        return $prop.Value
    }
    catch { return $Default }
}

function Set-SmSetting {
    param([hashtable]$Values)
    $json = [ordered]@{}
    if (Test-Path $SettingsFile) {
        $existing = Get-Content $SettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($prop in $existing.PSObject.Properties) { $json[$prop.Name] = $prop.Value }
    }
    foreach ($key in $Values.Keys) { $json[$key] = $Values[$key] }
    ($json | ConvertTo-Json -Depth 6) | Set-Content $SettingsFile -Encoding UTF8
}

function Set-Wallpaper {
    param([string]$Path)
    Set-SmSetting @{ WallpaperPath = $Path }
}

function Set-HostedApp {
    param([bool]$Enabled, [string]$ProcessName, [string]$Title, [string]$Placement)
    Set-SmSetting @{ HostedApp = [pscustomobject]@{
            Enabled     = $Enabled
            ProcessName = $ProcessName
            Title       = $Title
            Placement   = $Placement
        } }
}

function Send-EmergencyHotkey {
    [SmNative]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)   # VK_CONTROL down
    [SmNative]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)   # VK_MENU down
    [SmNative]::keybd_event(0x4D, 0, 0, [UIntPtr]::Zero)   # 'M' down
    Start-Sleep -Milliseconds 80
    [SmNative]::keybd_event(0x4D, 0, 2, [UIntPtr]::Zero)
    [SmNative]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    [SmNative]::keybd_event(0x11, 0, 2, [UIntPtr]::Zero)
}

function Get-NotepadWindow {
    $windows = Get-SmWindows -ProcessName 'Notepad'
    $candidates = @($windows | Where-Object { $_.Visible -and -not $_.Minimized -and $_.Width -gt 100 })
    return ($candidates | Sort-Object -Property @{ Expression = { $_.Width * $_.Height }; Descending = $true } | Select-Object -First 1)
}

function Get-ContainerWindow {
    $windows = @(Get-SmWindows -ProcessName 'ScreenMate.App')
    # 排除 WPF 的隐藏消息窗口（它们摆在 -32000,-32000）
    return ($windows | Where-Object { $_.Visible -and $_.Class -like 'HwndWrapper*' -and $_.X -gt -30000 } |
        Sort-Object -Property @{ Expression = { $_.Width * $_.Height }; Descending = $true } | Select-Object -First 1)
}

function Format-Rect {
    param($Rect)
    if ($null -eq $Rect) { return 'null' }
    return "$($Rect.X),$($Rect.Y) $($Rect.Width)x$($Rect.Height)"
}

function Write-Report {
    param([string]$Name)
    New-Item -ItemType Directory -Force -Path $ReportDir | Out-Null
    $path = Join-Path $ReportDir "$Name.md"
    if (Test-Path $path) {
        # 同一天重跑同一个阶段：不覆盖上一份（那也是一份记录），改带时间戳。
        $path = Join-Path $ReportDir ("{0}-{1}.md" -f $Name, (Get-Date -Format 'HHmm'))
    }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("# 回归结果：$Name")
    $lines.Add("")
    $lines.Add("时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
    $lines.Add("")
    $lines.Add("| 项目 | 期望 | 实测 | 结论 | 备注 |")
    $lines.Add("| --- | --- | --- | --- | --- |")
    foreach ($r in $script:Results) {
        $lines.Add("| $($r.项目) | $($r.期望) | $($r.实测) | $($r.结论) | $($r.备注) |")
    }
    Set-Content -Path $path -Value ($lines -join "`n") -Encoding UTF8
    Write-Host ""
    Write-Host "报告已写出：$path" -ForegroundColor Cyan
    Update-RunReadme -Name $Name -ReportPath $path
}

<#
.SYNOPSIS
    维护当次运行目录里的 README.md（每个阶段跑完调一次）。
.DESCRIPTION
    两种情况：
    - 还没有 README → 自动生成一份（带标记行），列出本阶段通过/失败/信息条数；
    - 已有 README 且带自动标记 → 追加一行；
    - 已有 README 但是人写的（无标记）→ 不动（人写的结论优先）。
#>
function Update-RunReadme {
    param([string]$Name, [string]$ReportPath)

    $readme = Join-Path $ReportDir 'README.md'
    $marker = '<!-- auto-generated by real-screen-regression.ps1 -->'
    $pass = @($script:Results | Where-Object { $_.结论 -eq '通过' }).Count
    $fail = @($script:Results | Where-Object { $_.结论 -eq '失败' }).Count
    $info = @($script:Results | Where-Object { $_.结论 -eq '信息' }).Count
    $row = "| $Name | 通过 $pass / 失败 $fail / 信息 $info | [$(Split-Path -Leaf $ReportPath)]($(Split-Path -Leaf $ReportPath)) |"

    if (-not (Test-Path $readme)) {
        $lines = @(
            "# 回归运行：$(Get-Date -Format 'yyyy-MM-dd')",
            '',
            $marker,
            '',
            '> 本文件由 `tools/regression/real-screen-regression.ps1` 自动维护（每个阶段跑完追加一行）。',
            '> 手写结论与环境说明可以直接加在下面 —— 一旦你手改过本文件（去掉上面的标记行），脚本就不再动它。',
            '',
            '| 阶段 | 结果 | 报告 |',
            '| --- | --- | --- |',
            $row
        )
        Set-Content -Path $readme -Value ($lines -join "`n") -Encoding UTF8
        Write-Host "已生成运行汇总：$readme" -ForegroundColor DarkGray
        return
    }

    $existing = Get-Content $readme -Raw -Encoding UTF8
    if ($existing -notmatch [regex]::Escape($marker)) {
        Write-Host '（本次运行目录的 README 是手写的，脚本不修改它）' -ForegroundColor DarkGray
        return
    }

    Add-Content -Path $readme -Value $row -Encoding UTF8
}

# ── 阶段：basic ─────────────────────────────────────────────────────────────
function Invoke-BasicPhase {
    Write-Host "=== 阶段 basic：接管闭环真机回归 ===" -ForegroundColor Cyan
    Stop-SmApp
    Reset-SmLogCursor
    Backup-Settings | Out-Null

    # 测试素材自给自足（.pi/ 会被清，脚本不能依赖手工准备的素材）
    $hasVideoAsset = Ensure-TestAssets

    $displays = Get-SmDisplays
    $primary = $displays | Where-Object { $_.IsPrimary } | Select-Object -First 1
    $secondary = $displays | Where-Object { -not $_.IsPrimary } | Select-Object -First 1
    if (-not $secondary) {
        Add-Result '副屏存在' '至少 1 块副屏' '未枚举到副屏' $false
        return
    }
    Write-Host "主屏：$($primary.Id) $(Format-Rect $primary)  副屏：$($secondary.Id) $(Format-Rect $secondary)"

    # ── 子场景 1：图片壁纸 ────────────────────────────────────────────────
    Set-Wallpaper $ImageWallpaper
    $app = Start-SmAppFresh @('--takeover')
    Add-Result '应用启动（图片壁纸）' '日志出现「ScreenMate 启动」' $(if ($app.Started) { '已出现' } else { '未出现' }) $app.Started
    $entered = Wait-Log '接管已启用' 25
    Add-Result '接管启动' '日志出现「接管已启用」' $(if ($entered) { '已出现' } else { '未出现' }) ([bool]$entered)
    if (-not $entered) {
        Get-SmLog 60 | ForEach-Object { Write-Host "  | $_" -ForegroundColor DarkGray }
        return
    }
    Start-Sleep -Seconds 4

    # 无接缝布局（docs/design/37）：接管期间副屏会被挪到与主屏**不共享任何边**的位置，
    # 所以期望值必须以「挪动后」重新枚举的结果为准（否则容器覆盖 / 窗口守卫两条会误报 FAIL；
    # 2026-12-10 真机踩到）。
    $secondaryAfter = Get-SmDisplays | Where-Object { -not $_.IsPrimary } | Select-Object -First 1
    if ($secondaryAfter -and ($secondaryAfter.X -ne $secondary.X -or $secondaryAfter.Y -ne $secondary.Y)) {
        Add-Result '无接缝布局（信息）' (Format-Rect $secondary) (Format-Rect $secondaryAfter) $true `
            '接管期间把副屏挪到与主屏不共享边（不写数据库，重启即恢复）；后续期望以挪动后的位置为准' -Info
        $secondary = $secondaryAfter
    }

    # 容器窗口是否精确覆盖副屏
    $container = Get-ContainerWindow
    if ($container) {
        $hit = ($container.X -eq $secondary.X -and $container.Y -eq $secondary.Y -and
        $container.Width -eq $secondary.Width -and $container.Height -eq $secondary.Height)
        Add-Result '容器覆盖副屏' (Format-Rect $secondary) (Format-Rect $container) $hit '物理像素精确相等'
    }
    else {
        Add-Result '容器覆盖副屏' (Format-Rect $secondary) '未找到容器窗口' $false
    }
    Add-Result '容器置顶' 'TopMost=True' $(if ($container) { $container.TopMost } else { 'n/a' }) ([bool]($container -and $container.TopMost))

    # 仪表盘自检
    $selfCheck = Wait-Log '仪表盘自检（延迟）' 20
    if (-not $selfCheck) { $selfCheck = Wait-Log '仪表盘自检：' 5 }
    $data = ConvertFrom-SmJsonLog $selfCheck
    if ($data) {
        Add-Result '仪表盘插件渲染' 'plugins > 0' "plugins=$($data.plugins)" ([int]$data.plugins -gt 0)
        Add-Result '时钟插件走字' 'clock 非空' "clock=$($data.clock)" (-not [string]::IsNullOrWhiteSpace($data.clock))
        Add-Result '壁纸层有内容' '非 none' "wallpaper=$($data.wallpaper)" ($data.wallpaper -ne 'none') '图片壁纸'
    }
    else {
        Add-Result '仪表盘自检可解析' 'JSON' $(if ($selfCheck) { $selfCheck } else { '日志无自检行' }) $false
    }

    $bridge = Wait-Log '数据桥自检' 5
    $bridgeData = ConvertFrom-SmJsonLog $bridge
    Add-Result '数据桥往返' 'state=ok' $(if ($bridgeData) { "state=$($bridgeData.state)" } else { '无数据' }) ([bool]($bridgeData -and $bridgeData.state -eq 'ok'))

    # 光标裁剪
    # 期望不能写死「== 主屏矩形」：v1.5.1 起有三种边界模式（docs/design/21）——
    #   精确   = 裁剪 = 完整主屏
    #   保守   = 与副屏相邻的边按光标墨迹宽度内缩
    #   智能   = 接缝裁剪位图 + 位置不变式（热点可达边缘，差 2~3px）
    # 硬要求只有一条：**裁剪矩形必须在主屏内**（不能越界，也不能完全没有）。
    $clip = Get-SmClipRect
    $mode = [string](Get-SmSetting 'CursorBoundaryMode' 'unknown')
    $clipInside = $clip -and
        $clip.X -ge $primary.X -and $clip.Y -ge $primary.Y -and
        ($clip.X + $clip.Width) -le ($primary.X + $primary.Width) -and
        ($clip.Y + $clip.Height) -le ($primary.Y + $primary.Height)
    $shrinkRight = $(if ($clip) { $primary.Width - $clip.Width } else { 0 })
    $shrinkBottom = $(if ($clip) { $primary.Height - $clip.Height } else { 0 })
    Add-Result '光标裁剪在主屏内' "主屏内（模式 $mode）" (Format-Rect $clip) $clipInside `
        "右边内缩 ${shrinkRight}px / 下边内缩 ${shrinkBottom}px（保守/智能会内缩一个光标宽度）"
    Add-Result '光标裁剪范围（信息）' $(Format-Rect $primary) (Format-Rect $clip) `
        ($clip -and $clip.X -eq $primary.X -and $clip.Y -eq $primary.Y -and
         $clip.Width -eq $primary.Width -and $clip.Height -eq $primary.Height) `
        '不内缩 = 精确/智能（热点可达边缘）；内缩 = 保守，或智能退化为保守' -Info

    # 窗口守卫：把记事本拖到副屏 → 应被搬回主屏。
    # 不变量是「逻辑尺寸不变」（用户在屏幕上看到的相对大小）：物理尺寸随目标屏 DPI 按比例变，
    # 这正是 Windows 自己拖窗口跨缩放屏时的行为（实测：副屏 400x300@96dpi → 主屏 800x600@192dpi）。
    # 副屏上的尺寸从应用日志里读（守卫搬移时自己记了一行），避免和 500ms 的扫描周期抢时序。
    $note = Start-Process -FilePath 'notepad.exe' -PassThru
    Start-Sleep -Seconds 2
    $noteWin = Get-NotepadWindow
    if ($noteWin) {
        $before = $noteWin
        $targetX = $secondary.X + 200
        $targetY = $secondary.Y + 100
        $expectX = $primary.X + 200
        [void][SmNative]::SetWindowPos($noteWin.Handle, [IntPtr]::Zero, $targetX, $targetY, 800, 600,
        [SmNative]::SWP_NOZORDER -bor [SmNative]::SWP_NOACTIVATE)

        # 只匹配前缀：落点坐标由应用自己算（无接缝布局下副屏位置变了，写死期望坐标会匹配不到；
        # 2026-12-10 真机踩到）。搬没搬回由下面的位置断言负责。
        $moveLine = Wait-Log '窗口守卫：已把越界窗口搬回主屏（' 10
        Start-Sleep -Milliseconds 300
        $after = Get-NotepadWindow
        $movedBack = $after -and $after.X -lt $secondary.X
        Add-Result '窗口守卫搬回' "X < $($secondary.X)（期望 ≈$expectX）" (Format-Rect $after) $movedBack "拖走前：$(Format-Rect $before)"

        # 日志格式：窗口守卫：已把越界窗口搬回主屏（3080,481 400x300@96dpi → 200,481）
        $logicalBefore = 0.0
        $rawBefore = ''
        # 坐标可能是负数（无接缝布局把副屏挪到主屏上方 → 越界窗口的 y 为负；2026-12-10 真机踩到）
        if ($moveLine -match '（(-?\d+),(-?\d+) (\d+)x(\d+)@(\d+)dpi') {
            $rawBefore = "$($Matches[3])x$($Matches[4])@$($Matches[5])dpi"
            $logicalBefore = [double]$Matches[3] * 96.0 / [double]$Matches[5]
        }

        if ($after -and $logicalBefore -gt 0) {
            $dpiAfter = [SmNative]::GetDpiForWindow($after.Handle)
            $logicalAfter = [Math]::Round($after.Width * 96.0 / [Math]::Max($dpiAfter, 1))
            $same = [Math]::Abs($logicalAfter - $logicalBefore) -le [Math]::Max(4, $logicalBefore * 0.02)
            Add-Result '窗口守卫不改窗口逻辑尺寸' "逻辑宽 ≈ $([Math]::Round($logicalBefore))" `
                "逻辑宽 $logicalAfter（副屏时 $rawBefore → 主屏 $($after.Width)x$($after.Height)@${dpiAfter}dpi）" $same `
                '跨缩放屏时物理尺寸按 DPI 比例变化属正常行为'
        }
        else {
            Add-Result '窗口守卫不改窗口逻辑尺寸' '日志里拿到搬移前尺寸' $(if ($moveLine) { $moveLine } else { '没拿到守卫日志' }) $false
        }
    }
    else {
        Add-Result '窗口守卫搬回' '记事本窗口可枚举' '未找到' $false
    }

    # 外部程序解除裁剪 → 看门狗是否重申回来；重复多轮，量出「最坏暴露窗口」
    # （光标能跑到副屏的最长时间 = 看门狗间隔）。
    $maxExposure = 0.0
    $releasedSeen = $false
    $deadline = (Get-Date).AddSeconds(5)
    while ((Get-Date) -lt $deadline) {
        [void](Set-SmClipToDesktop)
        $t0 = Get-Date
        $now = Get-SmClipRect
        if ($null -eq $now -or $now.Width -eq (Get-SmVirtualScreen).Width) { $releasedSeen = $true }
        while ((Get-Date) -lt $deadline) {
            $now = Get-SmClipRect
            if ($now -and $now.X -eq $primary.X -and $now.Width -eq $primary.Width) { break }
            Start-Sleep -Milliseconds 20
        }
        $exposure = ((Get-Date) - $t0).TotalSeconds
        if ($exposure -gt $maxExposure) { $maxExposure = $exposure }
        Start-Sleep -Milliseconds 100
    }
    $maxExposure = [Math]::Round($maxExposure, 2)
    Add-Result '外部解除裁剪后看门狗重申' '裁剪自动恢复' "解除生效=$releasedSeen，最坏暴露窗口≈${maxExposure}s" $releasedSeen `
        "暴露窗口 ≈ 看门狗间隔（当前 250ms）"

    # 光标硬约束：裁剪被外部解除后，光标即使被放到副屏，也必须被拉回主屏边界内。
    # （16ms 硬约束循环；docs/design/10-takeover-robustness.md §2.1）
    [void](Set-SmClipToDesktop)
    Start-Sleep -Milliseconds 50
    $escapeX = $primary.X + $primary.Width + 120
    $escapeY = $primary.Y + 100
    [void][SmNative]::SetCursorPos($escapeX, $escapeY)
    $pulledBack = $false
    $pullMs = 0
    $t1 = Get-Date
    while (((Get-Date) - $t1).TotalSeconds -lt 2) {
        $pt = New-Object SmNative+POINT
        [void][SmNative]::GetCursorPos([ref]$pt)
        if ($pt.X -lt $primary.X + $primary.Width) {
            $pulledBack = $true
            $pullMs = [Math]::Round(((Get-Date) - $t1).TotalMilliseconds, 1)
            break
        }
        Start-Sleep -Milliseconds 5
    }
    Add-Result '光标硬约束（越界拉回）' '光标被拉回主屏边界内' "拉回耗时≈${pullMs}ms（放到副屏 x=$escapeX）" $pulledBack `
        '裁剪被外部解除时，光标不能停留在副屏上'

    # 紧急恢复热键
    Send-EmergencyHotkey
    $reset = Wait-Log '已执行紧急恢复' 10
    Add-Result '紧急恢复热键' '日志出现「已执行紧急恢复」' $(if ($reset) { '已出现' } else { '未出现' }) ($null -ne $reset)

    Start-Sleep -Seconds 1
    Add-Result '紧急恢复后解除裁剪' '无裁剪' (Format-Rect (Get-SmClipRect)) (Test-SmClipReleased)

    # 容器撤下（排除 WPF 隐藏消息窗口：它们摆在 -32000,-32000，不算可见容器）
    $stillVisible = @(Get-SmWindows -ProcessName 'ScreenMate.App' |
        Where-Object { $_.Visible -and $_.Class -like 'HwndWrapper*' -and $_.X -gt -30000 })
    $detail = ($stillVisible | ForEach-Object { "[$($_.Class)] '$($_.Title)' $(Format-Rect $_)" }) -join '; '
    Add-Result '退出后容器撤下' '无可见容器' "可见容器数=$($stillVisible.Count) $detail" ($stillVisible.Count -eq 0)

    Get-Process -Name 'Notepad' -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Force }

    # ── 子场景 2：视频壁纸 + 帧率 ─────────────────────────────────────────
    if (-not $hasVideoAsset) {
        Add-Skip '应用启动（视频壁纸）' '日志出现「ScreenMate 启动」' '没有视频素材（需 ffmpeg）'
        Add-Skip '视频壁纸：接管启动' '日志出现「接管已启用」' '没有视频素材（需 ffmpeg）'
        Add-Skip '视频壁纸层在播' 'wallpaper=video:playing' '没有视频素材（需 ffmpeg）'
        Add-Skip '视频呈现帧率（真副屏）' '拿到帧率' '没有视频素材（需 ffmpeg）'
        Stop-SmApp
        Restore-Settings
        return
    }
    Set-Wallpaper $VideoWallpaper
    $app2 = Start-SmAppFresh @('--takeover')
    Add-Result '应用启动（视频壁纸）' '日志出现「ScreenMate 启动」' $(if ($app2.Started) { '已出现' } else { '未出现' }) $app2.Started
    $entered2 = Wait-Log '接管已启用' 25
    Add-Result '视频壁纸：接管启动' '日志出现「接管已启用」' $(if ($entered2) { '已出现' } else { '未出现' }) ([bool]$entered2)
    if ($entered2) {
        $videoCheck = Wait-Log '仪表盘自检（延迟）' 25
        $videoData = ConvertFrom-SmJsonLog $videoCheck
        Add-Result '视频壁纸层在播' 'wallpaper=video:playing' $(if ($videoData) { $videoData.wallpaper } else { '无数据' }) `
            ([bool]($videoData -and $videoData.wallpaper -like 'video:playing*'))

        $fpsLine = Wait-Log '视频壁纸帧率' 25
        $fpsData = ConvertFrom-SmJsonLog $fpsLine
        if ($fpsData -and $fpsData.state -eq 'ok') {
            Add-Result '视频呈现帧率（真副屏）' '≥ 24 fps' "$($fpsData.fps) fps（$($fpsData.width)x$($fpsData.height)）" ([double]$fpsData.fps -ge 24)
        }
        else {
            Add-Result '视频呈现帧率（真副屏）' '拿到帧率' $(if ($fpsLine) { $fpsLine } else { '无帧率日志' }) $false
        }
    }
    Stop-SmApp
    Restore-Settings
}

# ── 阶段：hosted ────────────────────────────────────────────────────────────
function Invoke-HostedPhase {
    Write-Host "=== 阶段 hosted：宿主应用窗口搬运 / 还原 ===" -ForegroundColor Cyan
    Stop-SmApp
    Reset-SmLogCursor
    Backup-Settings | Out-Null
    Set-HostedApp -Enabled $true -ProcessName 'Notepad' -Title '' -Placement 'LeftHalf'

    $displays = Get-SmDisplays
    $primary = $displays | Where-Object { $_.IsPrimary } | Select-Object -First 1
    $secondary = $displays | Where-Object { -not $_.IsPrimary } | Select-Object -First 1

    $note = Start-Process -FilePath 'notepad.exe' -PassThru
    Start-Sleep -Seconds 2
    $origin = Get-NotepadWindow
    Add-Result '记事本窗口存在' '可见顶层窗口' (Format-Rect $origin) ($null -ne $origin)

    $app = Start-SmApp @('--takeover')
    $hosted = Wait-Log '已托管窗口' 20
    Add-Result '宿主窗口被托管' '日志出现「已托管窗口」' $(if ($hosted) { '已出现' } else { '未出现' }) ($null -ne $hosted)

    Start-Sleep -Seconds 2
    $now = Get-NotepadWindow
    $expect = [pscustomobject]@{
        X      = $secondary.X
        Y      = $secondary.Y
        Width  = [int]($secondary.Width / 2)
        Height = $secondary.Height
    }
    $hit = $now -and $now.X -eq $expect.X -and $now.Y -eq $expect.Y -and
    $now.Width -eq $expect.Width -and $now.Height -eq $expect.Height
    Add-Result '托管窗口落到副屏左半' (Format-Rect $expect) (Format-Rect $now) $hit
    Add-Result '托管窗口置顶' 'TopMost=True' $(if ($now) { $now.TopMost } else { 'n/a' }) ([bool]($now -and $now.TopMost))

    # 退出接管 → 还原
    Send-EmergencyHotkey
    $reset = Wait-Log '已把托管窗口还原到原位置' 10
    Add-Result '退出接管触发还原' '日志出现还原提示' $(if ($reset) { '已出现' } else { '未出现' }) ($null -ne $reset)

    Start-Sleep -Seconds 1
    $restored = Get-NotepadWindow
    $samePos = $restored -and $origin -and $restored.X -eq $origin.X -and $restored.Y -eq $origin.Y -and
    $restored.Width -eq $origin.Width -and $restored.Height -eq $origin.Height
    Add-Result '托管窗口还原到原位' (Format-Rect $origin) (Format-Rect $restored) $samePos
    Add-Result '托管窗口退出 topmost 层' 'TopMost=False' $(if ($restored) { $restored.TopMost } else { 'n/a' }) ([bool]($restored -and -not $restored.TopMost))

    Get-Process -Name 'Notepad' -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Force }
    Stop-SmApp
    Restore-Settings
}

# ── 阶段：zorder（容器 z 序守护） ──────────────────────────────────────────
function Invoke-ZOrderPhase {
    Write-Host "=== 阶段 zorder：容器被盖住时能否自己重新置顶 ===" -ForegroundColor Cyan
    Stop-SmApp
    Reset-SmLogCursor
    Backup-Settings | Out-Null

    $app = Start-SmAppFresh @('--takeover')
    $entered = Wait-Log '接管已启用' 25
    Add-Result '接管启动' '日志出现「接管已启用」' $(if ($entered) { '已出现' } else { '未出现' }) ([bool]$entered)
    if (-not $entered) { return }
    Start-Sleep -Seconds 3

    # 造一个无标题的置顶窗口盖在副屏上：
    # 窗口守卫只搬「有标题」的窗口，所以它能一直压着容器，专门用来测 z 序守护。
    $helper = Join-Path $OutDir 'zorder-cover.ps1'
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    @'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
$f.Text = ''
$f.TopMost = $true
$f.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
$f.Location = New-Object System.Drawing.Point(3000, 500)
$f.Size = New-Object System.Drawing.Size(600, 400)
$f.BackColor = [System.Drawing.Color]::Red
$f.Show()
[System.Windows.Forms.Application]::Run($f)
'@ | Set-Content $helper -Encoding UTF8

    $cover = Start-Process -FilePath 'powershell' -ArgumentList '-NoProfile', '-STA', '-File', $helper -PassThru
    Start-Sleep -Seconds 2

    $all = Get-SmTopWindows
    $coverWin = $all | Where-Object { $_.Title -eq '' -and $_.Width -eq 600 -and $_.Height -eq 400 } | Select-Object -First 1
    $container = Get-ContainerWindow
    if (-not $coverWin -or -not $container) {
        Add-Result '造出盖住副屏的窗口' '找到无标题置顶窗' $(if ($coverWin) { '找到' } else { '未找到' }) $false
    }
    else {
        $before = [array]::IndexOf(@($all | ForEach-Object { $_.Handle }), $container.Handle)
        $coverIdx = [array]::IndexOf(@($all | ForEach-Object { $_.Handle }), $coverWin.Handle)
        $overlap = $coverWin.X -lt ($container.X + $container.Width) -and
        ($coverWin.X + $coverWin.Width) -gt $container.X -and
        $coverWin.Y -lt ($container.Y + $container.Height) -and
        ($coverWin.Y + $coverWin.Height) -gt $container.Y
        Add-Result '盖窗确实压在副屏上' '盖窗与容器区域相交' "盖窗 $(Format-Rect $coverWin) / 容器 $(Format-Rect $container)" $overlap "起始 z：容器=$before 盖窗=$coverIdx"
    }

    # 等 z 序守护（3s 一轮）把容器提回去。
    $raised = Wait-Log '副屏容器被其他窗口盖住' 20
    Add-Result 'z 序守护生效' '日志出现「已重新置顶」' $(if ($raised) { '已出现' } else { '未出现' }) ($null -ne $raised)

    Start-Sleep -Seconds 1
    $all2 = Get-SmTopWindows
    $container2 = Get-ContainerWindow
    $coverWin2 = $all2 | Where-Object { $_.Title -eq '' -and $_.Width -eq 600 -and $_.Height -eq 400 } | Select-Object -First 1
    if ($container2 -and $coverWin2) {
        $after = [array]::IndexOf(@($all2 | ForEach-Object { $_.Handle }), $container2.Handle)
        $coverIdx2 = [array]::IndexOf(@($all2 | ForEach-Object { $_.Handle }), $coverWin2.Handle)
        Add-Result '容器重新回到盖窗之上' '容器 z 序更小（更靠前）' "容器 z=$after, 盖窗 z=$coverIdx2" ($after -lt $coverIdx2)
    }
    else {
        Add-Result '容器重新回到盖窗之上' '两个窗口都在' '窗口缺失' $false
    }

    Stop-Process -Id $cover.Id -Force -ErrorAction SilentlyContinue
    Stop-SmApp
    Restore-Settings
}

# ── 阶段：interact（副屏交互模型探针） ─────────────────────────────────────
function Invoke-InteractPhase {
    Write-Host "=== 阶段 interact：解锁后的副屏交互到底能不能用 ===" -ForegroundColor Cyan
    Stop-SmApp
    Reset-SmLogCursor
    Backup-Settings | Out-Null

    $app = Start-SmAppFresh @('--takeover')
    $entered = Wait-Log '接管已启用' 25
    Add-Result '接管启动' '日志出现「接管已启用」' $(if ($entered) { '已出现' } else { '未出现' }) ([bool]$entered)
    if (-not $entered) { return }
    Start-Sleep -Seconds 3

    $displays = Get-SmDisplays
    $primary = $displays | Where-Object { $_.IsPrimary } | Select-Object -First 1
    $secondary = $displays | Where-Object { -not $_.IsPrimary } | Select-Object -First 1
    $targetX = $secondary.X + 300
    $targetY = $secondary.Y + 200

    # ① 锁定态：光标根本到不了副屏
    [void][SmNative]::SetCursorPos($targetX, $targetY)
    Start-Sleep -Milliseconds 200
    $p = New-Object SmNative+POINT
    [void][SmNative]::GetCursorPos([ref]$p)
    $lockedOnSecondary = $p.X -ge $secondary.X
    Add-Result '锁定态光标到不了副屏' "光标 X < $($secondary.X)" "$($p.X),$($p.Y)" (-not $lockedOnSecondary) '光标被裁在主屏内'

    # ② 按住 Alt 解锁 → 光标能过去
    [SmNative]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)   # VK_MENU down
    Start-Sleep -Milliseconds 300
    [void][SmNative]::SetCursorPos($targetX, $targetY)
    Start-Sleep -Milliseconds 200
    [void][SmNative]::GetCursorPos([ref]$p)
    $unlockedOk = $p.X -ge $secondary.X -and $p.Y -ge $secondary.Y
    Add-Result '按住 Alt 后光标能到副屏' "光标 ≥ $($secondary.X),$($secondary.Y)" "$($p.X),$($p.Y)" $unlockedOk '解锁 = 释放裁剪'

    # ③ 解锁态在副屏上点击 → 落点窗口应在副屏
    [SmNative]::mouse_event([SmNative]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    [SmNative]::mouse_event([SmNative]::MOUSEEVENTF_LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    $fg = [SmNative]::GetForegroundWindow()
    $fgRect = New-Object SmNative+RECT
    [void][SmNative]::GetWindowRect($fg, [ref]$fgRect)
    $fgOnSecondary = $fgRect.Left -ge $secondary.X -and $fgRect.Top -ge $secondary.Y
    Add-Result '解锁态点击落在副屏' '前台窗口在副屏区域内' "前台窗口 ($($fgRect.Left),$($fgRect.Top)) $($fgRect.Right - $fgRect.Left)x$($fgRect.Bottom - $fgRect.Top)" $fgOnSecondary

    # ④ 修复后的行为：鼠标还按着时松开 Alt → 光标留在副屏（不裁回），松手后才裁回
    [SmNative]::mouse_event([SmNative]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 200
    [SmNative]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)   # 按住鼠标的同时松开 Alt
    Start-Sleep -Milliseconds 500
    [void][SmNative]::GetCursorPos([ref]$p)
    $stayedOnSecondary = $p.X -ge $secondary.X
    Add-Result '鼠标按住时松开 Alt 不裁回' "光标仍 ≥ $($secondary.X)" "$($p.X),$($p.Y)" $stayedOnSecondary '防误触：点击不会落到主屏'

    [SmNative]::mouse_event([SmNative]::MOUSEEVENTF_LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 600
    [void][SmNative]::GetCursorPos([ref]$p)
    Add-Result '松开鼠标后裁回主屏' "光标 X < $($secondary.X)" "$($p.X),$($p.Y)" ($p.X -lt $secondary.X) '鼠标松开即恢复假象'

    # ⑤ 固有边界：Alt 已松开（鼠标未按）时点击 → 点击落到主屏（用户自己没按着 Alt 就不该指望能操作副屏）
    [SmNative]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
    [void][SmNative]::SetCursorPos($targetX, $targetY)
    Start-Sleep -Milliseconds 200
    [SmNative]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)   # 先松开 Alt
    Start-Sleep -Milliseconds 400
    [void][SmNative]::GetCursorPos([ref]$p)
    $cursorBack = "$($p.X),$($p.Y)"
    [SmNative]::mouse_event([SmNative]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    [SmNative]::mouse_event([SmNative]::MOUSEEVENTF_LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    $fg2 = [SmNative]::GetForegroundWindow()
    $fgRect2 = New-Object SmNative+RECT
    [void][SmNative]::GetWindowRect($fg2, [ref]$fgRect2)
    $fg2OnSecondary = $fgRect2.Left -ge $secondary.X -and $fgRect2.Top -ge $secondary.Y
    Add-Result '未按 Alt 时点击落到主屏（固有边界）' '前台窗口不在副屏' "光标=$cursorBack，前台窗口 ($($fgRect2.Left),$($fgRect2.Top))" (-not $fg2OnSecondary) '未按住 Alt 就不能操作副屏'

    Stop-SmApp
    Restore-Settings
}

# ── 阶段：hotplug-watch（后台长等：拔线 → 插线，一次跑完） ──────────────────
function Invoke-HotplugWatchPhase {
    Write-Host "=== 阶段 hotplug-watch：等待拔线 → 插线 ===" -ForegroundColor Cyan
    $app = Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $app) {
        Write-Host '应用未在运行，正在启动并接管……' -ForegroundColor Yellow
        $started = Start-SmAppFresh @('--takeover')
        if (-not $started.Started) {
            Write-Host '应用启动失败。' -ForegroundColor Red
            return
        }
    }

    Reset-SmLogCursor
    Write-Host '>>> 请现在拔掉副屏线缆（等 5 秒后再插回）。本阶段最多等 8 分钟。' -ForegroundColor Yellow

    $lost = Wait-Log '副屏断开' 240
    Add-Result '拔屏触发降级' '日志出现「副屏断开」' $(if ($lost) { '已出现' } else { '未出现' }) ($null -ne $lost)

    Start-Sleep -Seconds 1
    Add-Result '降级后解除裁剪' '无裁剪' (Format-Rect (Get-SmClipRect)) (Test-SmClipReleased)

    $visible = @(Get-SmWindows -ProcessName 'ScreenMate.App' |
        Where-Object { $_.Visible -and $_.Class -like 'HwndWrapper*' -and $_.X -gt -30000 })
    Add-Result '降级后容器撤下' '无可见容器' "可见容器数=$($visible.Count)" ($visible.Count -eq 0)

    $restored = Wait-Log '副屏已恢复' 240
    Add-Result '插屏触发自动恢复' '日志出现「副屏已恢复」' $(if ($restored) { '已出现' } else { '未出现' }) ($null -ne $restored)

    Start-Sleep -Seconds 3
    # 副屏插回来后系统可能还要几秒才认它，这里轮询等它出现。
    $displays = @()
    $secondary = $null
    $primary = $null
    for ($i = 0; $i -lt 30; $i++) {
        $displays = Get-SmDisplays
        $secondary = $displays | Where-Object { -not $_.IsPrimary } | Select-Object -First 1
        $primary = $displays | Where-Object { $_.IsPrimary } | Select-Object -First 1
        if ($secondary) { break }
        Start-Sleep -Seconds 1
    }
    $container = Get-ContainerWindow
    $hit = $container -and $secondary -and $container.X -eq $secondary.X -and $container.Y -eq $secondary.Y -and
    $container.Width -eq $secondary.Width -and $container.Height -eq $secondary.Height
    Add-Result '恢复后容器仍精确覆盖副屏' (Format-Rect $secondary) (Format-Rect $container) $hit

    $clip = Get-SmClipRect
    $clipPass = $clip -and $primary -and $clip.X -eq $primary.X -and $clip.Y -eq $primary.Y -and
    $clip.Width -eq $primary.Width -and $clip.Height -eq $primary.Height
    Add-Result '恢复后裁剪重新生效' (Format-Rect $primary) (Format-Rect $clip) $clipPass

    Write-Report -Name 'phase-hotplug-watch'
}

# ── 阶段：hotplug（拆成拔线 / 插线两步，便于非交互执行） ────────────────────
function Invoke-HotplugUnplugPhase {
    Write-Host "=== 阶段 hotplug-unplug：请现在拔掉副屏线缆 ===" -ForegroundColor Cyan
    Stop-SmApp
    Reset-SmLogCursor
    Backup-Settings | Out-Null

    $app = Start-SmAppFresh @('--takeover')
    $entered = Wait-Log '接管已启用' 25
    Add-Result '接管启动' '日志出现「接管已启用」' $(if ($entered) { '已出现' } else { '未出现' }) ([bool]$entered)
    if (-not $entered) { return }

    Write-Host ''
    Write-Host '>>> 请现在拔掉副屏的线缆（HDMI/DP）。脚本会等 120 秒。' -ForegroundColor Yellow
    $lost = Wait-Log '副屏断开' 120
    Add-Result '拔屏触发降级' '日志出现「副屏断开」' $(if ($lost) { '已出现' } else { '未出现' }) ($null -ne $lost)

    Start-Sleep -Seconds 1
    Add-Result '降级后解除裁剪' '无裁剪' (Format-Rect (Get-SmClipRect)) (Test-SmClipReleased)

    $visible = @(Get-SmWindows -ProcessName 'ScreenMate.App' |
        Where-Object { $_.Visible -and $_.Class -like 'HwndWrapper*' -and $_.X -gt -30000 })
    Add-Result '降级后容器撤下' '无可见容器' "可见容器数=$($visible.Count)" ($visible.Count -eq 0)

    Write-Host '应用保持运行，接下来跑 hotplug-replug 阶段。' -ForegroundColor Cyan
}

function Invoke-HotplugReplugPhase {
    Write-Host "=== 阶段 hotplug-replug：请现在插回副屏线缆 ===" -ForegroundColor Cyan
    Reset-SmLogCursor

    Write-Host ''
    Write-Host '>>> 请现在插回副屏线缆。脚本会等 120 秒。' -ForegroundColor Yellow
    $restored = Wait-Log '副屏已恢复' 120
    Add-Result '插屏触发自动恢复' '日志出现「副屏已恢复」' $(if ($restored) { '已出现' } else { '未出现' }) ($null -ne $restored)

    Start-Sleep -Seconds 2
    $displays = Get-SmDisplays
    $secondary = $displays | Where-Object { -not $_.IsPrimary } | Select-Object -First 1
    $container = Get-ContainerWindow
    $hit = $container -and $secondary -and $container.X -eq $secondary.X -and $container.Y -eq $secondary.Y -and
    $container.Width -eq $secondary.Width -and $container.Height -eq $secondary.Height
    Add-Result '恢复后容器仍精确覆盖副屏' (Format-Rect $secondary) (Format-Rect $container) $hit

    $clip = Get-SmClipRect
    $clipPass = $clip -and $secondary -and $clip.X -eq 0 -and $clip.Width -eq (Get-SmDisplays | Where-Object { $_.IsPrimary } | Select-Object -First 1).Width
    Add-Result '恢复后裁剪重新生效' '裁剪到主屏' (Format-Rect $clip) $clipPass

    Stop-SmApp
    Restore-Settings
}

# ── 阶段：reset ─────────────────────────────────────────────────────────────
function Invoke-ResetPhase {
    Stop-SmApp
    Restore-Settings
    Write-Host '已停止 ScreenMate 并还原 settings.json。' -ForegroundColor Cyan
}

switch ($Phase) {
    'basic' { Invoke-BasicPhase }
    'hosted' { Invoke-HostedPhase }
    'hotplug-unplug' { Invoke-HotplugUnplugPhase }
    'hotplug-replug' { Invoke-HotplugReplugPhase }
    'hotplug-watch' { Invoke-HotplugWatchPhase }
    'zorder' { Invoke-ZOrderPhase }
    'interact' { Invoke-InteractPhase }
    'reset' { Invoke-ResetPhase }
}

if ($script:Results.Count -gt 0) {
    Write-Report -Name ("phase-" + $Phase)
}