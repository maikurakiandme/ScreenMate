# 打包 ScreenMate：自包含 win-x64 发布目录 + Velopack 更新产物（installer / nupkg / releases 索引）。
# 产物只落在本地 dist\，不自动分发；对外发布需另行确认（见 AGENTS.md「发布边界」）。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File tools\pack.ps1 [-Version 1.0.0] [-ReleaseNotes notes.md] [-SkipSmoke]
#
# 依赖：全局工具 vpk（dotnet tool install -g vpk --version 1.2.161，版本需与 Velopack 包一致）。
param(
    [string]$Version,
    [string]$ReleaseNotes,
    [switch]$SkipSmoke
)

$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\ScreenMate.App\ScreenMate.App.csproj'
$out = Join-Path $root 'dist\ScreenMate'
$vpkOut = Join-Path $root 'dist\vp'
$packId = 'ScreenMate'
$channel = 'win-x64'
$mainExe = 'ScreenMate.App.exe'
# 发布者（写进安装包的 ARP 信息）
$publisher = 'yumess'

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

function Resolve-Vpk {
    # vpk 是全局 dotnet 工具，默认不在 PATH 里（PATH 未刷新时），所以显式找一次。
    $cmd = Get-Command 'vpk' -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidate = Join-Path $env:USERPROFILE ".dotnet\tools\vpk.exe"
    if (Test-Path $candidate) { return $candidate }
    throw '找不到 vpk。请先执行：dotnet tool install -g vpk --version 1.2.161'
}

function Get-DefaultVersion {
    $csproj = Get-Content $project -Raw
    $m = [regex]::Match($csproj, '<Version>([^<]+)</Version>')
    if ($m.Success) { return $m.Groups[1].Value.Trim() }
    return '0.0.0'
}

function Get-SmSha256([string]$path) {
    # 不用 Get-FileHash：部分环境下这个 cmdlet 不可用（模块路径被改过）。
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($path)
        try {
            return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
        }
        finally { $stream.Dispose() }
    }
    finally { $sha.Dispose() }
}

Write-Host '== 1/5 版本号 =='
if (-not $Version) {
    $Version = Get-DefaultVersion
}
# Velopack 的包版本必须是 semver2 且不支持四段（1.0.0.0）。
if ($Version -notmatch '^\d+(\.\d+){0,2}(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$') {
    throw "版本号不符合 semver2（Velopack 不支持四段）：$Version"
}
# Velopack 另外要求版本 >= 0.0.1（0.0.0 会被它拒绝，报错信息很难懂）。
if ($Version -notmatch '^0\.0\.[1-9]' -and $Version -notmatch '^[1-9]') {
    throw "版本号必须 >= 0.0.1（Velopack 的硬性要求）：$Version"
}
Write-Host "版本号：$Version"
if ($Version -match '-') {
    # 开发期版本号带预发布后缀（csproj 里是 <下一个版本>-dev）。
    # 这样的产物**不能对外发布**（正式发版要显式传 -Version <正式号>）。
    Write-Host '注意：版本号带预发布后缀 → 这是开发版产物，不要对外发布。' -ForegroundColor Yellow
}

Write-Host '== 2/5 发布 =='
if (Test-Path $out) {
    Remove-Item $out -Recurse -Force
}

# 自包含 = 拿去就能跑（不装 .NET 运行时）；WebView2 运行时 Win10/11 一般自带。
dotnet publish $project -c Release -r win-x64 --self-contained true -o $out -p:Version=$Version
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败（exit $LASTEXITCODE）"
}

# version.json：排障时一眼看出装的是哪个版本（跟产物一起走）。
$versionJson = [ordered]@{
    version   = $Version
    channel   = $channel
    builtAt   = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ssK')
    product   = 'ScreenMate'
} | ConvertTo-Json
Set-Content -Path (Join-Path $out 'version.json') -Value $versionJson -Encoding UTF8

$runtime = Test-WebView2Runtime
if ($runtime) {
    Write-Host "检测到 WebView2 Runtime：$runtime"
}
else {
    Write-Host '警告：没检测到 WebView2 Runtime，运行时副屏内容会弹窗提示安装。'
    Write-Host '      下载地址：https://developer.microsoft.com/microsoft-edge/webview2/'
}

Write-Host '== 3/5 生成更新包（Velopack） =='
$vpk = Resolve-Vpk
Write-Host "使用 vpk：$vpk"

if (-not (Test-Path $vpkOut)) {
    New-Item -ItemType Directory -Path $vpkOut | Out-Null
}
# 不清空 dist\vp：保留上一版的 nupkg，vpk 才能生成 delta 包（差异包）。
# 发布到 GitHub 时只上传当前版本的那几个文件（脚本末尾会列出来）。

