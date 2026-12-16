# 把一个插件目录打成可分发的 zip（manifest.json 在包根，与 ScreenMate 的导入器一致）。
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录> [-OutDir <输出目录>]
#
# 例：把自己写的插件目录打成 zip，交给别人导入：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-plugin.ps1 -Path <插件目录>
param(
    [Parameter(Mandatory = $true, HelpMessage = '插件目录（里面要有 manifest.json）')]
    [string]$Path,

    [string]$OutDir
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
# 注意：PowerShell 5.1 解析不了「默认值为空字符串 + 逗号」的参数写法，默认值放这里设。
if (-not $OutDir) { $OutDir = Join-Path $RepoRoot 'dist\plugins' }

$source = if ([System.IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path $RepoRoot $Path }
$source = [System.IO.Path]::GetFullPath($source)

if (-not (Test-Path -LiteralPath $source -PathType Container)) {
    throw "找不到插件目录：$source"
}

$manifestPath = Join-Path $source 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw "插件目录里没有 manifest.json：$source"
}

# ── 校验 manifest（与宿主 PluginManifestParser 的规则对齐）──────────────────
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json

if (-not $manifest.id -or $manifest.id -notmatch '^[a-z0-9][a-z0-9._-]{0,63}$') {
    throw "manifest.id 非法（只允许小写字母/数字/点/横线/下划线，且以字母或数字开头）：$($manifest.id)"
}

if ([int]$manifest.apiVersion -ne 1) {
    throw "只支持 apiVersion=1，当前是：$($manifest.apiVersion)"
}

if (-not $manifest.entry) {
    throw 'manifest 缺少 entry 字段。'
}

$entryPath = Join-Path $source $manifest.entry
if (-not (Test-Path -LiteralPath $entryPath)) {
    throw "manifest.entry 指向的文件不存在：$($manifest.entry)"
}

if ($manifest.style) {
    $stylePath = Join-Path $source $manifest.style
    if (-not (Test-Path -LiteralPath $stylePath)) {
        throw "manifest.style 指向的文件不存在：$($manifest.style)"
    }
}

# ── 插件规范门禁（docs/design/42：manifest 元信息 / 权限 / 密钥 / JS / CSS）──────
$python = Get-Command python -ErrorAction SilentlyContinue
if ($python) {
    $env:PYTHONIOENCODING = 'utf-8'
    & python (Join-Path $PSScriptRoot 'check-plugins.py') --path $source
    if ($LASTEXITCODE -ne 0) {
        throw '插件规范检查未通过（规范见 docs/design/42-plugin-standard.md），先按上面的提示修正再打包。'
    }
}
else {
    Write-Host '提示：没装 python，跳过插件规范门禁（manifest 基础校验仍已执行）。' -ForegroundColor Yellow
}

# ── 收集文件（排除开发杂物）─────────────────────────────────────────────────
$skipDirs = @('.git', 'node_modules', '.vs', '.vscode', '.idea', 'bin', 'obj')
$skipFiles = @('Thumbs.db', '.DS_Store', 'desktop.ini')

$files = Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object {
    $relative = $_.FullName.Substring($source.Length).TrimStart('\', '/')
    $parts = $relative -split '[\\/]'
    $inSkippedDir = $false
    foreach ($part in $parts[0..([Math]::Max(0, $parts.Length - 2))]) {
        if ($skipDirs -contains $part.ToLowerInvariant()) { $inSkippedDir = $true; break }
    }
    if ($inSkippedDir) { return $false }
    if ($skipFiles -contains $_.Name.ToLowerInvariant()) { return $false }
    if ($_.Name -like '*.tmp' -or $_.Name -like '*~') { return $false }
    return $true
}

if ($files.Count -eq 0) {
    throw '插件目录里没有可打包的文件。'
}

# ── 打包（manifest.json 必须在包根；专有后缀 .ScreenMate，内容仍是 zip 容器）─────
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$zipPath = Join-Path $OutDir ("{0}_plugin-{1}.ScreenMate" -f $manifest.id, $manifest.version)
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($source.Length).TrimStart('\', '/').Replace('\', '/')
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive, $file.FullName, $relative, [System.IO.Compression.CompressionLevel]::Optimal)
    }
}
finally {
    $archive.Dispose()
}

$sizeKb = [Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1KB, 1)
Write-Host "已打包：$zipPath（$sizeKb KB，$($files.Count) 个文件）"
Write-Host "安装方式：双击这个 .ScreenMate 文件，或 设置 → 插件 →「导入插件…」"
