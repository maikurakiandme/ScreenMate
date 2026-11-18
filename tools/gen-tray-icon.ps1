param(
    [string]$OutputDir = (Join-Path $PSScriptRoot "..\assets")
)

# 生成 ScreenMate 的两态托盘图标（多尺寸 ICO）：
#   tray.ico        正常模式：主屏空心描边 + 副屏灰蓝
#   tray-active.ico 接管模式：主屏亮蓝实心 + 副屏亮蓝
# 托盘是用户唯一长期看到的东西，两个状态必须一眼能分开。
# ASCII-only on purpose: Windows PowerShell 5.1 reads .ps1 as ANSI without BOM.
Add-Type -AssemblyName System.Drawing

$design = 64          # 设计基准尺寸
$ss = 4               # 超采样倍数（先画大再高质量缩小，边缘更干净）
$sizes = @(16, 20, 24, 32, 48, 64)

function New-Brush([int]$a, [int]$r, [int]$g, [int]$b) {
    return New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($a, $r, $g, $b))
}

function Draw-Icon {
    param([int]$Size, [bool]$Active)

    $big = New-Object System.Drawing.Bitmap(($Size * $ss), ($Size * $ss))
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($ss, $ss)

    if ($Active) {
        # 接管态：主屏亮蓝实心（副屏已被接管），外描白边保证在深色任务栏上也看得清
        $screen = New-Brush 255 59 158 255
        $edge = New-Brush 255 255 255 255
        $stand = New-Brush 255 59 158 255
        $side = New-Brush 255 59 158 255
    }
    else {
        # 正常态：主屏空心描边 + 灰蓝副屏（中间色调，浅色/深色任务栏都能看清）
        $screen = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0, 0, 0, 0))
        $edge = New-Brush 255 100 116 139
        $stand = New-Brush 255 100 116 139
        $side = New-Brush 255 100 116 139
    }

    # 主屏
    $pen = New-Object System.Drawing.Pen ($edge.Color), 4
    $g.FillRectangle($screen, 7, 17, 32, 23)
    $g.DrawRectangle($pen, 7, 17, 32, 23)
    # 支架
    $g.FillRectangle($stand, 19, 42, 8, 4)
    $g.FillRectangle($stand, 12, 46, 22, 4)
    # 副屏
    $g.FillRectangle($side, 45, 25, 13, 19)
    if ($Active) {
        $pen2 = New-Object System.Drawing.Pen ($edge.Color), 2
        $g.DrawRectangle($pen2, 45, 25, 13, 19)
        $pen2.Dispose()
    }

    $g.Dispose()
    $pen.Dispose()
    $screen.Dispose()
    $edge.Dispose()
    $stand.Dispose()
    $side.Dispose()

    # 高质量缩小到目标尺寸
    $small = New-Object System.Drawing.Bitmap($Size, $Size)
    $g2 = [System.Drawing.Graphics]::FromImage($small)
    $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g2.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g2.DrawImage($big, 0, 0, $Size, $Size)
    $g2.Dispose()
    $big.Dispose()
    return $small
}