# ---- 已发布版本的产物不许被重打覆盖（delta 基包必须逐字节一致）--------------
# 背景：增量更新的 delta 是基于「上一版的 full nupkg」算出来的。base 包只要有一处不同
# （重打一次就会变），用户升级时 Velopack 就认不出基包 → 放弃 delta、退回下载全量包
# （75MB 而不是 180KB）。真机踩过：2026-11-29 不带 -Version 重打 1.3.2，把基包覆盖了。
# 记录文件：docs\releases\published-hashes.json（版本 → full nupkg 的 SHA256，**入库**）。
# 2026-12-04：原先放在 dist\vp\（gitignored）→ 清一次 dist 或换机器，防护和 delta 基包一起没。
# 现在唯一来源是入库的那份；dist\vp 里若还留着旧副本，以入库的为准。
$hashBookPath = Join-Path $root 'docs\releases\published-hashes.json'
$hashBook = @{}
if (Test-Path $hashBookPath) {
    try {
        foreach ($prop in (Get-Content $hashBookPath -Raw -Encoding UTF8 | ConvertFrom-Json).PSObject.Properties) {
            $hashBook[$prop.Name] = [string]$prop.Value
        }
    }
    catch {
        $hashBook = @{}
    }
}

$existingFull = Get-ChildItem $vpkOut -Filter "$packId-$Version-*-full.nupkg" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($existingFull -and $hashBook.ContainsKey($Version)) {
    $localHash = (Get-SmSha256 $existingFull.FullName).ToLower()
    $knownHash = $hashBook[$Version].ToLower()
    if ($localHash -ne $knownHash) {
        throw ("版本 $Version 已发布过，但本地产物与发布记录不一致。" +
            "`n  本地：$localHash" +
            "`n  记录：$knownHash" +
            "`n重打会让增量更新的基包对不上（用户升级会退回下载全量包）。" +
            "`n请改用新的版本号；确实要重发该版本，先删掉 GitHub 上的旧 Release，" +
            "`n并同步更新 docs\releases\published-hashes.json 里的该版本记录。")
    }
}

# 同版本重打：先把该版本在索引里的条目和 nupkg 清掉，
# 否则 vpk 会报「equal or greater to the current version」直接失败。
$indexPath = Join-Path $vpkOut "releases.$channel.json"
if (Test-Path $indexPath) {
    $existing = Get-Content $indexPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $stale = @($existing.Assets | Where-Object { $_.Version -eq $Version })
    if ($stale.Count -gt 0) {
        $existing.Assets = @($existing.Assets | Where-Object { $_.Version -ne $Version })
        [System.IO.File]::WriteAllText(
            $indexPath,
            ($existing | ConvertTo-Json -Depth 5 -Compress),
            (New-Object System.Text.UTF8Encoding($false)))
        foreach ($asset in $stale) {
            Remove-Item (Join-Path $vpkOut $asset.FileName) -Force -ErrorAction SilentlyContinue
        }
        Write-Host "已清理 $Version 的旧产物（重打前）。"
    }
}

$icon = Join-Path $root 'assets\tray.ico'

# 发版说明默认取 docs/releases/release-notes-<版本>.md（发版说明的唯一来源，入库）。
# 嵌进更新包后，客户端「关于 → 更新说明」才能显示「新版本改了什么」
# （2026-12-12：以前要显式传 -ReleaseNotes，漏传就嵌不进去 → 客户端更新说明是空的）。
if (-not $ReleaseNotes) {
    $defaultNotes = Join-Path $root "docs\releases\release-notes-$Version.md"
    if (Test-Path $defaultNotes) {
        $ReleaseNotes = $defaultNotes
        Write-Host "用默认发版说明：$ReleaseNotes"
    }
    else {
        Write-Warning "没找到 docs\releases\release-notes-$Version.md → 更新包里不嵌说明，客户端会显示「没有随包的更新说明」。"
    }
}

$vpkArgs = @(
    'pack',
    '--packId', $packId,
    '--packVersion', $Version,
    '--packDir', $out,
    '--mainExe', $mainExe,
    '--outputDir', $vpkOut,
    '--channel', $channel,
    '--runtime', 'win-x64',
    '--packTitle', 'ScreenMate',
    '--packAuthors', $publisher,
    '--noPortable'
)
if (Test-Path $icon) {
    $vpkArgs += @('--icon', $icon)
}
if ($ReleaseNotes -and (Test-Path $ReleaseNotes)) {
    $vpkArgs += @('--releaseNotes', (Resolve-Path $ReleaseNotes).Path)
}

