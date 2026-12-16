# 单一验证入口：本地与 CI 跑同一条路径。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1 -SkipFormat -SkipLinks
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1 -Strict -Coverage   （CI 用）
#
# 步骤（CI 的 .github/workflows/ci.yml 直接调本脚本，不再各写一遍 —— 2026-12-04 之前两边
# 已经漂移过一次：check.ps1 有链接检查而 CI 没有）：
#   1. 编译（Release）
#   2. 单元测试（.NET）
#   3. 格式检查（.editorconfig，dotnet format --verify-no-changes）
#   4. 前端单测（node --test，布局引擎）
#   5. JS 语法检查（node --check，全部 js/mjs —— 插件 JS 出错只会在 WebView2 里静默失败）
#   6. 架构预算（App 层文件行数上限 —— App 层没有自动化测试，文件越长越难回归）
#   7. Markdown 链接检查（docs/ 与根 README 的内部链接不得断）
#   8. 设计门禁（主题产物是否被手改 + 颜色 / 尺寸 / 图标码位是否越界，docs/design/40）
#   9. 插件规范门禁（manifest 元信息 / 权限 / 密钥 / 设置 + 插件 JS / CSS 规则，docs/design/42）
#  10. 覆盖率（可选，-Coverage）
#
# 退出码：0 = 全过；非 0 = 有步骤失败（脚本会指出是哪一步）。
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$SkipFormat,
    [switch]$SkipFrontend,
    [switch]$SkipLinks,
    [switch]$SkipArchitecture,
    [switch]$SkipDesign,
    [switch]$SkipPlugins,
    # 覆盖率（coverlet）：本地按需开；CI 常开并上传报表。
    [switch]$Coverage,
    # 严格模式：缺工具（node / python）算失败而不是跳过。CI 用它保证门禁不会因为环境缺件而"假绿"。
    [switch]$Strict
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