function Get-DibBytes {
    param([System.Drawing.Bitmap]$Bitmap)

    # ICO 里的图像数据用经典的 DIB 格式：BITMAPINFOHEADER + 自下而上的 BGRA 像素 + AND 掩码。
    # （不用 PNG 压缩：现代 Windows 认，但 GDI+ 的 Icon.ToBitmap 会抛异常。）
    $size = $Bitmap.Width
    $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
    $data = $Bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    $stride = $size * 4
    $pixels = New-Object byte[] ($stride * $size)
    for ($row = 0; $row -lt $size; $row++) {
        $src = $data.Scan0.ToInt64() + ($row * $data.Stride)
        $dst = ($size - 1 - $row) * $stride   # DIB 是自下而上
        [System.Runtime.InteropServices.Marshal]::Copy([IntPtr]$src, $pixels, $dst, $stride)
    }
    $Bitmap.UnlockBits($data)

    $header = New-Object byte[] 40
    [Array]::Copy([BitConverter]::GetBytes([Int32]40), 0, $header, 0, 4)     # biSize
    [Array]::Copy([BitConverter]::GetBytes([Int32]$size), 0, $header, 4, 4)   # biWidth
    [Array]::Copy([BitConverter]::GetBytes([Int32]($size * 2)), 0, $header, 8, 4) # biHeight（XOR + AND）
    [Array]::Copy([BitConverter]::GetBytes([Int16]1), 0, $header, 12, 2)     # biPlanes
    [Array]::Copy([BitConverter]::GetBytes([Int16]32), 0, $header, 14, 2)    # biBitCount
    [Array]::Copy([BitConverter]::GetBytes([Int32]0), 0, $header, 16, 4)      # biCompression
    [Array]::Copy([BitConverter]::GetBytes([Int32]($stride * $size)), 0, $header, 20, 4) # biSizeImage

    # AND 掩码：1bpp，每行按 4 字节对齐，32bpp 图标下全 0（透明度靠 alpha 通道）
    $maskStride = [Math]::Ceiling($size / 32.0) * 4
    $mask = New-Object byte[] ($maskStride * $size)

    $result = New-Object byte[] (40 + $pixels.Length + $mask.Length)
    [Array]::Copy($header, 0, $result, 0, 40)
    [Array]::Copy($pixels, 0, $result, 40, $pixels.Length)
    [Array]::Copy($mask, 0, $result, 40 + $pixels.Length, $mask.Length)
    return $result
}

# 写多尺寸 ICO（ICONDIR + ICONDIRENTRY + DIB 图像数据）
function Write-Icon {
    param([string]$Path, [System.Collections.Generic.List[byte[]]]$Images, [int[]]$ImageSizes)

    $stream = [System.IO.File]::Create($Path)
    $writer = New-Object System.IO.BinaryWriter($stream)

    $writer.Write([UInt16]0)          # reserved
    $writer.Write([UInt16]1)          # type = icon
    $writer.Write([UInt16]$Images.Count)

    $offset = 6 + (16 * $Images.Count)
    for ($i = 0; $i -lt $Images.Count; $i++) {
        $size = $ImageSizes[$i]
        $byteSize = if ($size -ge 256) { 0 } else { $size }
        $writer.Write([byte]$byteSize)
        $writer.Write([byte]$byteSize)
        $writer.Write([byte]0)        # color count
        $writer.Write([byte]0)        # reserved
        $writer.Write([UInt16]1)      # planes
        $writer.Write([UInt16]32)     # bit count
        $writer.Write([UInt32]$Images[$i].Length)
        $writer.Write([UInt32]$offset)
        $offset += $Images[$i].Length
    }

    foreach ($img in $Images) {
        $writer.Write($img)
    }

    $writer.Dispose()
    $stream.Dispose()
}

$resolvedDir = [System.IO.Path]::GetFullPath($OutputDir)
if (-not (Test-Path $resolvedDir)) { New-Item -ItemType Directory -Path $resolvedDir -Force | Out-Null }

foreach ($variant in @(@{ Name = 'tray.ico'; Active = $false }, @{ Name = 'tray-active.ico'; Active = $true })) {
    $images = New-Object 'System.Collections.Generic.List[byte[]]'
    $imageSizes = New-Object 'System.Collections.Generic.List[int]'
    foreach ($size in $sizes) {
        $bmp = Draw-Icon -Size $size -Active $variant.Active
        $images.Add((Get-DibBytes -Bitmap $bmp))
        $imageSizes.Add($size)
        $bmp.Dispose()
    }
    $path = Join-Path $resolvedDir $variant.Name
    Write-Icon -Path $path -Images $images -ImageSizes $imageSizes
    Write-Host "Tray icon written: $path ($($sizes -join ', ') px)"
}
