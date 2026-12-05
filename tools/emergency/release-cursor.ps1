# 紧急脱困：解除光标裁剪 + 结束所有 ScreenMate 进程。
#
# 什么时候用：
#   - 鼠标被锁在主屏出不来（别的程序抢走了光标、紧急热键也失灵）；
#   - 需要强制重启 ScreenMate（进程卡死、托盘没反应）。
#   正常情况下用应用自带的 **Ctrl + Alt + M** 紧急恢复即可，这个脚本是最后手段。
#
# ⚠️ 本脚本会**结束所有 ScreenMate 进程**（按进程名，不是按 PID）。
#    它是脱困工具，不是日常冒烟收尾 —— 日常收尾只按精确 PID 杀自己启动的那个
#    （见 AGENTS.md「验证」一节；按镜像名收尾会误杀用户正在跑的正式实例）。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File tools\emergency\release-cursor.ps1
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Clip {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    // 必须先把本进程设成 Per-Monitor V2，否则 GetClipCursor / SetCursorPos 读到的是**虚拟化**坐标
    // （2026-12-04 踩过：200% 主屏下读出 (0,0)-(2720,900)，误以为光标被锁；实际是整个虚拟桌面）。
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetClipCursor(out RECT r);

    // 解除裁剪必须传 NULL（IntPtr.Zero）。
    // 2026-12-04 修：这里以前写的是 ClipCursor(ref RECT{0,0,0,0}) ——
    // 传**空矩形**不是解除，是把光标关进一个 0x0 的框里（实测读回 0,0-0,0）。
    [DllImport("user32.dll", SetLastError = true)] public static extern bool ClipCursor(IntPtr lpRect);
    [DllImport("user32.dll", SetLastError = true, EntryPoint = "ClipCursor")] public static extern bool ClipCursorRect(ref RECT r);

    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetCursorPos(int x, int y);
}
'@

# DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4（失败就算了：只是读数会虚拟化，脚本会给出警告）
if (-not [Clip]::SetProcessDpiAwarenessContext([IntPtr](-4))) {
    Write-Host '提示：本进程没能设成 Per-Monitor V2 DPI 感知 → 读回的坐标可能被虚拟化（别据此判断光标被锁）。' -ForegroundColor Yellow
}

function Get-Clip {
    $r = New-Object Clip+RECT
    [void][Clip]::GetClipCursor([ref]$r)
    return $r
}

function Test-ClipIsFree([Clip+RECT]$r, [int]$vw, [int]$vh) {
    # 两种「没被裁」的表现：覆盖整个虚拟桌面，或 Win32 的 (-32000,-32000) 哨兵值。
    $coversAll = ($r.Left -le 0 -and $r.Top -le 0 -and $r.Right -ge $vw -and $r.Bottom -ge $vh)
    $sentinel = ($r.Left -le -32000 -and $r.Top -le -32000)
    return ($coversAll -or $sentinel)
}

$vw = [Clip]::GetSystemMetrics(78)
$vh = [Clip]::GetSystemMetrics(79)
$before = Get-Clip
Write-Host "当前裁剪矩形: $($before.Left),$($before.Top) - $($before.Right),$($before.Bottom)"
Write-Host "虚拟桌面: 0,0 - $vw,$vh"

if (Test-ClipIsFree $before $vw $vh) {
    Write-Host '光标未被裁剪（未接管或已释放）'
}
else {
    Write-Host '检测到光标被裁剪 → 解除（ClipCursor(NULL)）'

    # 第一招：NULL（真正的「解除」）。
    [void][Clip]::ClipCursor([IntPtr]::Zero)
    $after = Get-Clip

    if (-not (Test-ClipIsFree $after $vw $vh)) {
        # 第二招：显式设成整个虚拟桌面（有些环境下 NULL 不生效）。
        Write-Host "NULL 未生效（读回 $($after.Left),$($after.Top) - $($after.Right),$($after.Bottom)）→ 改为设成整个虚拟桌面"
        $full = New-Object Clip+RECT
        $full.Left = 0
        $full.Top = 0
        $full.Right = $vw
        $full.Bottom = $vh
        [void][Clip]::ClipCursorRect([ref]$full)
        $after = Get-Clip
    }

    if (Test-ClipIsFree $after $vw $vh) {
        Write-Host "已解除裁剪（读回 $($after.Left),$($after.Top) - $($after.Right),$($after.Bottom)）"
    }
    else {
        Write-Host "警告：裁剪仍未解除（读回 $($after.Left),$($after.Top) - $($after.Right),$($after.Bottom)）。" -ForegroundColor Red
        Write-Host '      可能有别的程序在管光标；先关掉它，或注销/重启会话。' -ForegroundColor Red
    }
}

# 动一下光标，证明它真的能移动（被裁在 0x0 框里时 SetCursorPos 会被拉回原点）。
$target = New-Object Clip+POINT
$target.X = [Math]::Min(400, $vw - 1)
$target.Y = [Math]::Min(300, $vh - 1)
[void][Clip]::SetCursorPos($target.X, $target.Y)
$now = New-Object Clip+POINT
[void][Clip]::GetCursorPos([ref]$now)
if ($now.X -eq $target.X -and $now.Y -eq $target.Y) {
    Write-Host "光标可移动（已移到 $($now.X),$($now.Y)）"
}
else {
    Write-Host "警告：光标移不动（目标 $($target.X),$($target.Y)，实际 $($now.X),$($now.Y)）—— 仍被某个矩形关着。" -ForegroundColor Red
}

# 再试一个**在报告的裁剪矩形之外**的点：能到位才说明真的没被关住。
$probe = New-Object Clip+POINT
$probe.X = [Math]::Max(0, [Math]::Min($vw - 1, 4000))
$probe.Y = [Math]::Max(0, [Math]::Min($vh - 1, 1200))
[void][Clip]::SetCursorPos($probe.X, $probe.Y)
Start-Sleep -Milliseconds 200
$probeNow = New-Object Clip+POINT
[void][Clip]::GetCursorPos([ref]$probeNow)
if ([Math]::Abs($probeNow.X - $probe.X) -le 2 -and [Math]::Abs($probeNow.Y - $probe.Y) -le 2) {
    Write-Host "越界探测通过（$($probeNow.X),$($probeNow.Y)）→ 光标没有被关住"
}
else {
    Write-Host "越界探测失败：目标 $($probe.X),$($probe.Y)，实际 $($probeNow.X),$($probeNow.Y)）" -ForegroundColor Red
}

Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "结束进程 PID $($_.Id)"
    Stop-Process -Id $_.Id -Force
}
Start-Sleep -Seconds 2
if (Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) { Write-Host '仍有残留' } else { Write-Host '已全部退出' }
