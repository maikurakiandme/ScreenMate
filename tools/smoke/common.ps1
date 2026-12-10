# 界面冒烟脚本的共用片段（2026-12-04 抽出来）。
#
# 三个脚本（settings-pages / settings-actions / plugin-examples）原来各自复制了一份
# 「等实例退出 → 启动 → 找窗口 → 查日志 → 收尾」，其中三处是真问题：
#
#  ① **找窗口用 FindFirst**：接管模式下进程的第一个顶层窗口是副屏容器（WebView2），
#     不是设置窗口 → 「菜单项没找到」×5，冒烟形同虚设（2026-12-04 实际踩到）。
#     现在：优先找**含导航树（TreeItem）**的窗口。
#  ② **日志检查只看「新创建的文件」**：当天的日志文件早就存在 → 被 `continue` 跳过，
#     「日志：未见 ERROR / 异常」其实什么都没查。现在按**行数快照**比对新增行。
#  ③ **收尾强杀进程**：`Stop-Process -Force` 不跑 OnExit，而 ClipCursor 是**会话级**的
#     → 接管模式下会给用户留下一个被关在主屏里的鼠标。现在收尾无条件解除一次裁剪。
#
# 用法：各脚本 `. "$PSScriptRoot/common.ps1"`。

function Wait-NoScreenMateInstance {
    $deadline = (Get-Date).AddSeconds(120)
    while ((Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Write-Host '等待已安装的 ScreenMate 退出…（托盘右键「退出」）'
        Start-Sleep -Seconds 3
    }

    if (Get-Process -Name 'ScreenMate.App' -ErrorAction SilentlyContinue) {
        throw '还有 ScreenMate 实例在跑，放弃冒烟（不强制杀用户进程）'
    }
}

function Start-SmokeApp {
    param(
        [Parameter(Mandatory)][string]$Exe,
        [string[]]$Arguments = @('--settings', '--diagnostics'),
        [int]$WarmupSeconds = 6
    )

    if (-not (Test-Path $Exe)) { throw "找不到 $Exe" }

    $proc = Start-Process -FilePath $Exe -ArgumentList $Arguments -PassThru
    Write-Host "已启动：PID $($proc.Id)（$($Arguments -join ' ')）"
    Start-Sleep -Seconds $WarmupSeconds

    if ($proc.HasExited) { throw "被测程序启动即退出（exit=$($proc.ExitCode)）" }

    return $proc
}

<#
.SYNOPSIS
    找被测进程的**设置窗口**：优先取含导航树（TreeItem）的顶层窗口。
.DESCRIPTION
    接管模式下进程会有多个顶层窗口（副屏容器 / 设置窗口 / 工具窗口），
    第一个往往不是设置窗口 —— 那时菜单项一个都找不到。
#>
function Find-SettingsWindow {
    param([Parameter(Mandatory)][System.Diagnostics.Process]$Process)

    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $pidCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $Process.Id)
    $itemCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::TreeItem)

    for ($i = 0; $i -lt 20; $i++) {
        foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCond)) {
            if ($w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond).Count -gt 0) {
                Write-Host "窗口：$($w.Current.Name)（含导航树）"
                return $w
            }
        }

        Start-Sleep -Milliseconds 500
    }

    $fallback = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $pidCond)
    if (-not $fallback) { throw '找不到被测程序的窗口' }

    Write-Host "警告：没找到含导航树的窗口，退回第一个窗口「$($fallback.Current.Name)」（菜单项可能找不到）" -ForegroundColor Yellow
    return $fallback
}

<#
.SYNOPSIS
    记录日志目录里每个文件的行数（之后用 Get-NewLogProblems 比对新增行）。
#>
function Get-LogSnapshot {
    param([Parameter(Mandatory)][string]$LogDir)

    $counts = @{}
    foreach ($f in (Get-ChildItem $LogDir -Filter '*.log' -ErrorAction SilentlyContinue)) {
        $counts[$f.FullName] = @(Get-Content $f.FullName -Encoding UTF8 -ErrorAction SilentlyContinue).Count
    }

    return $counts
}

<#
.SYNOPSIS
    返回自快照以来新增日志行里的异常（ERROR / Exception / 未处理 / 崩溃）。
.DESCRIPTION
    以前只看「新创建的文件」，当天的日志已存在就被跳过 → 「未见 ERROR」等于没查。
