param(
    [string]$OutputPath = (Join-Path $PSScriptRoot "..\assets\tray.ico")
)

# Generate the ScreenMate tray icon: primary monitor + secondary screen bar.
# ASCII-only on purpose: Windows PowerShell 5.1 reads .ps1 as ANSI without BOM.
Add-Type -AssemblyName System.Drawing

$size = 64
$bitmap = New-Object System.Drawing.Bitmap($size, $size)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([System.Drawing.Color]::Transparent)

$white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 255))
$accent = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 120, 170, 255))

# primary monitor outline
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 255)), 4
$graphics.DrawRectangle($pen, 7, 16, 32, 24)
# stand
$graphics.FillRectangle($white, 18, 43, 10, 4)
$graphics.FillRectangle($white, 11, 47, 24, 4)
# secondary screen bar
$graphics.FillRectangle($accent, 44, 24, 13, 20)

$graphics.Dispose()
$pen.Dispose()
$white.Dispose()
$accent.Dispose()

$handle = $bitmap.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($handle)
$resolved = [System.IO.Path]::GetFullPath($OutputPath)
$dir = [System.IO.Path]::GetDirectoryName($resolved)
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }

$stream = [System.IO.File]::Create($resolved)
$icon.Save($stream)
$stream.Close()

$bitmap.Dispose()
$icon.Dispose()

Write-Host "Tray icon written: $resolved"
