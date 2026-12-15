# 100 卡压测批量对比（docs/research/10-scale-to-100-plugins.md §6）。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-probe.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-probe.ps1 -Cards 100 -Sizes 1920x1080,2560x1440,3840x2160
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-probe.ps1 -Exe dist\ScreenMate\ScreenMate.App.exe
#
# 说明：
# - 尺寸参数是**目标物理像素**；探针按当前系统缩放换算成窗口 DIP（例如 200% 缩放的 3840x2160
#   会开 1920x1080 DIP 的窗口，WebView2 backing store 就是 3840x2160 物理像素）。
# - Windows 可能把窗口高度夹到屏幕高度以内（宽度不夹）。表格里给出**实际物理视口**
#   与「相对 4K 面积比」——要测满 4K 面积，可以用更宽的尺寸补（如 4540x2160）。
# - 每个尺寸跑一次 `ScreenMate.App.exe --perf-probe <卡片数> --size <WxH>`，结果从当天日志解析。
param(
    [int]$Cards = 100,
    [string[]]$Sizes = @('1920x1080', '2560x1440', '3840x2160', '4540x2160'),
    [string]$Exe,
    [int]$TimeoutSeconds = 60
)

# 通过 -File 调用时数组参数会变成单个逗号分隔字符串 → 统一拆开。
$Sizes = @($Sizes | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$RepoRoot = Split-Path -Parent $PSScriptRoot
if (-not $Exe) {
    $Exe = Join-Path $RepoRoot 'src\ScreenMate.App\bin\Release\net10.0-windows\ScreenMate.App.exe'
}
if (-not (Test-Path $Exe)) {
    throw "找不到 $Exe（先构建 Release：dotnet build ScreenMate.slnx -c Release）"
}

$LogFile = Join-Path $env:APPDATA ("ScreenMate\logs\screenmate-" + (Get-Date -Format 'yyyyMMdd') + ".log")
$Rows = @()

# 采集探针进程树（ScreenMate.App + WebView2 浏览器/渲染/GPU 子进程）的内存（MB）：
#   WS      = 工作集之和（含共享页，跨进程会重复计）
#   Private = 专用内存之和（更接近「这个进程组真占了多少」）
function Get-TreeMemoryMB {
    param([int]$RootPid)
    try {
        $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId -ErrorAction Stop
        $byParent = @{}
        foreach ($p in $all) {
            $id = [int]$p.ProcessId
            $ppid = [int]$p.ParentProcessId
            if (-not $byParent.ContainsKey($ppid)) { $byParent[$ppid] = New-Object System.Collections.ArrayList }
            [void]$byParent[$ppid].Add($id)
        }
        $ws = [int64]0
        $priv = [int64]0
        $queue = New-Object System.Collections.Queue
        $queue.Enqueue($RootPid)
        $seen = New-Object 'System.Collections.Generic.HashSet[int]'
        while ($queue.Count -gt 0) {
            $id = [int]$queue.Dequeue()
            if (-not $seen.Add($id)) { continue }
            $gp = Get-Process -Id $id -ErrorAction SilentlyContinue
            if ($gp) {
                $ws += [int64]$gp.WorkingSet64
                $priv += [int64]$gp.PrivateMemorySize64
            }
            if ($byParent.ContainsKey($id)) {
                foreach ($child in $byParent[$id]) { $queue.Enqueue([int]$child) }
            }
        }
        return [pscustomobject]@{ WS = [math]::Round($ws / 1MB, 0); Private = [math]::Round($priv / 1MB, 0) }
    }
    catch { return $null }
}

foreach ($size in $Sizes) {
    $before = if (Test-Path $LogFile) { (Get-Content -Encoding UTF8 $LogFile).Count } else { 0 }

    $proc = Start-Process -FilePath $Exe -ArgumentList @('--perf-probe', "$Cards", '--size', $size) -PassThru
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $memPeakMB = $null
    $memLastMB = $null
    $privPeakMB = $null
    while (-not $proc.HasExited -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 600
        $mem = Get-TreeMemoryMB -RootPid $proc.Id
        if ($null -ne $mem -and $mem.WS -gt 0) {
            $memLastMB = $mem.WS
            if ($null -eq $memPeakMB -or $mem.WS -gt $memPeakMB) { $memPeakMB = $mem.WS }
            if ($null -eq $privPeakMB -or $mem.Private -gt $privPeakMB) { $privPeakMB = $mem.Private }
        }
    }
    if (-not $proc.HasExited) {
        try { $proc.Kill() } catch { }
        Write-Host "[$size] 超时（${TimeoutSeconds}s），已结束探针进程" -ForegroundColor Yellow
        continue
    }

    $lines = if (Test-Path $LogFile) { Get-Content -Encoding UTF8 $LogFile | Select-Object -Skip $before } else { @() }
    $reportLine = $lines | Where-Object { $_.Contains("[perf-probe] size=$size report ") } | Select-Object -Last 1
    $cdpLine = $lines | Where-Object { $_.Contains("[perf-probe] size=$size cdp ") } | Select-Object -Last 1

    if (-not $reportLine) {
        Write-Host "[$size] 没拿到报告（看看日志：$LogFile）" -ForegroundColor Yellow
        continue
    }

    $report = $reportLine.Substring($reportLine.IndexOf(" report ") + 8) | ConvertFrom-Json
    $cdp = $null
    if ($cdpLine) {
        $cdp = $cdpLine.Substring($cdpLine.IndexOf(" cdp ") + 5) | ConvertFrom-Json
    }

    $physicalW = [math]::Round($report.viewport.w * $report.viewport.dpr)
    $physicalH = [math]::Round($report.viewport.h * $report.viewport.dpr)
    $areaMP = [math]::Round(($physicalW * $physicalH) / 1000000, 2)
    $areaVs4k = [math]::Round((($physicalW * $physicalH) / (3840.0 * 2160.0)), 2)

    $heapMB = $null
    if ($report.memory) { $heapMB = $report.memory.usedMB }
    $degrade = $null
    if ($report.effects) { $degrade = $report.effects.degradeLevel }
    $taskDur = $null
    $layoutDur = $null
    $scriptDur = $null
    $nodes = $null
    if ($cdp) {
        $taskDur = [math]::Round($cdp.TaskDuration, 2)
        $layoutDur = [math]::Round($cdp.LayoutDuration, 2)
        $scriptDur = [math]::Round($cdp.ScriptDuration, 2)
        $nodes = $cdp.Nodes
    }

    $Rows += [pscustomobject]@{
        Requested      = $size
        Physical       = "${physicalW}x${physicalH}"
        AreaVs4K       = $areaVs4k
        Cards          = $report.cards
        FrameP50Ms     = $report.frameP50Ms
        FrameP95Ms     = $report.frameP95Ms
        FrameMaxMs     = $report.frameMaxMs
        LongTasks      = $report.longTasks
        JSHeapMB       = $heapMB
        MemPeakMB      = $memPeakMB
        MemLastMB      = $memLastMB
        PrivPeakMB     = $privPeakMB
        Degrade        = $degrade
        TaskDurS       = $taskDur
        LayoutDurS     = $layoutDur
        ScriptDurS     = $scriptDur
        Nodes          = $nodes
    }

    Write-Host "[$size] 物理 ${physicalW}x${physicalH}（4K 面积 $([math]::Round($areaVs4k * 100))%）p95 $($report.frameP95Ms)ms long $($report.longTasks) task $taskDur s 内存 峰值/末值 $memPeakMB / $memLastMB MB，专用峰值 $privPeakMB MB" -ForegroundColor Cyan
}

Write-Host ''
if ($Rows.Count -gt 0) {
    $fmt = "{0,-10} {1,-11} {2,8} {3,6} {4,7} {5,7} {6,7} {7,6} {8,7} {9,8} {10,8} {11,8} {12,7} {13,8} {14,7} {15,6}"
    Write-Host ($fmt -f 'Requested','Physical','Vs4K','Cards','p50ms','p95ms','maxms','Long','HeapMB','MemPeak','MemLast','PrivPeak','Degr','TaskDur','Layout','Nodes')
    foreach ($r in $Rows) {
        Write-Host ($fmt -f `
            $r.Requested,$r.Physical,$r.AreaVs4K,$r.Cards,$r.FrameP50Ms,$r.FrameP95Ms,$r.FrameMaxMs,$r.LongTasks,$r.JSHeapMB,$r.MemPeakMB,$r.MemLastMB,$r.PrivPeakMB,$r.Degrade,$r.TaskDurS,$r.LayoutDurS,$r.Nodes)
    }
    Write-Host ''
    Write-Host '判据（docs/research/10）：60fps 预算 16.7ms；p95 接近或超过 16.7ms 就该调档位/预算。' -ForegroundColor DarkGray
    Write-Host '  - Vs4K = 实际物理像素面积 / 3840×2160；要按 4K 面积评估，看最接近 1.00 的那行。'
    Write-Host '  - 若高度被窗口上限夹住，用更宽的尺寸补面积（例如 4540x2160 ≈ 4540x1830 = 4K 面积）。'
    Write-Host '  - TaskDur = CDP TaskDuration（8s 采样窗口内主线程任务累计秒数，越小越好）；Degr = 自动降级等级（0 正常）。'
    Write-Host '  - MemPeak/MemLast = 探针进程树工作集峰值/末次采样（含共享页）；PrivPeak = 专用内存峰值（更接近真实占用）；HeapMB = 页面 JS 堆。'
}