& $vpk @vpkArgs
if ($LASTEXITCODE -ne 0) {
    throw "vpk pack 失败（exit $LASTEXITCODE）"
}

Write-Host '== 4/5 产物校验与索引裁剪 =='
# vpk 每次都写同名 Setup.exe，这里再存一份带版本号的，便于保留历史版本安装包。
# 注意：必须取**刚写出来**的那个（按修改时间最新），不能按名字取第一个 ——
# dist\vp 里堆着历史版本，按名字取会把 1.0.0 的安装包当成当前版本传出去。
$setup = Get-ChildItem $vpkOut -Filter '*Setup.exe' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($setup) {
    Copy-Item $setup.FullName (Join-Path $vpkOut "$packId-$Version-win-x64-Setup.exe") -Force
}
# 上传到 GitHub Release 时必须是这三件套，缺一个客户端就查不到新版本。
$index = Join-Path $vpkOut "releases.$channel.json"
$full = Get-ChildItem $vpkOut -Filter "$packId-$Version-*-full.nupkg" -ErrorAction SilentlyContinue | Select-Object -First 1
$delta = Get-ChildItem $vpkOut -Filter "$packId-$Version-*-delta.nupkg" -ErrorAction SilentlyContinue | Select-Object -First 1

$missing = @()
if (-not (Test-Path $index)) { $missing += "releases.$channel.json" }
if (-not $full) { $missing += "$packId-$Version-*-full.nupkg" }
if (-not $setup) { $missing += "$packId-*-Setup.exe" }
if ($missing.Count -gt 0) {
    throw "更新产物缺失：$($missing -join ', ')"
}

# 版本化的安装包必须和 vpk 刚写出来的那个一致（否则传出去的是旧版本安装包）。
$versionedSetup = Join-Path $vpkOut "$packId-$Version-win-x64-Setup.exe"
if (-not (Test-Path $versionedSetup)) {
    throw "版本化安装包缺失：$versionedSetup"
}
$setupHash = Get-SmSha256 $setup.FullName
$versionedHash = Get-SmSha256 $versionedSetup
if ($setupHash -ne $versionedHash) {
    throw "版本化安装包与 vpk 产物不一致（可能拷贝到了历史版本）：$versionedSetup"
}
Write-Host "安装包校验一致：$versionedSetup（SHA256 $($setupHash.ToLower())）"

