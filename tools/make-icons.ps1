# 生成应用图标 assets/app.ico（Fluent 风格：强调色圆角方块 + 白色 Monitor 字形）。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icons.ps1
#
# 为什么要脚本生成而不是手绘位图：
#   · 图标形状 = Segoe Fluent Icons 的字形（与宿主 chrome 同一套图标语言，docs/design/40 §4）；
#   · 多尺寸帧（16/24/32/48/64/128/256）一次生成，缩放不糊；
#   · 托盘图标在运行时按主题 / 强调色渲染（App/Tray/TrayIconRenderer.cs），本脚本只负责应用图标。
#
# 输出是 DIB 帧的 .ico（BGRA + 全 0 的 AND 掩码），Windows 与 WPF 都能直接用。

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path -Parent $PSScriptRoot
$outPath = Join-Path $repoRoot 'assets/app.ico'

# 官方 brand[80]（= #0078D4）与白色字形。
$accent = [System.Drawing.Color]::FromArgb(255, 0, 120, 212)
$glyph = [char]0xE7F4
$sizes = @(16, 24, 32, 48, 64, 128, 256)

function New-Frame {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # 圆角方块底板（圆角随尺寸缩放，约 22% —— Win11 应用图标的观感）
    $radius = [Math]::Max(2, [int]($Size * 0.22))
    $diameter = $radius * 2
    $rect = New-Object System.Drawing.Rectangle(0, 0, $Size, $Size)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $diameter, $diameter, 180, 90)
    $path.AddArc($Size - $diameter, 0, $diameter, $diameter, 270, 90)
    $path.AddArc($Size - $diameter, $Size - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc(0, $Size - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    $brush = New-Object System.Drawing.SolidBrush($accent)
    $g.FillPath($brush, $path)

    # 白色 Monitor 字形，居中
    $font = New-Object System.Drawing.Font('Segoe Fluent Icons', ($Size * 0.58), [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $format = [System.Drawing.StringFormat]::GenericTypographic
    $text = $glyph.ToString()
    $measured = $g.MeasureString($text, $font, [System.Drawing.PointF]::Empty, $format)
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.DrawString($text, $font, $white, (($Size - $measured.Width) / 2), (($Size - $measured.Height) / 2), $format)

    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $pixels = New-Object byte[] ($stride * $Size)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $maskRow = [int]([Math]::Ceiling($Size / 32.0)) * 4
    $frame = New-Object byte[] (40 + ($Size * $Size * 4) + ($maskRow * $Size))
    $header = [System.BitConverter]::GetBytes([int]40)
    [Array]::Copy($header, 0, $frame, 0, 4)
    [Array]::Copy([System.BitConverter]::GetBytes([int]$Size), 0, $frame, 4, 4)
    [Array]::Copy([System.BitConverter]::GetBytes([int]($Size * 2)), 0, $frame, 8, 4)
    $frame[12] = 1
    $frame[14] = 32

    for ($row = 0; $row -lt $Size; $row++) {
        $sourceRow = $Size - 1 - $row
        [Array]::Copy($pixels, ($sourceRow * $stride), $frame, (40 + ($row * $Size * 4)), ($Size * 4))
    }

    $g.Dispose(); $bmp.Dispose(); $font.Dispose(); $brush.Dispose(); $white.Dispose(); $path.Dispose()
    return $frame
}

$frames = @()
foreach ($size in $sizes) { $frames += , (New-Frame -Size $size) }

$headerSize = 6 + (16 * $frames.Count)
$total = $headerSize
foreach ($f in $frames) { $total += $f.Length }
$ico = New-Object byte[] $total
$ico[2] = 1
$ico[4] = [byte]($frames.Count -band 0xFF)
$ico[5] = [byte](($frames.Count -shr 8) -band 0xFF)

$offset = $headerSize
for ($i = 0; $i -lt $frames.Count; $i++) {
    $entry = 6 + ($i * 16)
    $size = $sizes[$i]
    $ico[$entry] = [byte]($(if ($size -ge 256) { 0 } else { $size }))
    $ico[$entry + 1] = [byte]($(if ($size -ge 256) { 0 } else { $size }))
    $ico[$entry + 4] = 1
    $ico[$entry + 6] = 32
    [Array]::Copy([System.BitConverter]::GetBytes([int]$frames[$i].Length), 0, $ico, ($entry + 8), 4)
    [Array]::Copy([System.BitConverter]::GetBytes([int]$offset), 0, $ico, ($entry + 12), 4)
    [Array]::Copy($frames[$i], 0, $ico, $offset, $frames[$i].Length)
    $offset += $frames[$i].Length
}

[System.IO.File]::WriteAllBytes($outPath, $ico)
Write-Output "已生成 $outPath（$($frames.Count) 帧，$total 字节）"
