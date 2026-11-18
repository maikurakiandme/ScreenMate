# 打包 ScreenMate 内部可用版：自包含 win-x64 目录 + zip。
# 只产本地构建产物（dist\），不自动分发；对外发布需另行确认。
# 用法：powershell -ExecutionPolicy Bypass -File tools\pack.ps1 [-SkipSmoke]
param(
    [switch]$SkipSmoke
)

$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\ScreenMate.App\ScreenMate.App.csproj'
$out = Join-Path $root 'dist\ScreenMate'
$zip = Join-Path $root 'dist\ScreenMate-win-x64.zip'

function Test-WebView2Runtime {
    # WebView2 Runtime 的注册表客户端 ID
    $guid = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'
    $keys = @(
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\$guid",
        "HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\$guid",
        "HKCU:\SOFTWARE\Microsoft\EdgeUpdate\Clients\$guid"
    )
    foreach ($key in $keys) {
        if (Test-Path $key) {
            $pv = (Get-ItemProperty $key -ErrorAction SilentlyContinue).pv
            if ($pv) { return $pv }
        }
    }
    return $null
}

Write-Host '== 1/4 发布 =='
if (Test-Path $out) {
    Remove-Item $out -Recurse -Force
}

# 自包含 = 拿去就能跑（不装 .NET 运行时）；WebView2 运行时 Win10/11 一般自带。
dotnet publish $project -c Release -r win-x64 --self-contained true -o $out
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败（exit $LASTEXITCODE）"
}

Write-Host '== 2/4 随包说明与资源 =='
# 产物自带使用说明：别人拿到 zip 不需要再问开发者。
Copy-Item (Join-Path $root 'README.md') (Join-Path $out '使用说明.md') -Force

$runtime = Test-WebView2Runtime
if ($runtime) {
    Write-Host "检测到 WebView2 Runtime：$runtime"
}
else {
    Write-Host '警告：没检测到 WebView2 Runtime，运行时副屏内容会弹窗提示安装。'
    Write-Host '      下载地址：https://developer.microsoft.com/microsoft-edge/webview2/'
}

Write-Host '== 3/4 压缩 =='
if (Test-Path $zip) {
    Remove-Item $zip -Force
}
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip
# 用 .NET 直接算 SHA256（Get-FileHash 在部分 PowerShell 环境不可用）
$sha = [System.Security.Cryptography.SHA256]::Create()
$stream = [System.IO.File]::OpenRead($zip)
try {
    $hash = ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '')
}
finally {
    $stream.Dispose()
    $sha.Dispose()
}

Write-Host '== 4/4 打包产物自检 =='
$smoke = '跳过（-SkipSmoke）'
if (-not $SkipSmoke) {
    # 启动打包产物 → 等仪表盘自检出现在日志里 → 关掉。
    # 验证的是「发布产物能真跑起来」，不是 Debug 目录。
    $logDir = Join-Path $env:APPDATA 'ScreenMate\logs'
    $before = @(Get-ChildItem $logDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1)
    $beforeLines = if ($before) { @(Get-Content $before.FullName -Encoding UTF8).Count } else { 0 }

    $exe = Join-Path $out 'ScreenMate.App.exe'
    $proc = Start-Process $exe -ArgumentList '--takeover' -PassThru
    $ok = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 1
        $log = Get-ChildItem $logDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($log) {
            $lines = @(Get-Content $log.FullName -Encoding UTF8)
            $new = @()
            if ($lines.Count -gt $beforeLines) { $new = $lines[$beforeLines..($lines.Count - 1)] }
            if ($new -match '仪表盘自检' -and $new -match '接管已启用') {
                $ok = $true
                $new | Where-Object { $_ -match '接管已启用|仪表盘自检' } | ForEach-Object { Write-Host "    $_" }
                break
            }
        }
    }

    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

    if ($ok) {
        $smoke = '通过（接管已启用 + 仪表盘自检出结果）'
    }
    else {
        $smoke = '失败：打包产物没能接管或仪表盘没起来（看上面的日志）'
    }
}

Write-Host ''
Write-Host '打包完成：'
Write-Host "  目录: $out"
Write-Host "  压缩包: $zip"
Write-Host "  SHA256: $hash"
Write-Host "  自检: $smoke"
