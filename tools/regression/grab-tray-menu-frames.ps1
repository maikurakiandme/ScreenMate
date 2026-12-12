<#
    抓托盘菜单的连续帧（排查「菜单边框出现黑色虚线」用）。

    用法：双击同目录的 grab-tray-menu-frames.cmd 即可（或直接跑本脚本）。
    前提：ScreenMate 正在运行（托盘里能看到图标）。
    产出：<仓库根>\.pi\generated-tray\menu-frames\*.png（每次运行先清空该目录）
#>
param(
    [int]$Frames = 40,
    [string]$Out = '.pi\generated-tray\menu-frames'
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

# 仓库根 = 本脚本所在目录的上上级（不依赖当前工作目录，双击 cmd 时也能跑对）。
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

Write-Host ''
Write-Host '  Checking ScreenMate is running...'

$running = Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue
if (-not $running) {
    Write-Host '  [!] ScreenMate is not running. Start it first (tray icon visible), then run again.'
    exit 1
}

$outPath = Join-Path $repoRoot $Out
if (Test-Path $outPath) { Remove-Item -Recurse -Force $outPath }
New-Item -ItemType Directory -Path $outPath -Force | Out-Null

Write-Host ("  Popping the tray menu and grabbing {0} frames (~15 s)..." -f $Frames)

$checker = Join-Path $PSScriptRoot 'tray-context-menu-check.ps1'

# 检查脚本按「当前工作目录」解析 -Shot 的相对路径 → 先切到仓库根。
Push-Location $repoRoot
try {
    & powershell -NoProfile -ExecutionPolicy Bypass -File $checker -Frames $Frames -Shot (Join-Path $Out 'menu.png')
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host ("  Done. Frames: {0}" -f $outPath)
Write-Host '  Nothing else to do - just tell me "done".'