# 取版本库里的文件清单（只查 tracked，天然排除 bin/obj/dist/node_modules）。
# git 不可用时回退到扫盘 + 手工排除。
function Get-TrackedFiles {
    param([string[]]$Pathspecs)

    $files = @()
    try {
        $files = @(& git ls-files -- @Pathspecs 2>$null)
    }
    catch {
        $files = @()
    }

    if ($LASTEXITCODE -eq 0 -and $files.Count -gt 0) {
        return @($files | Where-Object { $_ -and (Test-Path $_) })
    }

    Write-Host '   （git ls-files 不可用 → 回退到扫盘）'
    $excluded = @('bin', 'obj', 'dist', 'node_modules', '.git', '.pi')
    return @(Get-ChildItem -Recurse -File -Include *.cs, *.js, *.mjs, *.md |
        Where-Object {
            $rel = $_.FullName.Substring($RepoRoot.Length + 1)
            -not ($excluded | Where-Object { $rel -like "*$_*" })
        } |
        ForEach-Object { $_.FullName.Substring($RepoRoot.Length + 1) })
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

# JS 语法检查：插件脚本必须 IIFE 包裹（顶层 let/const 重名会让后加载的插件静默失败），
# 而这种错误在 WebView2 里只表现为「插件不显示」，排查成本远高于一次 node --check。
Invoke-Step 'JS 语法检查（node --check）' {
    $node = Get-Command node -ErrorAction SilentlyContinue
    if (-not $node) {
        if ($Strict) { throw '没装 node（严格模式下不能跳过）' }
        Write-Host '   没装 node → 跳过 JS 语法检查'
        return
    }

    $files = @(Get-TrackedFiles @('*.js', '*.mjs'))
    $bad = @()
    foreach ($file in $files) {
        $output = & node --check $file 2>&1
        if ($LASTEXITCODE -ne 0) {
            $bad += "$file`n$($output -join "`n")"
        }
    }

    if ($bad.Count -gt 0) {
        $bad | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
        throw "$($bad.Count) 个 JS 文件语法错误"
    }

    Write-Host "   已检查 $($files.Count) 个文件"
}

# 架构预算：App（WPF）层没有任何自动化测试（测试项目只引用 Core/Content/Plugins），
# 所以这一层的文件越长，"改坏了没人知道"的面积越大。门禁只卡行数，不评判写法。
# 上限是"现状 + 余量"：超了要么拆，要么在 PR 里明说为什么不动（别默默调大上限）。
if (-not $SkipArchitecture) {
    Invoke-Step '架构预算（App 层行数）' {
        # 组合根：现状 1184 行（2026-12-13 抽走启动编排 / 命令行更新 / 开发模式三块后）。
        # 下一批候选：BuildApplication 主体的插件栈 / 接管引擎 / 托盘装配（要搬字段所有权，单独一轮）。
        $appRootLineMax = 1200    # 组合根 App.xaml.cs（2026-12-13 从 1500 降）
        $appFileLineMax = 600    # App 层其它单文件
        $violations = @()

        $files = @(Get-TrackedFiles @('src/ScreenMate.App') | Where-Object { $_ -like '*.cs' })
        $total = 0
        foreach ($file in $files) {
            # 用 ReadAllLines 而不是 Get-Content：PS 5.1 的 Get-Content 默认按 ANSI 解码，
            # 无 BOM 的 UTF-8 中文文件会被算成更少的"行"（实测 1759 → 1645），门禁数字会失真。
            $lines = [System.IO.File]::ReadAllLines((Join-Path $RepoRoot $file)).Count
            $total += $lines
            $limit = if ($file -like '*App.xaml.cs') { $appRootLineMax } else { $appFileLineMax }
            if ($lines -gt $limit) {
                $violations += "   $file：$lines 行（上限 $limit）"
            }
        }

        Write-Host ("   App 层 {0} 个文件，合计 {1} 行" -f $files.Count, $total)
        if ($violations.Count -gt 0) {
            $violations | ForEach-Object { Write-Host $_ -ForegroundColor Red }
            throw "App 层有 $($violations.Count) 个文件超出行数预算"
        }
    }
}
else {
    Write-Host '（跳过架构预算）'
}

# 设计门禁（docs/design/40）：① 主题产物必须与源头一致（不许手改）；
# ② XAML / CSS 里不许出现颜色字面量、尺寸不许跑到官方 ramp 之外；③ 图标码位必须渲染验证过。
if (-not $SkipDesign) {
    Invoke-Step '主题产物一致性（theme-gen 校验）' {
        dotnet run --project tools/theme-gen -c $Configuration -- --verify
        if ($LASTEXITCODE -ne 0) {
            Write-Host '   修法：改 src/ScreenMate.Core/Themes/ThemeTokens.cs 后跑 dotnet run --project tools/theme-gen -- --write'
        }
    }

    Invoke-Step '设计门禁（颜色 / 尺寸 / 图标码位）' {
        $python = (Get-Command python -ErrorAction SilentlyContinue)
        if (-not $python) {
            if ($Strict) { throw '没装 python（严格模式下不能跳过）' }
            Write-Host '   没装 python → 跳过设计门禁'
            return
        }
        $env:PYTHONIOENCODING = 'utf-8'
        python tools\check-design.py
    }
}
else {
    Write-Host '（跳过设计门禁）'
}

# 插件规范门禁（docs/design/42）：仓库内插件与模板必须符合规范（manifest 元信息 / 能力白名单 /
# 密钥白名单 / 设置 schema / IIFE / 禁用 Web API / 颜色字面量 / reduced-motion）。
if (-not $SkipPlugins) {
    Invoke-Step '插件规范门禁（docs/design/42）' {
        $python = (Get-Command python -ErrorAction SilentlyContinue)
        if (-not $python) {
            if ($Strict) { throw '没装 python（严格模式下不能跳过）' }
            Write-Host '   没装 python → 跳过插件规范门禁'
            return
        }
        $env:PYTHONIOENCODING = 'utf-8'
        python tools\check-plugins.py
        if ($LASTEXITCODE -ne 0) {
            Write-Host '   修法：按上面的提示改插件目录（规范见 docs\design\42-plugin-standard.md）'
        }
    }
}
else {
    Write-Host '（跳过插件规范门禁）'
}

if (-not $SkipLinks) {
    Invoke-Step 'Markdown 链接检查' {
        $python = (Get-Command python -ErrorAction SilentlyContinue)
        if (-not $python) {
            if ($Strict) { throw '没装 python（严格模式下不能跳过）' }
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

if ($Coverage) {
    Invoke-Step '覆盖率（coverlet）' {
        $results = Join-Path $RepoRoot 'tests\ScreenMate.Tests\TestResults'
        if (Test-Path $results) {
            Remove-Item $results -Recurse -Force
        }

        dotnet test ScreenMate.slnx -c $Configuration --no-build --nologo `
            --collect:"XPlat Code Coverage" --results-directory $results
        if ($LASTEXITCODE -ne 0) {
            throw "带覆盖率收集的测试运行失败"
        }

        $report = Get-ChildItem $results -Recurse -Filter 'coverage.cobertura.xml' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (-not $report) {
            throw '没找到 coverage.cobertura.xml（coverlet.collector 没生效？）'
        }

        $xml = [xml](Get-Content $report.FullName -Raw)
        $overall = [double]$xml.coverage.'line-rate'
        Write-Host ("   总行覆盖率：{0:P1}" -f $overall)
        foreach ($package in @($xml.coverage.packages.package)) {
            Write-Host ("   {0,-24} {1,7:P1}" -f $package.name, [double]$package.'line-rate')
        }
        Write-Host "   报表：$($report.FullName)"
    }
}

Pop-Location

Write-Host ''
if ($script:Failures.Count -gt 0) {
    Write-Host ("验证失败：{0}" -f ($script:Failures -join ', ')) -ForegroundColor Red
    exit 1
}
Write-Host '验证全部通过' -ForegroundColor Green
exit 0
