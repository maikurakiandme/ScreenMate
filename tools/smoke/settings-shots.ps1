# 界面冒烟：把设置窗口逐页截图存盘（视觉整改后的人工目检用，docs/design/39）
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke\settings-shots.ps1
#       可加 -ShotDir <目录>（默认 .pi\generated-shots）
param(
    # 被测程序（默认 Debug 构建）；指向发布产物可验「装出来的版本」：
    #   -Exe dist\ScreenMate\ScreenMate.App.exe
    [string]$Exe,
    # 截图输出目录（产物，不进 git）
    [string]$ShotDir
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Exe) {
    $Exe = Join-Path $RepoRoot 'src/ScreenMate.App/bin/Debug/net10.0-windows/ScreenMate.App.exe'
}
if (-not $ShotDir) {
    $ShotDir = Join-Path $RepoRoot '.pi/generated-shots'
}
$LogDir = Join-Path $env:APPDATA 'ScreenMate\logs'
New-Item -ItemType Directory -Force -Path $ShotDir | Out-Null

if (-not (Test-Path $Exe)) { throw "找不到 $Exe" }

Add-Type -AssemblyName System.Windows.Forms, System.Drawing

if (-not ('SmokeWin' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SmokeWin {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
'@
}

. "$PSScriptRoot/common.ps1"

Wait-NoScreenMateInstance
$snapshot = Get-LogSnapshot -LogDir $LogDir
$proc = Start-SmokeApp -Exe $Exe
$win = Find-SettingsWindow -Process $proc

function Save-Shot([string]$file) {
    # 截**设置窗口所在区域**（不是主屏）：自动接管时设置窗口可能在副屏或被容器盖住。
    $r = $win.Current.BoundingRectangle
    $w = [int][Math]::Max(1, $r.Width)
    $h = [int][Math]::Max(1, $r.Height)
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.Left, [int]$r.Top, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $bmp.Save((Join-Path $ShotDir $file), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "截图：$file（${w}x${h}）"
}

# 接管模式下设置窗口可能被摆在副屏（被全屏容器盖住）→ 截图全黑。
# 先把它挪回主屏左上角并置前，再截。
function Move-SettingsWindowToPrimary {
    $handle = [IntPtr]$win.Current.NativeWindowHandle
    [void][SmokeWin]::ShowWindow($handle, 9)          # SW_RESTORE
    # SWP_NOSIZE(0x0001) | SWP_NOZORDER(0x0004)
    [void][SmokeWin]::SetWindowPos($handle, [IntPtr]::Zero, 40, 40, 0, 0, 0x0001 -bor 0x0004)
    [void][SmokeWin]::SetForegroundWindow($handle)
    Start-Sleep -Milliseconds 500
}

function Select-Nav([string]$name) {
    $itemCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::TreeItem)
    foreach ($it in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond)) {
        if ($it.Current.Name -like "*$name*") {
            $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 900
            return $true
        }
    }
    Write-Host "菜单项没找到：$name" -ForegroundColor Yellow
    return $false
}

function Invoke-Button([string]$name) {
    $btnCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    foreach ($b in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond)) {
        if ($b.Current.Name -like "*$name*") {
            # 用 Invoke 而不是「挪鼠标 + 回车」：回车会打到当前焦点 / 默认按钮上，可能误触发「保存」。
            $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 900
            return $true
        }
    }
    Write-Host "按钮没找到：$name" -ForegroundColor Yellow
    return $false
}

# 「技术细节」折叠区是 ToggleButton —— 它不支持 InvokePattern，要用 TogglePattern。
function Invoke-Toggle([string]$name) {
    $btnCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    foreach ($b in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond)) {
        if ($b.Current.Name -like "*$name*") {
            $toggle = $null
            if ($b.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$toggle)) {
                $toggle.Toggle()
                Start-Sleep -Milliseconds 700
                return $true
            }
            Write-Host "按钮不支持展开：$name" -ForegroundColor Yellow
            return $false
        }
    }
    Write-Host "折叠项没找到：$name" -ForegroundColor Yellow
    return $false
}

