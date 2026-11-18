# 打包 ScreenMate 内部可用版：自包含 win-x64 目录 + zip。
# 只产本地构建产物（dist\），不自动分发；对外发布需另行确认。
# 用法：powershell -ExecutionPolicy Bypass -File tools\pack.ps1
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\ScreenMate.App\ScreenMate.App.csproj'
$out = Join-Path $root 'dist\ScreenMate'
$zip = Join-Path $root 'dist\ScreenMate-win-x64.zip'

if (Test-Path $out) {
    Remove-Item $out -Recurse -Force
}

# 自包含 = 拿去就能跑（不装 .NET 运行时）；WebView2 运行时 Win10/11 一般自带。
dotnet publish $project -c Release -r win-x64 --self-contained true -o $out
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败（exit $LASTEXITCODE）"
}

if (Test-Path $zip) {
    Remove-Item $zip -Force
}
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip

Write-Host "打包完成："
Write-Host "  目录: $out"
Write-Host "  压缩包: $zip"
