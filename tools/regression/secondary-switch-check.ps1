# 真机验证：设置窗口换副屏 → 接管中的容器是否迁移到新副屏。
#
# 验的是 v1.9.2 修掉的 bug：保存副屏选择时，比较的是**同一个对象的同一个字段**
# → 「副屏变了」的判定恒为 false → 接管不迁移（docs/design/31 §1.1）。
#
# 怎么跑（需要**没有** ScreenMate 实例在跑；单实例互斥体会让被测程序直接退出）：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\regression\secondary-switch-check.ps1
#
# 用 dev-sim 模拟两块副屏（不需要真实副屏）：
#   启动 --dev-sim 2 --takeover --settings → 在设置窗口把副屏改成第 2 块 → 保存
#   → 断言日志出现「副屏选择已变更，重新接管。」
#
# 失败时请把脚本打印的控件树贴回来（多半是设置窗口结构变了，不是功能坏了）。
param(
    [string]$Exe
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Exe) {
    $Exe = Join-Path $RepoRoot 'src/ScreenMate.App/bin/Debug/net10.0-windows/ScreenMate.App.exe'
}
$LogDir = Join-Path $env:APPDATA 'ScreenMate\logs'

if (-not (Test-Path $Exe)) { throw "找不到 $Exe（先 dotnet build）" }
if (Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) {
    throw '还有 ScreenMate 实例在跑（单实例互斥体会让被测程序直接退出）。请先从托盘退出。'
}

# 二进制比源码旧 → 跑的是旧代码，回归结论不可信（踩过：Debug 构建停在改动前，
# 脚本"验证"了一个早就修好的 bug 还在）。宁可拒绝跑。
$exeTime = (Get-Item $Exe).LastWriteTime
$newestSource = Get-ChildItem (Join-Path $RepoRoot 'src') -Recurse -Include '*.cs', '*.xaml' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($newestSource -and $newestSource.LastWriteTime -gt $exeTime) {
    throw ("被测程序比源码旧：" + $newestSource.Name + "（" + $newestSource.LastWriteTime +
        "）比 " + (Split-Path $Exe -Leaf) + "（" + $exeTime + "）新。请先 dotnet build。")
}

# settings.json 会被脚本改动（切副屏）→ 先备份，跑完还原，绝不污染用户配置。
$SettingsPath = Join-Path $env:APPDATA 'ScreenMate\settings.json'
$SettingsBackup = $null
if (Test-Path $SettingsPath) {
    $SettingsBackup = "$SettingsPath.secondary-switch-check.bak"
    Copy-Item $SettingsPath $SettingsBackup -Force
    Write-Host "已备份 settings.json → $SettingsBackup"
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

function Get-LogText {
    $log = Get-ChildItem $LogDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $log) { return '' }
    return (Get-Content $log.FullName -Encoding UTF8 -Tail 400) -join "`n"
}

function Find-Window([int]$processId, [string]$nameLike) {
    # 同进程可能有多个顶层窗口（dev-sim 会另外开一个预览窗）→ 逐个按标题挑。
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $pidCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    $win = $null
    for ($i = 0; $i -lt 30; $i++) {
        foreach ($candidate in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCond)) {
            if (-not $nameLike -or $candidate.Current.Name -like $nameLike) {
                $win = $candidate
                break
            }
        }
        if ($win) { break }
        Start-Sleep -Milliseconds 400
    }
    if (-not $win) { throw "找不到标题匹配 '$nameLike' 的窗口" }
    return $win
}

function Find-ByAutomationId($scope, [string]$automationId) {
    # WPF 的 x:Name 会成为 UIA 的 AutomationId；下拉框的可见名常是空的，按 Id 找更稳。
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
    return $scope.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-ByName($scope, [string]$name, [string]$type) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::$type)
    foreach ($el in $scope.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
        if ($el.Current.Name -like "*$name*") { return $el }
    }
    return $null
}

function Dump-Tree($scope, [int]$depth = 0) {
    if ($depth -gt 3) { return }
    foreach ($el in $scope.FindAll([System.Windows.Automation.TreeScope]::Children,
            [System.Windows.Automation.Condition]::TrueCondition)) {
        Write-Host ("{0}[{1}] {2}" -f ('  ' * $depth), $el.Current.ControlType.ProgrammaticName, $el.Current.Name)
        Dump-Tree $el ($depth + 1)
    }
}

