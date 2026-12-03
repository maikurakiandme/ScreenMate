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
    [DllImport("user32.dll")] public static extern bool GetClipCursor(out RECT r);
    [DllImport("user32.dll")] public static extern bool ClipCursor(ref RECT r);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
}
'@
$r = New-Object Clip+RECT
[void][Clip]::GetClipCursor([ref]$r)
$vw = [Clip]::GetSystemMetrics(78)
$vh = [Clip]::GetSystemMetrics(79)
Write-Host "当前裁剪矩形: $($r.Left),$($r.Top) - $($r.Right),$($r.Bottom)"
Write-Host "虚拟桌面: 0,0 - $vw,$vh"

if ($r.Right - $r.Left -lt $vw -or $r.Bottom - $r.Top -lt $vh) {
    Write-Host '检测到光标被裁剪 → 先解除（避免鼠标被锁在主屏）'
    $full = New-Object Clip+RECT
    $full.Left = 0
    $full.Top = 0
    $full.Right = 0
    $full.Bottom = 0
    [void][Clip]::ClipCursor([ref]$full)
    Write-Host '已解除裁剪'
}
else {
    Write-Host '光标未被裁剪（未接管或已释放）'
}

Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "结束进程 PID $($_.Id)"
    Stop-Process -Id $_.Id -Force
}
Start-Sleep -Seconds 2
if (Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) { Write-Host '仍有残留' } else { Write-Host '已全部退出' }
