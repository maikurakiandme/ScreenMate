# 单一验证入口：本地与 CI 跑同一条路径。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1 -SkipFormat -SkipLinks
#
# 步骤与 .github/workflows/ci.yml 一一对应（改了这里也要改那里）：
#   1. 编译（Release）
#   2. 单元测试（.NET）
#   3. 格式检查（.editorconfig，dotnet format --verify-no-changes）
#   4. 前端单测（node --test，布局引擎）
#   5. Markdown 链接检查（docs/ 与根 README 的内部链接不得断）
#
# 退出码：0 = 全过；非 0 = 有步骤失败（脚本会指出是哪一步）。
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$SkipFormat,
    [switch]$SkipFrontend,
    [switch]$SkipLinks
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

$script:Failures = @()

function Invoke-Step {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    Write-Host ''
    Write-Host "== $Name ==" -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        & $Action
        if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) {
            throw "命令返回 $LASTEXITCODE"
        }
        Write-Host ("-- {0} 通过（{1:N1}s）" -f $Name, $sw.Elapsed.TotalSeconds) -ForegroundColor Green
    }
    catch {
        Write-Host ("-- {0} 失败：{1}" -f $Name, $_.Exception.Message) -ForegroundColor Red
        $script:Failures += $Name
    }
}

Invoke-Step '编译' {
    dotnet build ScreenMate.slnx -c $Configuration --nologo
}

Invoke-Step '单元测试（.NET）' {
    dotnet test ScreenMate.slnx -c $Configuration --no-build --nologo
}

if (-not $SkipFormat) {
    Invoke-Step '格式检查（.editorconfig）' {
        dotnet format ScreenMate.slnx --verify-no-changes --no-restore
        if ($LASTEXITCODE -ne 0) {
            Write-Host '   修法：dotnet format ScreenMate.slnx   （或按提示手改）'
        }
    }
}
else {
    Write-Host '（跳过格式检查）'
}

if (-not $SkipFrontend) {
    Invoke-Step '前端单测（node --test）' {
        node --test 'tests/frontend/*.test.mjs'
    }
}
else {
    Write-Host '（跳过前端单测）'
}

if (-not $SkipLinks) {
    Invoke-Step 'Markdown 链接检查' {
        $python = (Get-Command python -ErrorAction SilentlyContinue)
        if (-not $python) {
            Write-Host '   没装 python → 跳过链接检查（不影响其它步骤）'
            return
        }
        $env:PYTHONIOENCODING = 'utf-8'
        python tools\check-links.py
        if ($LASTEXITCODE -ne 0) {
            Write-Host '   断链：改完路径再跑一次；新增/移动文档后记得同步 docs\README.md'
        }
    }
}
else {
    Write-Host '（跳过链接检查）'
}

Pop-Location

Write-Host ''
if ($script:Failures.Count -gt 0) {
    Write-Host ("验证失败：{0}" -f ($script:Failures -join ', ')) -ForegroundColor Red
    exit 1
}
Write-Host '验证全部通过' -ForegroundColor Green
exit 0
