# 发版编排：把 docs/design/30 的「四步 + 六个坑」变成一条命令。
#
# 流程（顺序不能乱）：
#   0. preflight —— 工作区干净 / 说明文件在 / 版本号合法且没发过 / 远端没有同名 tag / 没有实例在跑
#   1. tools/check.ps1 -Strict           （可 -SkipCheck）
#   2. tools/pack.ps1 -Version -ReleaseNotes
#   3. git commit + tag（tag 打在最终 commit 上）
#   4. ★ git push（**交互确认**，或显式加 -Yes）—— 命中红线，脚本不会自作主张
#   5. tools/publish_github_release.py   （-Publish）
#   6. --verify：校验 Release 能按 tag 访问 + 三件套齐全（坑①：untagged → 客户端 404）
#   7. 打印本机增量升级实测清单（发版的验收条件，不是可选项）
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.9.5
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.9.5 -Publish -Yes
#
# 六个坑里被脚本直接消灭的：① tag 顺序与 untagged（步骤 3→4→6 强制顺序 + 校验）、
# ② 重打覆盖 delta 基包（preflight 查 published-hashes.json）、③ 正式实例占互斥体（preflight 拦）、
# 「说明要入库」（preflight 查 docs/releases/release-notes-<版本>.md）。
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Notes,
    [switch]$SkipCheck,
    [switch]$SkipSmoke,
    # 建 GitHub Release + 传附件（不带就只打包 + tag）
    [switch]$Publish,
    # 跳过「确认推送」的交互提示。**加上它就等于你已授权 push 与建 Release。**
    [switch]$Yes,
    # 只跑到打包为止（不 commit / 不 tag / 不 push），用于「先看看产物对不对」
    [switch]$PackOnly
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

function Fail([string]$Message) {
    Write-Host ''
    Write-Host "发版中止：$Message" -ForegroundColor Red
    Pop-Location
    exit 1
}

function Step([string]$Name) {
    Write-Host ''
    Write-Host "== $Name ==" -ForegroundColor Cyan
}

$tag = "v$Version"
$notesPath = if ($Notes) { $Notes } else { "docs/releases/release-notes-$Version.md" }

# ---------------------------------------------------------------- 0. preflight
Step '0/6 preflight'

if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    Fail "版本号必须是 x.y.z 正式号（不带 -dev）：$Version"
}

if (-not (Test-Path $notesPath)) {
    Fail "发版说明不存在：$notesPath`n先写说明并入库（docs/design/30：说明要入库，打包与建 Release 用同一份）。"
}
Write-Host "  说明：$notesPath"

$hashBookPath = 'docs/releases/published-hashes.json'
if (Test-Path $hashBookPath) {
    $hashBook = Get-Content $hashBookPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($hashBook.PSObject.Properties.Name -contains $Version) {
        Fail "版本 $Version 已经发布过（published-hashes.json 里有记录）。`n重打会覆盖 delta 基包 → 用户退回 75MB 全量包。请换新版本号。"
    }
}
Write-Host '  版本号未被发布过'

$dirty = @(git status --porcelain)
if ($dirty.Count -gt 0) {
    Write-Host ($dirty | ForEach-Object { "    $_" })
    Fail "工作区不干净。发版的 commit 必须只含本次发版的内容（tag 要打在最终 commit 上）。"
}
Write-Host '  工作区干净'

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
if ($branch -ne 'main') {
    Fail "当前分支是 $branch，发版只在 main 上做。"
}
Write-Host '  分支 main'

$remoteTag = @()
$remoteQueryOk = $false
for ($attempt = 1; $attempt -le 6; $attempt++) {
    # PowerShell 在 $ErrorActionPreference='Stop' 下会把 native command 的 stderr 当异常抛出来
    # → 这里临时降成 Continue，改用退出码判断成败。
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $queryOutput = @(git ls-remote --tags origin "refs/tags/$tag" 2>$null)
    $queryExitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousPreference

    if ($queryExitCode -eq 0) {
        $remoteTag = @($queryOutput | Where-Object { $_ -and $_.Trim().Length -gt 0 })
        $remoteQueryOk = $true
        break
    }

    Write-Host "  远端查询失败（第 $attempt 次：GitHub 连接被重置），$($attempt * 5) 秒后重试…" -ForegroundColor Yellow
    Start-Sleep -Seconds ($attempt * 5)
}

if (-not $remoteQueryOk) {
    Fail "连不上 GitHub（重试 6 次都失败）→ 先解决网络再发版。`ntag 推送顺序不能乱（坑①），宁可停下也不要半推。"
}

if ($remoteTag.Count -gt 0) {
    Fail "远端已经有 tag $tag。要重发该版本：先删 GitHub 上的旧 Release 与远端 tag，并同步 published-hashes.json。"
}
Write-Host "  远端没有 $tag"

$running = @(Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0 -and -not $SkipSmoke) {
    Fail ("有 ScreenMate 实例在跑（PID " + ($running.Id -join ', ') + "）。`n" +
        "打包自检要启动产物，正式实例占着单实例互斥体 → 产物启动即退、自检结果为空（坑③）。`n" +
        "先退出正式实例再发版（发完记得拉回来），或加 -SkipSmoke 跳过产物自检。")
}
Write-Host '  没有实例占用单实例互斥体'