# 记录本次 full nupkg 的哈希（下次同版本重打时用来比对，防止破坏 delta 基包）。
if ($full) {
    $hashBook[$Version] = (Get-SmSha256 $full.FullName).ToLower()
    $ordered = [ordered]@{}
    # 键可能是 "1.9.2" 也可能是 "1.9.2-dev"（开发版版本号）——
    # [version] 强转遇到预发布后缀会抛 FormatException，先剥掉后缀再转。
    foreach ($key in ($hashBook.Keys | Sort-Object {
                $k = $_
                try { [version]($k -replace '-.*$', '') } catch { [version]'0.0.0' }
            })) {
        $ordered[$key] = $hashBook[$key]
    }
    [System.IO.File]::WriteAllText(
        $hashBookPath,
        ($ordered | ConvertTo-Json -Depth 3),
        (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "已记录 $Version 的产物哈希（docs\releases\published-hashes.json，记得提交）。"
}

# vpk 写的索引是累积的（会把历史版本的 nupkg 也列进去）。
# 但 GitHub 的读法是：每个 Release 里的索引只能列本 Release 实际存在的附件，
# 否则客户端会把旧 nupkg 绑定到新 Release 上 → 下载 404。
# 所以这里把索引裁剪成“只含当前版本”。
$feed = Get-Content $index -Raw -Encoding UTF8 | ConvertFrom-Json
$feed.Assets = @($feed.Assets | Where-Object { $_.Version -eq $Version })
# 不用 Set-Content（PS 5.1 会写 BOM），客户端解析 JSON 时不该依赖 BOM 兼容性。
$feedJson = $feed | ConvertTo-Json -Depth 5 -Compress
[System.IO.File]::WriteAllText($index, $feedJson, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "索引已裁剪为当前版本 $Version（资产数：$(@($feed.Assets).Count)）"

Get-ChildItem $vpkOut | ForEach-Object {
    Write-Host ("    {0}  ({1:N1} MB)" -f $_.Name, ($_.Length / 1MB))
}

Write-Host '== 5/5 打包产物自检 =='
$smoke = '跳过（-SkipSmoke）'
if (-not $SkipSmoke) {
    # 启动发布产物 → 等仪表盘自检出现在日志里 → 关掉。
    # 验证的是「发布产物能真跑起来」，不是 Debug 目录。
    $logDir = Join-Path $env:APPDATA 'ScreenMate\logs'

    # 日志按天分文件 → 必须给**所有**文件拍行数快照，不能只盯「当前最新那个」。
    # （2026-12-05 踩过：自检跨了午夜，应用写到了新日期的文件，旧文件行数不变 →
    #   断言永远不成立，误报「产物没能接管」。）
    $snapshot = @{}
    foreach ($f in (Get-ChildItem $logDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue)) {
        $snapshot[$f.FullName] = @(Get-Content $f.FullName -Encoding UTF8 -ErrorAction SilentlyContinue).Count
    }

    $exe = Join-Path $out $mainExe
    # 必须带 --diagnostics：页面自检（仪表盘自检）只在诊断模式下才跑（docs/design/15 §P1-2）。
    $proc = Start-Process $exe -ArgumentList '--takeover', '--diagnostics' -PassThru
    $ok = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 1
        $new = @()
        foreach ($f in (Get-ChildItem $logDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue)) {
            $lines = @(Get-Content $f.FullName -Encoding UTF8 -ErrorAction SilentlyContinue)
            $from = if ($snapshot.ContainsKey($f.FullName)) { [int]$snapshot[$f.FullName] } else { 0 }
            if ($lines.Count -gt $from) { $new += $lines[$from..($lines.Count - 1)] }
        }

        if ($new -match '仪表盘自检' -and $new -match '接管已启用') {
            $ok = $true
            $new | Where-Object { $_ -match '接管已启用|仪表盘自检' } | ForEach-Object { Write-Host "    $_" }
            break
        }
    }

    # 只收**自己拉起的那个**进程（精确 PID）：按镜像名收会把用户正在跑的正式实例一起杀掉
    # （AGENTS.md「验证」一节的硬规矩：禁止 taskkill //IM）。
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500

    # 强杀不跑 OnExit，而 ClipCursor 是**会话级**的 → 产物自检是带着 --takeover 启动的，
    # 不解除的话会把用户的鼠标关在主屏里（2026-12-04 踩过）。
    # 无条件 ClipCursor(NULL)（没裁剪时是空操作），再用「光标能否移到虚拟桌面远角」验证。
    if (-not ('PackClip' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PackClip {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool ClipCursor(IntPtr lpRect);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorPos(out POINT p);
}
'@
    }

    [void][PackClip]::ClipCursor([IntPtr]::Zero)
    $vw = [PackClip]::GetSystemMetrics(78)
    $vh = [PackClip]::GetSystemMetrics(79)
    $tx = [Math]::Max(0, $vw - 20)
    $ty = [Math]::Max(0, $vh - 20)
    [void][PackClip]::SetCursorPos($tx, $ty)
    Start-Sleep -Milliseconds 200
    $pos = New-Object PackClip+POINT
    [void][PackClip]::GetCursorPos([ref]$pos)
    if ([Math]::Abs($pos.X - $tx) -le 2 -and [Math]::Abs($pos.Y - $ty) -le 2) {
        Write-Host "    自检收尾：光标未被裁剪（可移到 $($pos.X),$($pos.Y)）"
    }
    else {
        Write-Host "    警告：光标似乎仍被关在某个矩形里（目标 $tx,$ty，实际 $($pos.X),$($pos.Y)）→ 跑 tools\emergency\release-cursor.ps1" -ForegroundColor Red
    }

    if ($ok) {
        $smoke = '通过（接管已启用 + 仪表盘自检出结果）'
    }
    else {
        $smoke = '失败：打包产物没能接管或仪表盘没起来（看上面的日志）'
    }
}

Write-Host ''
Write-Host '打包完成：'
Write-Host "  发布目录: $out"
Write-Host "  更新产物: $vpkOut"
Write-Host "  版本/通道: $Version / $channel"
Write-Host "  自检: $smoke"
Write-Host ''
Write-Host '发布到 GitHub Release 时请上传这几件（缺一客户端就查不到新版本）：'
# 只列**当前版本**的文件：dist\vp 里堆着历史版本，列全了容易传错。
Write-Host "    $packId-$Version-win-x64-Setup.exe"
Write-Host "    $($full.Name)"
if ($delta) { Write-Host "    $($delta.Name)   （差异包；索引里列了它，建议一起传）" }
Write-Host "    releases.$channel.json"
