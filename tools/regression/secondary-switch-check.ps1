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

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

function Get-LogText {
    $log = Get-ChildItem $LogDir -Filter 'screenmate-*.log' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $log) { return '' }
    return (Get-Content $log.FullName -Encoding UTF8 -Tail 400) -join "`n"
}

function Find-Window([int]$processId, [string]$nameLike) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $pidCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    $win = $null
    for ($i = 0; $i -lt 30 -and -not $win; $i++) {
        $win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $pidCond)
        if (-not $win) { Start-Sleep -Milliseconds 400 }
    }
    if (-not $win) { throw '找不到被测程序的窗口' }
    return $win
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

Write-Host '启动被测程序（--dev-sim 2：模拟两块副屏）…'
$proc = Start-Process -FilePath $Exe -ArgumentList '--dev-sim', '2', '--takeover', '--settings', '--diagnostics' -PassThru
try {
    Start-Sleep -Seconds 8
    if ($proc.HasExited) { throw "启动即退出（exit=$($proc.ExitCode)）——单实例互斥体？" }

    $win = Find-Window $proc.Id '*'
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
    $combo = Find-ByName $win '副屏' 'ComboBox'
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

    $items[1].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 600
    try { $expand.Collapse() } catch { }
    Start-Sleep -Milliseconds 400

    # ── 点「保存」 ────────────────────────────────────────────────────────────
    $save = Find-ByName $win '保存' 'Button'
    if (-not $save) { throw '找不到「保存」按钮' }
    $save.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 4

    # ── 断言：接管被重启 ──────────────────────────────────────────────────────
    $log = Get-LogText
    if ($log -match '副屏选择已变更，重新接管。') {
        Write-Host '✅ 换副屏后接管已重新接管（判定生效）' -ForegroundColor Green
        exit 0
    }

    Write-Host '❌ 日志里没有「副屏选择已变更，重新接管。」' -ForegroundColor Red
    Write-Host '--- 最近日志 ---'
    ($log -split "`n" | Select-Object -Last 30) | ForEach-Object { Write-Host $_ }
    exit 1
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
}