#>
function Get-NewLogProblems {
    param(
        [Parameter(Mandatory)][string]$LogDir,
        [Parameter(Mandatory)][hashtable]$Snapshot
    )

    $problems = @()
    foreach ($f in (Get-ChildItem $LogDir -Filter '*.log' -ErrorAction SilentlyContinue)) {
        $lines = @(Get-Content $f.FullName -Encoding UTF8 -ErrorAction SilentlyContinue)
        $before = if ($Snapshot.ContainsKey($f.FullName)) { [int]$Snapshot[$f.FullName] } else { 0 }
        if ($lines.Count -le $before) { continue }

        $new = $lines[$before..($lines.Count - 1)]

        # ERROR 必须**区分大小写**（-cmatch）：日志里满是 `error=Unknown` / `WebErrorStatus` 这类小写 error，
        # 不区分大小写会把正常行全当成异常（2026-12-04 实际误报过）。
        $bad = $new | Where-Object {
            $_ -cmatch '\]\s*ERROR\b' -or $_ -match 'Exception|未处理|崩溃'
        }
        if ($bad) { $problems += ($bad | Select-Object -First 10) }
    }

    return $problems
}

function Write-LogProblems {
    param([string[]]$Problems)

    if ($Problems -and $Problems.Count -gt 0) {
        Write-Host '--- 日志里的异常 ---' -ForegroundColor Red
        $Problems | ForEach-Object { Write-Host $_ }
    }
    else {
        Write-Host '日志：新增行里没有 ERROR / 异常'
    }
}

<#
.SYNOPSIS
    关掉被测进程弹出的模态对话框（点它的「确定 / OK / 是」按钮）。
.DESCRIPTION
    <b>不要用 SendKeys '{ENTER}' 关对话框</b>（2026-12-04 踩到）：对话框已经关掉的情况下，
    回车会打到设置窗口的**默认按钮（保存）**上 → 窗口直接关闭（实测 TreeItem 从 16 变 0），
    轻则后面的用例全部「菜单项没找到」，重则**误保存用户的设置**。
    这里改为「找到对话框窗口 → 点它的确定按钮」，找不到就什么都不做。
.OUTPUTS
    bool：真的关掉了一个对话框。
#>
function Close-ModalDialog {
    param(
        [Parameter(Mandatory)][System.Diagnostics.Process]$Process,
        $SettingsWindow
    )

    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $pidCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $Process.Id)
    $winCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Window)
    $btnCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $treeCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::TreeItem)

    function Test-IsModalWindow($element) {
        try {
            $pattern = $element.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
            return [bool]$pattern.Current.IsModal
        }
        catch {
            return $false
        }
    }

    function Invoke-Safely($button) {
        try {
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return $true
        }
        catch {
            return $false
        }
    }

    # 候选容器：进程的所有顶层窗口 + 设置窗口子树里的嵌套 Window
    #（被拥有的对话框在 UIA 树里可能挂在宿主窗口**下面**，不只是桌面的直接子窗口）。
    $candidates = New-Object System.Collections.Generic.List[object]
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCond)) {
        $candidates.Add($w)
    }

    if ($SettingsWindow) {
        foreach ($w in $SettingsWindow.FindAll([System.Windows.Automation.TreeScope]::Descendants, $winCond)) {
            $candidates.Add($w)
        }
    }

    # 去掉设置窗口自己（它有导航树，对话框没有）。
    $usable = @()
    foreach ($w in $candidates) {
        try {
            if ($w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $treeCond).Count -gt 0) { continue }
            $buttons = @($w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $btnCond))
            if ($buttons.Count -eq 0) { continue }
            $usable += [pscustomobject]@{ Window = $w; Buttons = $buttons; IsModal = (Test-IsModalWindow $w) }
        }
        catch {
            # 窗口在枚举途中没了 / 元素过期 → 跳过。
        }
    }

    # **第一轮：按钮名对得上就点**（确定 / OK / 是 / 好；Win32 MessageBox 的可访问名可能是「确 定」，先去空格）。
    # 先扫完所有候选再考虑兜底：副屏容器里的 WebView2（仪表盘）也是进程的顶层窗口、也没有导航树，
    # 而且可能刚好只有一个可见按钮（待办的「＋ 添加」）——旧的「单按钮兜底」会把那个按钮当「确定」点掉
    # （2026-12-10 实测：关对话框时点了仪表盘上的「＋ 添加」）。
    foreach ($c in $usable) {
        $ok = $c.Buttons | Where-Object {
            ($_.Current.Name -replace '\s', '') -match '^(确定|OK|是|好)$'
        } | Select-Object -First 1

        if ($ok -and (Invoke-Safely $ok)) {
            Start-Sleep -Milliseconds 600
            Write-Host "已关闭对话框「$($c.Window.Current.Name)」（点了「$($ok.Current.Name)」）"
            return $true
        }
    }

    # **第二轮兜底：只有一个按钮的模态窗口**（按钮名可能是「Button」之类）。
    foreach ($c in $usable) {
        if ($c.IsModal -and $c.Buttons.Count -eq 1 -and (Invoke-Safely $c.Buttons[0])) {
            Start-Sleep -Milliseconds 600
            Write-Host "已关闭对话框「$($c.Window.Current.Name)」（单按钮兜底）"
            return $true
        }
    }

    return $false
}

