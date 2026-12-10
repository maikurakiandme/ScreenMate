# 生成 ScreenMate 的两态**静态**托盘图标（多尺寸 ICO）—— 运行时渲染失败时的回退。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File tools\gen-tray-icon.ps1
#
# 为什么重画（2026-12）：旧图标是「主屏方块 + 副屏方块」的造型、蓝 / 灰蓝两套颜色，
# 和运行时渲染器（App/Tray/TrayIconRenderer.cs：Monitor 字形 E7F4 + 主题色）不是一套语言 ——
# 渲染失败回退时图标会突然「变了个形状」，用户会以为换了程序。
# 现在两态**同形**（同一个 Monitor 字形），只靠颜色区分：空闲 = 中性灰，接管 = 品牌蓝。
#
# 静态图标没法跟随系统主题，所以空闲色取中性灰（浅色 / 深色任务栏上都看得清）。
# 运行时渲染的图标才是主力（跟随主题与强调色），见 docs/design/40 §4.4。

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $repoRoot 'assets'

# 与 TrayIconRenderer.DefaultSizes 一致。
$sizes = @(16, 20, 24, 32)

# 空闲 = 中性灰（grey54）；接管 = 官方 brand[80]（#0078D4）。
$idleColor = [System.Drawing.Color]::FromArgb(255, 138, 138, 138)
$activeColor = [System.Drawing.Color]::FromArgb(255, 0, 120, 212)
$glyph = [char]0xE7F4

function New-Frame {
    param([int]$Size, [System.Drawing.Color]$Color)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)

    $font = New-Object System.Drawing.Font('Segoe Fluent Icons', ($Size * 0.92), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $format = [System.Drawing.StringFormat]::GenericTypographic
    $text = $glyph.ToString()
    $measured = $g.MeasureString($text, $font, [System.Drawing.PointF]::Empty, $format)
    $brush = New-Object System.Drawing.SolidBrush($Color)
    $g.DrawString($text, $font, $brush, (($Size - $measured.Width) / 2), (($Size - $measured.Height) / 2), $format)

    $rect = New-Object System.Drawing.Rectangle(0, 0, $Size, $Size)
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $pixels = New-Object byte[] ($stride * $Size)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    # DIB 帧：BITMAPINFOHEADER + 自下而上的 BGRA + 全 0 的 AND 掩码（透明度走 alpha）。
    $maskRow = [int]([Math]::Ceiling($Size / 32.0)) * 4
    $frame = New-Object byte[] (40 + ($Size * $Size * 4) + ($maskRow * $Size))
    [Array]::Copy([System.BitConverter]::GetBytes([int]40), 0, $frame, 0, 4)
    [Array]::Copy([System.BitConverter]::GetBytes([int]$Size), 0, $frame, 4, 4)
    [Array]::Copy([System.BitConverter]::GetBytes([int]($Size * 2)), 0, $frame, 8, 4)
    $frame[12] = 1
    $frame[14] = 32

    for ($row = 0; $row -lt $Size; $row++) {
        $sourceRow = $Size - 1 - $row
        [Array]::Copy($pixels, ($sourceRow * $stride), $frame, (40 + ($row * $Size * 4)), ($Size * 4))
    }

    $g.Dispose(); $bmp.Dispose(); $font.Dispose(); $brush.Dispose()
    return $frame
}

function Write-Icon {
    param([string]$Path, [byte[][]]$Frames, [int[]]$ImageSizes)

    $headerSize = 6 + (16 * $Frames.Count)
    $total = $headerSize
    foreach ($f in $Frames) { $total += $f.Length }
    $ico = New-Object byte[] $total
    $ico[2] = 1
    $ico[4] = [byte]($Frames.Count -band 0xFF)
    $ico[5] = [byte](($Frames.Count -shr 8) -band 0xFF)

    $offset = $headerSize
    for ($i = 0; $i -lt $Frames.Count; $i++) {
        $entry = 6 + ($i * 16)
        $size = $ImageSizes[$i]
        $ico[$entry] = [byte]($(if ($size -ge 256) { 0 } else { $size }))
        $ico[$entry + 1] = [byte]($(if ($size -ge 256) { 0 } else { $size }))
        $ico[$entry + 4] = 1
        $ico[$entry + 6] = 32
        [Array]::Copy([System.BitConverter]::GetBytes([int]$Frames[$i].Length), 0, $ico, ($entry + 8), 4)
        [Array]::Copy([System.BitConverter]::GetBytes([int]$offset), 0, $ico, ($entry + 12), 4)
        [Array]::Copy($Frames[$i], 0, $ico, $offset, $Frames[$i].Length)
        $offset += $Frames[$i].Length
    }

    [System.IO.File]::WriteAllBytes($Path, $ico)
}

if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

foreach ($variant in @(
        @{ Name = 'tray.ico'; Color = $idleColor },
        @{ Name = 'tray-active.ico'; Color = $activeColor })) {

    $frames = @()
    foreach ($size in $sizes) { $frames += , (New-Frame -Size $size -Color $variant.Color) }

    $path = Join-Path $outDir $variant.Name
    Write-Icon -Path $path -Frames $frames -ImageSizes $sizes
    Write-Output "已生成 $path（$($sizes -join ', ') px）"
}
