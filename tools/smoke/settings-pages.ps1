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

# 共用片段：等实例退出 / 启动 / 找设置窗口 / 日志比对 / 安全收尾（见 common.ps1 的文件头）
. "$PSScriptRoot/common.ps1"

# ── 0. 等用户退出已安装的托盘实例（单实例互斥体占着就跑不了）────────────────
Wait-NoScreenMateInstance

# ── 1. 启动被测程序（--settings 开设置窗口；--diagnostics 让自检有输出）───────
$snapshot = Get-LogSnapshot -LogDir $LogDir
$proc = Start-SmokeApp -Exe $Exe
$win = Find-SettingsWindow -Process $proc

# ── 2. 逐个选中左侧菜单项（每个都会懒加载对应页面）──────────────────────────
$itemCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::TreeItem)

# 导航是扁平的（Windows 11 式层级）：插件的独立设置页从「插件」列表页下钻进，不再挂在导航树下。
# 2026-12-12 补齐：原来只点四个页，「常规 / 副屏 / 关于」没被覆盖（副屏的选窗弹窗、关于的开发者区都在这三页）。
$targets = @('常规', '外观', '副屏', '显示', '壁纸', '插件', '关于')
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

# 插件的独立设置页：从「插件」列表点第一个「设置」按钮下钻（构造 PluginPage）。
# 先选回「插件」页：上面的列表不保证以它结尾（按钮在插件列表页上才有）。
$items = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond)
foreach ($it in $items) {
    if ($it.Current.Name -like '*插件*') {
        $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 700
        break
    }
}

$btnCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Button)
$settingsBtn = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond) |
    Where-Object { $_.Current.Name -eq '设置' } | Select-Object -First 1
if ($settingsBtn) {
    try {
        $settingsBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 700
        $visited += '插件设置页'
    }
    catch {
        $failed += "插件设置页（$($_.Exception.Message)）"
    }
}
else {
    $failed += '插件设置页（列表里没有「设置」按钮）'
}

if ($proc.HasExited) { throw "点开插件设置页后进程崩溃了（exit=$($proc.ExitCode)）" }

Write-Host "已点开：$($visited -join ', ')"
if ($failed) { Write-Host "失败：$($failed -join '; ')" }

# ── 3. 看日志有没有异常（比对新增行，不是只看新文件）──────────────────────
Start-Sleep -Seconds 1
Write-LogProblems (Get-NewLogProblems -LogDir $LogDir -Snapshot $snapshot)

# ── 4. 正常关闭（不点保存 → 不动用户设置）+ 解除可能残留的光标裁剪 ────────
Close-SmokeApp -Process $proc
Write-Host '冒烟结束'
