# 界面冒烟（需要本机真实桌面会话；不入 CI）：设置窗口四个改过的页面能否正常构造（不接管光标、不写用户设置）
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\settings-pages.ps1
param(
    # 被测程序（默认 Debug 构建）；指向发布产物可验「装出来的版本」：
    #   -Exe dist\ScreenMate\ScreenMate.App.exe
    [string]$Exe
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Exe) {
    $Exe = Join-Path $RepoRoot 'src/ScreenMate.App/bin/Debug/net10.0-windows/ScreenMate.App.exe'
}
$LogDir = Join-Path $env:APPDATA 'ScreenMate\logs'

if (-not (Test-Path $Exe)) { throw "找不到 $Exe" }

# ── 0. 等用户退出已安装的托盘实例（单实例互斥体占着就跑不了）────────────────
$deadline = (Get-Date).AddSeconds(120)
while ((Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
    Write-Host '等待已安装的 ScreenMate 退出…（托盘右键「退出」）'
    Start-Sleep -Seconds 3
}
$running = Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue
if ($running) { throw '还有 ScreenMate 实例在跑，放弃冒烟（不强制杀用户进程）' }

# ── 1. 启动被测程序（--settings 开设置窗口；--diagnostics 让自检有输出）───────
$before = Get-ChildItem $LogDir -Filter '*.log' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName
$proc = Start-Process -FilePath $Exe -ArgumentList '--settings', '--diagnostics' -PassThru
Write-Host "已启动：PID $($proc.Id)"
Start-Sleep -Seconds 6

if ($proc.HasExited) { throw "被测程序启动即退出（exit=$($proc.ExitCode)）" }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$root = [System.Windows.Automation.AutomationElement]::RootElement
$pidCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)

$win = $null
for ($i = 0; $i -lt 20 -and -not $win; $i++) {
    $win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $pidCond)
    if (-not $win) { Start-Sleep -Milliseconds 500 }
}
if (-not $win) { throw '找不到被测程序的窗口' }
Write-Host "窗口：$($win.Current.Name)"

# ── 2. 逐个选中左侧菜单项（每个都会懒加载对应页面）──────────────────────────
$itemCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::TreeItem)

$targets = @('壁纸', '场景', '定时', '插件', 'Token 用量')
$visited = @()
$failed = @()

foreach ($name in $targets) {
    $items = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond)
    $target = $null
    foreach ($it in $items) {
        if ($it.Current.Name -like "*$name*") { $target = $it; break }
    }
    if (-not $target) { $failed += "$name（菜单项没找到）"; continue }

    try {
        # 先展开（有子节点的分组），再选中
        $expand = $null
        if ($target.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$expand)) {
            try { $expand.Expand() } catch { }
            Start-Sleep -Milliseconds 200
        }
        $sel = $target.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $sel.Select()
        Start-Sleep -Milliseconds 700
        $visited += $name
    }
    catch {
        $failed += "$name（$($_.Exception.Message)）"
    }

    if ($proc.HasExited) { throw "点开「$name」后进程崩溃了（exit=$($proc.ExitCode)）" }
}

Write-Host "已点开：$($visited -join ', ')"
if ($failed) { Write-Host "失败：$($failed -join '; ')" }

# ── 3. 看日志有没有异常 ───────────────────────────────────────────────────
Start-Sleep -Seconds 1
$after = Get-ChildItem $LogDir -Filter '*.log' -ErrorAction SilentlyContinue
$problems = @()
foreach ($f in $after) {
    if ($before -contains $f.FullName) { continue }
    $lines = Get-Content $f.FullName -Tail 200 -ErrorAction SilentlyContinue
    $bad = $lines | Where-Object { $_ -match 'ERROR|Exception|未处理|崩溃' }
    if ($bad) { $problems += ($bad | Select-Object -First 10) }
}
if ($problems) {
    Write-Host '--- 日志里的异常 ---'
    $problems | ForEach-Object { Write-Host $_ }
} else {
    Write-Host '日志：未见 ERROR / 异常'
}

# ── 4. 正常关闭（不点保存 → 不动用户设置）─────────────────────────────────
[void]$proc.CloseMainWindow()
Start-Sleep -Seconds 2
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
Write-Host '冒烟结束'
