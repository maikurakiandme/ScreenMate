# 界面冒烟：设置页「插件」页的示例插件区 + 一键安装（只用 UIA，不模拟键鼠，不抢前台）
param(
    # 被测程序（默认 Debug 构建）；指向发布产物可验「装出来的版本」：
    #   -Exe dist\ScreenMate\ScreenMate.App.exe
    [string]$Exe
)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Exe) {
    $Exe = Join-Path $RepoRoot 'src/ScreenMate.App/bin/Debug/net10.0-windows/ScreenMate.App.exe'
}
$LogDir = Join-Path $env:APPDATA 'ScreenMate\logs'
$UserPlugins = Join-Path $env:APPDATA 'ScreenMate\user-plugins'

if (Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) { throw '还有实例在跑' }

$beforePlugins = @(Get-ChildItem $UserPlugins -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
. "$PSScriptRoot/common.ps1"

Wait-NoScreenMateInstance
$snapshot = Get-LogSnapshot -LogDir $LogDir
$proc = Start-SmokeApp -Exe $Exe
$win = Find-SettingsWindow -Process $proc

# 选左侧「插件」菜单
$itemCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::TreeItem)
# 「插件」是分组父节点；它下面第一个子项（header 为空）才是插件总览页。
$group = $null
foreach ($it in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond)) {
    if ($it.Current.Name -like '*插件*') { $group = $it; break }
}
if (-not $group) { throw '找不到「插件」分组' }
$children = $group.FindAll([System.Windows.Automation.TreeScope]::Children, $itemCond)
Write-Host ("插件分组下的子项：" + (($children | ForEach-Object { "[$($_.Current.Name)]" }) -join ' '))
# 第一个子项就是插件总览页（BuildNavigation 里先加它，再加各插件自己的页）
$overview = $null
foreach ($child in $children) {
    if ([string]::IsNullOrWhiteSpace($child.Current.Name) -or $child.Current.Name -like '*插件*') { $overview = $child; break }
}
if (-not $overview -and $children.Count -gt 0) { $overview = $children[0] }
if (-not $overview) { throw '找不到插件总览页入口' }
$overview.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep -Milliseconds 1200
Write-Host '已打开「插件」页'

# 找「安装」按钮（示例区的）
$btnCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Button)
$installButtons = @()
foreach ($b in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond)) {
    if ($b.Current.Name -eq '安装') { $installButtons += $b }
}
Write-Host "示例区「安装」按钮数量：$($installButtons.Count)"
if ($installButtons.Count -eq 0) { throw '示例区没有「安装」按钮' }

$installButtons[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Seconds 2
if ($proc.HasExited) { throw '安装后进程崩溃了' }

$installed = @(Get-ChildItem $UserPlugins -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
Write-Host "用户插件目录现在有：$($installed -join ', ')"
$installed = @(Get-ChildItem $UserPlugins -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
Write-Host "用户插件目录现在有：$($installed -join ', ')"
$newly = @($installed | Where-Object { $beforePlugins -notcontains $_ })
if ($newly.Count -ne 1) { throw "预期新装 1 个示例插件，实际：$($newly -join ', ')" }
Write-Host "示例插件安装成功（$($newly[0])）"

# 卸载示例，恢复用户环境
$target = Join-Path $UserPlugins $newly[0]
Remove-Item -LiteralPath $target -Recurse -Force
$pluginSetting = Join-Path (Join-Path $env:APPDATA 'ScreenMate') (Join-Path 'plugin-settings' ($newly[0] + '.json'))
Remove-Item -LiteralPath $pluginSetting -Force -ErrorAction SilentlyContinue
Write-Host '已清理测试安装（恢复用户环境）'

Start-Sleep -Seconds 1
Write-LogProblems (Get-NewLogProblems -LogDir $LogDir -Snapshot $snapshot)

Close-SmokeApp -Process $proc
Write-Host '冒烟结束'
