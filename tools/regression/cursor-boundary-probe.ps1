# 光标边界探针：实测智能模式下裁剪矩形随「光标位置」怎么变。
#
# 背景（docs/design/21）：智能模式的裁剪矩形是**分段**的——
#   光标在接缝纵向带内 → 用内缩矩形（墨迹兜底）；带外（角落）→ 完整主屏矩形。
# 所以 GetClipCursor 的读数**依赖光标当前位置**：同一个功能，
# 光标停在 y=100（带外）读到 2880，停在 y=900（带内）读到 2834。
# 2026-12-03 的「回归差异」就是这么来的（不是功能回归）。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\cursor-boundary-probe.ps1
#   （需要 ScreenMate 在接管模式下运行；会临时移动鼠标，结束时还原位置）
param(
    [int]$PrimaryRight = 2880,
    [int]$BandY = 900,
    [int]$OutY = 100
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

if (-not ('CursorProbe' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CursorProbe {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetClipCursor(out RECT r);
    [DllImport("user32.dll")] public static extern bool ClipCursor(ref RECT r);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    static CursorProbe() { SetProcessDPIAware(); }
    public const uint MOVE = 0x0001;               // MOUSEEVENTF_MOVE
    public const uint VIRTUALDESK = 0x4000;        // 归一化坐标按**虚拟桌面**而不是主屏
    public const uint ABSOLUTE = 0x8000;           // dx/dy 是归一化绝对坐标
}
'@
    # DPI 感知：不加的话 GetClipCursor 返回的是逻辑像素（2880x1800 会被读成 1440x900），
    # 读数跟真机回归脚本（物理像素）对不上，没法比。
}

function Get-Clip {
    $r = New-Object CursorProbe+RECT
    [void][CursorProbe]::GetClipCursor([ref]$r)
    return "$($r.Left),$($r.Top) $($r.Right - $r.Left)x$($r.Bottom - $r.Top)  [right=$($r.Right)]"
}

function Move-To([int]$x, [int]$y) {
    # 用**带目标位置的绝对移动**（VIRTUALDESK 归一化）而不是 SetCursorPos / 零位移事件：
    # ① SetCursorPos 不产生输入事件 → 原始坐标追踪器收不到「用户想推过去」的意图；
    # ② mouse_event(MOVE,0,0) 是零位移事件 → 钩子看到的还是被钳住的位置。
    # 而接缝裁剪的深度推进恰恰靠「钩子看到越过边界的原始意图坐标」
    # （MousePositionTracker 的注释写明了这一点）。真机踩过：2026-12-03 探针前两版。
    $vx = [CursorProbe]::GetSystemMetrics(76)   # SM_XVIRTUALSCREEN
    $vy = [CursorProbe]::GetSystemMetrics(77)   # SM_YVIRTUALSCREEN
    $vw = [CursorProbe]::GetSystemMetrics(78)   # SM_CXVIRTUALSCREEN
    $vh = [CursorProbe]::GetSystemMetrics(79)   # SM_CYVIRTUALSCREEN
    $nx = [uint32][Math]::Round(($x - $vx) * 65535.0 / [Math]::Max(1, $vw - 1))
    $ny = [uint32][Math]::Round(($y - $vy) * 65535.0 / [Math]::Max(1, $vh - 1))
    [CursorProbe]::mouse_event(
        ([CursorProbe]::MOVE -bor [CursorProbe]::ABSOLUTE -bor [CursorProbe]::VIRTUALDESK),
        $nx, $ny, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 250
}

if (-not (Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue)) {
    throw 'ScreenMate 没在跑（需要接管模式）。先启动它。'
}

$orig = New-Object CursorProbe+POINT
[void][CursorProbe]::GetCursorPos([ref]$orig)
Write-Host "原鼠标位置：$($orig.X),$($orig.Y)（结束时还原）"
Write-Host ''

try {
    # ① 带外（角落区，y 远离副屏）：期望裁剪 = 完整主屏
    Move-To 1000 $OutY
    Write-Host ("① 带外 y={0,-5} 期望 right={1}（完整）  实测: {2}" -f $OutY, $PrimaryRight, (Get-Clip))

    # ② 带内（y 落在副屏相邻段）：期望裁剪 = 内缩矩形
    Move-To 1000 $BandY
    Write-Host ("② 带内 y={0,-5} 期望 right<{1}（内缩）  实测: {2}" -f $BandY, $PrimaryRight, (Get-Clip))

    # ③ 慢速逼近右缘：内缩量应随接管带生效而收缩（热点可达最后一列）
    Write-Host ''
    Write-Host '③ 慢速逼近右缘（每步 20px，观察裁剪右界是否收缩）：'
    foreach ($x in @(2600, 2700, 2780, 2810, 2828, 2840, 2860, 2876)) {
        Move-To $x $BandY
        $p = New-Object CursorProbe+POINT
        [void][CursorProbe]::GetCursorPos([ref]$p)
        Write-Host ("   试图 x={0,-5} → 实际热点 x={1,-5}  裁剪: {2}" -f $x, $p.X, (Get-Clip))
    }

    # ④ 停稳后验证：裁剪已放松 → 热点应真能落到最后一列（差 2~3 物理像素）
    Write-Host ''
    Move-To ($PrimaryRight - 2) $BandY
    Start-Sleep -Milliseconds 800
    $p = New-Object CursorProbe+POINT
    [void][CursorProbe]::GetCursorPos([ref]$p)
    Write-Host ("④ 放松后把热点放到离接缝 2px 处 → 实际热点 x={0}（离接缝 {1}px）  裁剪: {2}" -f `
        $p.X, ($PrimaryRight - $p.X), (Get-Clip))

    Write-Host ''
    Write-Host '结论提示：③ 的裁剪右界应随逼近逐档收缩，④ 的热点应能到离接缝 2~3 物理像素内。'
    Write-Host '        若热点卡在离接缝几十像素处不动 → 智能模式的「贴边可达」没达成，需要单独排查。'
}
finally {
    [void][CursorProbe]::SetCursorPos($orig.X, $orig.Y)
    Write-Host ''
    Write-Host "已还原鼠标位置：$($orig.X),$($orig.Y)"
}