function Scroll-PageToBottom {
    $paneCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Pane)
    foreach ($pane in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $paneCond)) {
        $sp = $null
        if ($pane.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp)) {
            try { $sp.SetScrollPercent(-1, 100) } catch { }
        }
    }
    Start-Sleep -Milliseconds 700
}

Move-SettingsWindowToPrimary

try {
    # ---- 逐页截图（顺序 = 左侧菜单顺序）----
    $pages = @(
        @{ Nav = '常规'; File = '01-general.png' },
        @{ Nav = '外观'; File = '02-appearance.png' },
        @{ Nav = '副屏'; File = '03-secondary.png' },
        @{ Nav = '显示'; File = '04-display.png' },
        @{ Nav = '壁纸'; File = '05-wallpaper.png' },
        @{ Nav = '插件'; File = '06-plugins.png' },
        @{ Nav = '关于'; File = '07-about.png' }
    )

    foreach ($page in $pages) {
        Assert-SettingsWindowAlive -Window $win -Stage $page.Nav
        if (Select-Nav $page.Nav) {
            Save-Shot $page.File
        }
    }

    # ---- 「技术细节」折叠区（DetailsExpander）：展开一次，确认能展开、内容排版正常 ----
    Assert-SettingsWindowAlive -Window $win -Stage '副屏 / 技术细节'
    if (Select-Nav '副屏') {
        if (Invoke-Toggle '技术细节') {
            Save-Shot '03b-secondary-details.png'
        }
    }

    # ---- 插件独立设置页：从「插件」列表下钻进各插件（Windows 11 式层级），每个截两张：顶部 + 滚到底 ----
    # 入口 = 行上的「设置」按钮（条目本身也可点，但 UIA 用按钮最稳）；返回 = 「返回插件列表」按钮。
    $index = 10
    for ($i = 0; ; $i++) {
        Assert-SettingsWindowAlive -Window $win -Stage '插件列表'
        if (-not (Select-Nav '插件')) { break }

        $btnCond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Button)
        $settingsButtons = @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond) |
            Where-Object { $_.Current.Name -eq '设置' })
        if ($i -ge $settingsButtons.Count) { break }

        try {
            $settingsButtons[$i].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 900
            Save-Shot ("{0:d2}-plugin-{1}.png" -f $index, ($i + 1))
            Scroll-PageToBottom
            Save-Shot ("{0:d2}-plugin-{1}-bottom.png" -f $index, ($i + 1))
            $index++

            # 回列表再点下一个（下钻页的返回按钮）。
            if (-not (Invoke-Button '返回插件列表')) { break }
        }
        catch {
            Write-Host "点开第 $($i + 1) 个插件页失败（$($_.Exception.Message)）" -ForegroundColor Yellow
            break
        }
    }

    # ---- 主题化对话框（ContentDialog）目检：「显示」页 → 点「重置为网格」→ 应弹确认弹窗 ----
    # 这一步**不写任何设置**（确认弹窗只改内存草稿，点「保存」才生效；且这里点「是/否」都行）。
    # （2026-12-12：场景区的空名校验改成了内联状态行，不再弹窗 —— 对话框目检改走重置确认。）
    Assert-SettingsWindowAlive -Window $win -Stage '对话框'
    if (Select-Nav '显示') {
        if (Invoke-Button '重置为网格') {
            Save-Shot '20-dialog.png'
        }

        if (-not (Close-ModalDialog -Process $proc -SettingsWindow $win)) {
            Write-Host '（没找到对话框：确认弹窗可能没弹出）' -ForegroundColor Yellow
        }
        Start-Sleep -Milliseconds 700
    }

    if ($proc.HasExited) { throw "交互过程中进程崩溃（exit=$($proc.ExitCode)）" }

    Start-Sleep -Seconds 1
    Write-LogProblems (Get-NewLogProblems -LogDir $LogDir -Snapshot $snapshot)
}
finally {
    # 失败也要收尾：实例留在跑 → 光标被关在主屏、显示布局停在「无接缝」的临时位置
    # （2026-12-10 踩过：脚本中途抛错，手工杀进程后还得跑 --seam-restore 还原）。
    Close-SmokeApp -Process $proc
}

Write-Host "截图目录：$ShotDir"