function Get-SelectedScreen {
    if (-not (Test-Path $SettingsPath)) { return '' }
    try {
        $json = Get-Content $SettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
        return [string]$json.SecondaryScreenId
    }
    catch { return '' }
}

Write-Host '启动被测程序（--dev-sim 2：模拟两块副屏）…'
$proc = Start-Process -FilePath $Exe -ArgumentList '--dev-sim', '2', '--takeover', '--settings', '--diagnostics' -PassThru
try {
    Start-Sleep -Seconds 8
    if ($proc.HasExited) { throw "启动即退出（exit=$($proc.ExitCode)）——单实例互斥体？" }

    $win = Find-Window $proc.Id '*设置*'
    Write-Host "窗口：$($win.Current.Name)"

    # ── 切到「副屏」页 ────────────────────────────────────────────────────────
    $itemCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::TreeItem)
    $nav = $null
    foreach ($it in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond)) {
        if ($it.Current.Name -like '*副屏*') { $nav = $it; break }
    }
    if (-not $nav) {
        Write-Host '找不到「副屏」菜单项，当前控件树：'
        Dump-Tree $win
        throw '找不到「副屏」菜单项'
    }
    $nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Seconds 2

    # ── 副屏下拉：选第 2 项 ──────────────────────────────────────────────────
    $combo = Find-ByAutomationId $win 'SecondaryScreenBox'
    if (-not $combo) {
        Write-Host '找不到副屏下拉框，当前控件树：'
        Dump-Tree $win
        throw '找不到副屏下拉框'
    }
    Write-Host "下拉框：$($combo.Current.Name)"
    $expand = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    Start-Sleep -Milliseconds 600

    $itemTypeCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)
    $items = @($combo.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemTypeCond))
    Write-Host "下拉项数：$($items.Count)"
    foreach ($i in $items) { Write-Host "  - $($i.Current.Name)" }
    if ($items.Count -lt 2) { throw "副屏下拉项不足 2 个（dev-sim 2 没生效？）" }

    $screenBefore = Get-SelectedScreen
    Write-Host "保存前 settings.json 里的副屏 id：'$screenBefore'"
    # 选一个**与当前不同**的项（下拉 = 自动 / 模拟副屏 1 / 模拟副屏 2；
    # 当前值可能是上一次跑脚本留下的，所以不能固定选最后一项）。
    $picked = $null
    foreach ($candidate in $items) {
        $n = [regex]::Match($candidate.Current.Name, '模拟副屏 (\d+)')
        if ($n.Success -and $screenBefore -notmatch ("SIMULATED-" + $n.Groups[1].Value)) {
            $picked = $candidate
            break
        }
    }
    if (-not $picked) { $picked = $items[$items.Count - 1] }
    Write-Host "选中：$($picked.Current.Name)"
    $picked.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 600
    try { $expand.Collapse() } catch { }
    Start-Sleep -Milliseconds 400

    # ── 点「保存」 ────────────────────────────────────────────────────────────
    $save = Find-ByName $win '保存' 'Button'
    if (-not $save) { throw '找不到「保存」按钮' }
    $save.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 4

    # ── 断言：接管被重启 ──────────────────────────────────────────────────────
    $screenAfter = Get-SelectedScreen
    $log = Get-LogText
    Write-Host "保存后 settings.json 里的副屏 id：'$screenAfter'"
    if ($log -match '副屏选择已变更，重新接管。') {
        Write-Host '✅ 换副屏后接管已重新接管（判定生效）' -ForegroundColor Green
        exit 0
    }

    if ($screenBefore -eq $screenAfter) {
        Write-Host '❌ 下拉选择没生效（副屏 id 没变）——是脚本问题，不是功能问题' -ForegroundColor Red
        Write-Host '--- 最近日志 ---'
        ($log -split "`n" | Select-Object -Last 20) | ForEach-Object { Write-Host $_ }
        exit 2
    }

    Write-Host '❌ 副屏 id 确实变了，但日志里没有「副屏选择已变更，重新接管。」——判定失效（真 bug）' -ForegroundColor Red
    Write-Host '--- 最近日志 ---'
    ($log -split "`n" | Select-Object -Last 30) | ForEach-Object { Write-Host $_ }
    exit 1
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
    if ($SettingsBackup -and (Test-Path $SettingsBackup)) {
        Copy-Item $SettingsBackup $SettingsPath -Force
        Remove-Item $SettingsBackup -Force
        Write-Host '已还原 settings.json（不污染用户配置）'
    }
}
