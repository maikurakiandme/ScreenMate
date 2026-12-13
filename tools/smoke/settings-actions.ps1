# 界面冒烟：设置页「内容预设创建」的校验路径（鼠标点击按钮 → 截图 → 回车关弹窗）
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

# 用例 1：「显示」页的内容预设 → 名称留空 → 点「存为预设」→ 状态行提示「先给预设起个名字。」（不再弹窗）
# （2026-12-12 交互重做：起名与保存同排，空名走内联状态行 + 焦点回输入框，不弹窗打断。）
Write-Host '--- 用例 1：内容预设创建（空名校验，内联提示）---'
Assert-SettingsWindowAlive -Window $win -Stage '用例 1 开始'
[void](Select-Nav '显示')
[void](Save-Shot '1-display-page.png')
[void](Click-Button '存为预设')
[void](Save-Shot '2-scene-empty-name-inline.png')
# 新交互不弹对话框：若弹了说明校验路径回退了（黄色提醒不阻断）。
if (Close-ModalDialog -Process $proc -SettingsWindow $win) {
    Write-Host '（意外弹了对话框：空名校验应走内联状态行）' -ForegroundColor Yellow
}
Start-Sleep -Milliseconds 700

if ($proc.HasExited) { throw "交互过程中进程崩溃（exit=$($proc.ExitCode)）" }

Start-Sleep -Seconds 1
Write-LogProblems (Get-NewLogProblems -LogDir $LogDir -Snapshot $snapshot)

Close-SmokeApp -Process $proc
Write-Host '交互冒烟结束'
