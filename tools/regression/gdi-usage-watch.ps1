<#
    GDI 对象数观察（诊断用）：每隔一段时间采样进程的 GDI / USER 对象数。
    用途：验证「GDI 句柄泄漏」已修（docs/design/28）—— 接管模式下光标度量
    每 200ms 采样一次，旧实现每次漏 2 个 GDI 对象 → 17 分钟打满 10000。

    用法：
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\gdi-usage-watch.ps1 -Minutes 20
#>
param(
    [int]$Minutes = 20,
    [int]$IntervalSeconds = 30,
    [int]$Pid0 = 0
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class GdiWatch
{
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr hProcess, uint flags);
}
'@

if ($Pid0 -le 0) {
    $app = Get-Process ScreenMate.App -ErrorAction SilentlyContinue |
        Sort-Object WorkingSet64 -Descending | Select-Object -First 1
    if (-not $app) {
        Write-Host '[FAIL] ScreenMate is not running.'
        exit 1
    }
    $Pid0 = $app.Id
}

Write-Host ("watching pid={0} for {1} minutes (interval {2}s)" -f $Pid0, $Minutes, $IntervalSeconds)
$first = $null
for ($i = 0; $i -lt ($Minutes * 60 / $IntervalSeconds); $i++) {
    Start-Sleep -Seconds $IntervalSeconds
    $p = Get-Process -Id $Pid0 -ErrorAction SilentlyContinue
    if (-not $p) {
        Write-Host "[FAIL] process gone at sample $i (crashed?)"
        exit 1
    }
    $gdi = [GdiWatch]::GetGuiResources($p.Handle, 0)
    $usr = [GdiWatch]::GetGuiResources($p.Handle, 1)
    if ($null -eq $first) { $first = $gdi }
    Write-Host ("{0}  gdi={1}  user={2}  delta={3}" -f (Get-Date -Format HH:mm:ss), $gdi, $usr, ($gdi - $first))
}
Write-Host '[OK] watch finished.'
exit 0