<#
.SYNOPSIS
    断言设置窗口还在（导航树还在）；不在就抛，避免后面一串「菜单项没找到」掩盖真因。
#>
function Assert-SettingsWindowAlive {
    param(
        [Parameter(Mandatory)]$Window,
        [string]$Stage = ''
    )

    $itemCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::TreeItem)

    if ($Window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCond).Count -eq 0) {
        throw "设置窗口的导航树不见了（$Stage）—— 多半是被回车/默认按钮关掉了。已中止，避免误操作用户设置。"
    }
}

<#
.SYNOPSIS
    无条件解除一次光标裁剪（没裁剪时是空操作），并用「光标能不能移到虚拟桌面远角」验证。
.DESCRIPTION
    强杀进程不会跑 OnExit，而 ClipCursor 是**会话级**的 → 接管模式下冒烟收尾会把用户的鼠标
    关在主屏里。

    <para><b>为什么用「移动光标」验证，而不是比较矩形</b>：宿主进程已经设过 DPI 感知上下文，
    这时再调 SetProcessDpiAwarenessContext 会失败 → GetClipCursor 与 GetSystemMetrics 可能
    一个给物理像素、一个给虚拟化像素（实测：裁剪读回 5440x1800、虚拟桌面读回 2720x900），
    一比较就误判成「被裁剪」。而 SetCursorPos / GetCursorPos 走的是同一套坐标，
    「移到远角再读回」是纯功能性判据，不受单位混用影响。</para>
#>
function Release-CursorClipSafely {
    if (-not ('SmokeClip' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SmokeClip {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetClipCursor(out RECT r);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool ClipCursor(IntPtr lpRect);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetCursorPos(int x, int y);
}
'@
    }

    $before = New-Object SmokeClip+RECT
    [void][SmokeClip]::GetClipCursor([ref]$before)

    # 无条件解除：没被裁剪时是空操作；被裁剪时这一步才是救命的。
    [void][SmokeClip]::ClipCursor([IntPtr]::Zero)

    # 功能性验证：把光标移到虚拟桌面远角，再读回。到位 = 没被关住。
    $vw = [SmokeClip]::GetSystemMetrics(78)
    $vh = [SmokeClip]::GetSystemMetrics(79)
    $targetX = [Math]::Max(0, $vw - 20)
    $targetY = [Math]::Max(0, $vh - 20)
    [void][SmokeClip]::SetCursorPos($targetX, $targetY)
    Start-Sleep -Milliseconds 200

    $now = New-Object SmokeClip+POINT
    [void][SmokeClip]::GetCursorPos([ref]$now)

    if ([Math]::Abs($now.X - $targetX) -le 2 -and [Math]::Abs($now.Y - $targetY) -le 2) {
        Write-Host "光标自由（已移到 $($now.X),$($now.Y)；解除前裁剪矩形读数 $($before.Left),$($before.Top) - $($before.Right),$($before.Bottom)）"
    }
    else {
        Write-Host "警告：光标被关在某个矩形里（目标 $targetX,$targetY，实际 $($now.X),$($now.Y)）。" -ForegroundColor Red
        Write-Host '      跑 tools\emergency\release-cursor.ps1 脱困。' -ForegroundColor Red
    }
}

<#
.SYNOPSIS
    收尾：正常关窗口 → 还不退就按**精确 PID** 杀 → 解除光标裁剪。
.DESCRIPTION
    绝不按镜像名杀（会把用户正在跑的正式实例一起杀掉）。
#>
function Close-SmokeApp {
    param([Parameter(Mandatory)][System.Diagnostics.Process]$Process)

    [void]$Process.CloseMainWindow()
    Start-Sleep -Seconds 2
    if (-not $Process.HasExited) {
        Write-Host "窗口没关掉 → 按精确 PID $($Process.Id) 结束"
        Stop-Process -Id $Process.Id -Force
    }

    Start-Sleep -Milliseconds 500
    Release-CursorClipSafely
}
