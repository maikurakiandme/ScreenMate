# 界面冒烟：设置页「场景创建」「定时添加」的校验路径（鼠标点击按钮 → 截图 → 回车关弹窗）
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
$ShotDir = Join-Path $RepoRoot '.pi/generated-smoke'
New-Item -ItemType Directory -Force -Path $ShotDir | Out-Null

if (Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) { throw '还有实例在跑' }

Add-Type -AssemblyName System.Windows.Forms, System.Drawing

. "$PSScriptRoot/common.ps1"

Wait-NoScreenMateInstance
$snapshot = Get-LogSnapshot -LogDir $LogDir
$proc = Start-SmokeApp -Exe $Exe
$win = Find-SettingsWindow -Process $proc

function Select-Nav([string]$name) {
    $itemCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::TreeItem)
    foreach ($it in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond)) {
        if ($it.Current.Name -like "*$name*") {
            $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 800; return $true
        }
    }
    Write-Host "菜单项没找到：$name"; return $false
}

function Click-Button([string]$name) {
    $btnCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    foreach ($b in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond)) {
        if ($b.Current.Name -like "*$name*") {
            # 用 Invoke 而不是「挪鼠标 + 回车」：回车会打到**当前焦点/默认按钮**上，
            # 焦点不在目标按钮时就会点错（最坏情况：误触发「保存」把用户设置写掉）。
            $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 900
            return $true
        }
    }
    Write-Host "按钮没找到：$name"; return $false
}

function Save-Shot([string]$file) {
    # 截**设置窗口所在区域**（不是主屏）：自动接管时设置窗口可能在副屏或被容器盖住，
    # 截主屏只会截到别的窗口（2026-12-04 实际踩到：四张截图全是终端）。
    $r = $win.Current.BoundingRectangle
    $w = [int][Math]::Max(1, $r.Width)
    $h = [int][Math]::Max(1, $r.Height)
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.Left, [int]$r.Top, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $bmp.Save((Join-Path $ShotDir $file), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "截图：$file（窗口区域 $([int]$r.Left),$([int]$r.Top) ${w}x${h}）"
}

# 用例 1：场景页 → 名称留空 → 点「从当前设置创建」→ 应弹「请先在「名称」里填场景名。」
Write-Host '--- 用例 1：场景创建（空名校验）---'
Assert-SettingsWindowAlive -Window $win -Stage '用例 1 开始'
[void](Select-Nav '场景')
[void](Save-Shot '1-scenes-page.png')
[void](Click-Button '从当前设置创建')
[void](Save-Shot '2-scene-empty-name-dialog.png')
if (-not (Close-ModalDialog -Process $proc -SettingsWindow $win)) { Write-Host '（没找到对话框：校验提示可能没弹出）' -ForegroundColor Yellow }
Start-Sleep -Milliseconds 700

# 用例 2：定时页 → 时间留空 → 点「添加」→ 应弹「时间格式不对…」
Write-Host '--- 用例 2：定时添加（时间校验）---'
Assert-SettingsWindowAlive -Window $win -Stage '用例 2 开始'
[void](Select-Nav '定时')
[void](Save-Shot '3-schedule-page.png')
[void](Click-Button '添加')
[void](Save-Shot '4-schedule-invalid-time-dialog.png')
if (-not (Close-ModalDialog -Process $proc -SettingsWindow $win)) { Write-Host '（没找到对话框：校验提示可能没弹出）' -ForegroundColor Yellow }
Start-Sleep -Milliseconds 700

if ($proc.HasExited) { throw "交互过程中进程崩溃（exit=$($proc.ExitCode)）" }

Start-Sleep -Seconds 1
Write-LogProblems (Get-NewLogProblems -LogDir $LogDir -Snapshot $snapshot)

Close-SmokeApp -Process $proc
Write-Host '交互冒烟结束'