# ---------------------------------------------------------------- 1. 验证
if (-not $SkipCheck) {
    Step '1/6 验证（tools/check.ps1 -Strict）'
    & powershell -NoProfile -ExecutionPolicy Bypass -File tools/check.ps1 -Strict
    if ($LASTEXITCODE -ne 0) {
        Fail '验证未通过（上面的输出里有失败步骤）。'
    }
}
else {
    Write-Host ''
    Write-Host '（跳过验证：-SkipCheck）' -ForegroundColor Yellow
}

# ---------------------------------------------------------------- 2. 打包
Step '2/6 打包（tools/pack.ps1）'
$packArgs = @('-Version', $Version, '-ReleaseNotes', $notesPath)
if ($SkipSmoke) { $packArgs += '-SkipSmoke' }
& powershell -NoProfile -ExecutionPolicy Bypass -File tools/pack.ps1 @packArgs
if ($LASTEXITCODE -ne 0) {
    Fail '打包失败。'
}

if ($PackOnly) {
    Write-Host ''
    Write-Host "已停在打包之后（-PackOnly）。产物在 dist\vp\，没有 commit / tag / push。" -ForegroundColor Yellow
    Pop-Location
    exit 0
}

# ---------------------------------------------------------------- 3. commit + tag
Step '3/6 commit + tag'
git add -A
if ($LASTEXITCODE -ne 0) { Fail 'git add 失败。' }

$staged = @(git diff --cached --name-only)
if ($staged.Count -eq 0) {
    Write-Host '  没有需要提交的改动（发版说明与版本号可能已经在上一个 commit 里）'
}
else {
    git commit -m "release: v$Version"
    if ($LASTEXITCODE -ne 0) { Fail 'git commit 失败。' }
}

git tag $tag
if ($LASTEXITCODE -ne 0) { Fail "git tag $tag 失败。" }
Write-Host "  已在 $(git rev-parse --short HEAD) 上打 tag $tag"

# ---------------------------------------------------------------- 4. push（红线：必须确认）
Step '4/6 推送（tag 必须先于 Release 推上去 —— 坑①）'
if (-not $Yes) {
    Write-Host "  即将执行：git push origin main 与 git push origin $tag" -ForegroundColor Yellow
    $answer = Read-Host '  确认推送？输入 yes 继续，其它任意键中止'
    if ($answer -ne 'yes') {
        Write-Host ''
        Write-Host "已中止在推送之前。本地已有 commit 与 tag $tag；远端还没动。" -ForegroundColor Yellow
        Write-Host '要继续时：git push origin main; git push origin ' + $tag
        Pop-Location
        exit 0
    }
}

git push origin main
if ($LASTEXITCODE -ne 0) { Fail 'git push origin main 失败。' }
git push origin $tag
if ($LASTEXITCODE -ne 0) { Fail "git push origin $tag 失败（Release 必须在这个之后建）。" }
Write-Host "  已推送 main 与 $tag"

# ---------------------------------------------------------------- 5. 建 Release
if ($Publish) {
    Step '5/6 建 GitHub Release + 传附件'
    $vp = 'dist/vp'
    $assets = @(
        "$vp/ScreenMate-$Version-win-x64-Setup.exe",
        "$vp/ScreenMate-$Version-win-x64-full.nupkg",
        "$vp/ScreenMate-$Version-win-x64-delta.nupkg",
        "$vp/releases.win-x64.json"
    ) | Where-Object { Test-Path $_ }

    $env:PYTHONIOENCODING = 'utf-8'
    & python tools/publish_github_release.py --version $Version --notes $notesPath --assets @assets
    if ($LASTEXITCODE -ne 0) { Fail '建 Release 失败（脚本自带重试；附件在本地 dist\vp 完好，可重跑）。' }

    Step '6/6 校验 Release'
    & python tools/publish_github_release.py --version $Version --verify
    if ($LASTEXITCODE -ne 0) { Fail 'Release 校验未通过（按上面的提示修，见 docs/design/30）。' }
}
else {
    Write-Host ''
    Write-Host '（未加 -Publish：没有建 GitHub Release）' -ForegroundColor Yellow
    Write-Host '要建 Release：'
    Write-Host "  python tools/publish_github_release.py --version $Version --notes $notesPath ``"
    Write-Host "    --assets dist/vp/ScreenMate-$Version-win-x64-Setup.exe dist/vp/ScreenMate-$Version-win-x64-full.nupkg ``"
    Write-Host "             dist/vp/ScreenMate-$Version-win-x64-delta.nupkg dist/vp/releases.win-x64.json"
    Write-Host "  python tools/publish_github_release.py --version $Version --verify"
}

# ---------------------------------------------------------------- 验收：增量实测
Write-Host ''
Write-Host '== 验收：本机增量升级实测（发版的验收条件，不是可选项）==' -ForegroundColor Cyan
Write-Host '  & "$env:LOCALAPPDATA\ScreenMate\current\ScreenMate.App.exe" --update-now'
Write-Host '  判据（缺一不可）：'
Write-Host '    Found 1 delta release(s) between X 和 Y'
Write-Host '    Applying 1 patches to ScreenMate-*-win-x64-full.nupkg   ← 基包对上了'
Write-Host '    Successfully applied 1 delta patches in Ns'
Write-Host '    version.json 变成新版本号'
Write-Host ''
Write-Host "  别忘了：把 docs/releases/published-hashes.json 的改动提交并推送（它是 delta 基包的防护）。" -ForegroundColor Yellow

Pop-Location
exit 0
