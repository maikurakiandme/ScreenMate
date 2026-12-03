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

$before = @(Get-ChildItem $LogDir -Filter '*.log' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName)
$proc = Start-Process -FilePath $Exe -ArgumentList '--settings', '--diagnostics' -PassThru
Start-Sleep -Seconds 6
if ($proc.HasExited) { throw "启动即退出（exit=$($proc.ExitCode)）" }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$pidCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$win = $null
for ($i = 0; $i -lt 20 -and -not $win; $i++) {
    $win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $pidCond)
    if (-not $win) { Start-Sleep -Milliseconds 500 }
}
if (-not $win) { throw '找不到窗口' }
Write-Host "窗口：$($win.Current.Name)"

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
            $r = $b.Current.BoundingRectangle
            $x = [int]($r.Left + $r.Width / 2)
            $y = [int]($r.Top + $r.Height / 2)
            [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point($x, $y)
            Start-Sleep -Milliseconds 200
            [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
            Start-Sleep -Milliseconds 900
            return $true
        }
    }
    Write-Host "按钮没找到：$name"; return $false
}

function Save-Shot([string]$file) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $ShotDir $file), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "截图：$file"
}

# 用例 1：场景页 → 名称留空 → 点「从当前设置创建」→ 应弹「请先在「名称」里填场景名。」
Write-Host '--- 用例 1：场景创建（空名校验）---'
[void](Select-Nav '场景')
[void](Save-Shot '1-scenes-page.png')
[void](Click-Button '从当前设置创建')
[void](Save-Shot '2-scene-empty-name-dialog.png')
[System.Windows.Forms.SendKeys]::SendWait('{ENTER}')   # 关掉提示框
Start-Sleep -Milliseconds 700

# 用例 2：定时页 → 时间留空 → 点「添加」→ 应弹「时间格式不对…」
Write-Host '--- 用例 2：定时添加（时间校验）---'
[void](Select-Nav '定时')
[void](Save-Shot '3-schedule-page.png')
[void](Click-Button '添加')
[void](Save-Shot '4-schedule-invalid-time-dialog.png')
[System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
Start-Sleep -Milliseconds 700

if ($proc.HasExited) { throw "交互过程中进程崩溃（exit=$($proc.ExitCode)）" }

Start-Sleep -Seconds 1
$problems = @()
foreach ($f in (Get-ChildItem $LogDir -Filter '*.log' -ErrorAction SilentlyContinue)) {
    if ($before -contains $f.FullName) { continue }
    $bad = Get-Content $f.FullName -Tail 200 -ErrorAction SilentlyContinue |
        Where-Object { $_ -match 'ERROR|Exception|未处理|崩溃' }
    if ($bad) { $problems += ($bad | Select-Object -First 10) }
}
if ($problems) { Write-Host '--- 日志异常 ---'; $problems | ForEach-Object { Write-Host $_ } }
else { Write-Host '日志：未见 ERROR / 异常' }

[void]$proc.CloseMainWindow()
Start-Sleep -Seconds 2
if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
Write-Host '交互冒烟结束'
