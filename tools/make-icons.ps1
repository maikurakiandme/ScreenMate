#Requires -Version 5.1
<#
.SYNOPSIS
    生成应用图标 assets/app.ico。

.DESCRIPTION
    造型（2026-12 定稿）：**两块屏叠放** —— 主屏在左下（白底 + 三条横条），
    副屏在右上、向外倾斜 10°、露出大半，里面是一个线条笑脸（屏幕助手）。
    无底板；多尺寸帧（16 / 24 / 32 / 48 / 64 / 128 / 256）。

    两条硬规矩：
      ① **小尺寸用专用简化版**（16 / 24 / 32）：完整版直接缩小会糊成一团
         （阴影 / 渐变 / 高光在 16px 下全是噪点），所以这三档去掉阴影渐变高光、
         横条减量、笑脸放大加粗（16px 只留一条笑弧）。
      ② **颜色只从 Core/Themes/ThemeRamps.cs 读**（brand / grey 色阶），
         脚本里不写十六进制，避免与设计系统漂移。

    渲染方式：用无头 Edge / Chrome 把 SVG 栅格化成带 alpha 的 PNG
    （投影 / 渐变 / 裁剪只有浏览器级渲染器能保真），再在内存里拼成 DIB 帧的 .ico
    （BGRA + 1 位 AND 掩码；掩码按 alpha 生成，兼容不认 alpha 的老渲染器）。

    笑脸的位置不是手摆的：它是「副屏露出区域里的最大内切圆」，
    圆心到副屏上缘 / 右缘 / 主屏圆角的距离相等（求解脚本见 .pi/generated-icon/build3.mjs）。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icons.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icons.ps1 -Preview .pi\icon-preview
#>
[CmdletBinding()]
param(
    # 额外输出一份 PNG 预览（每帧一张 + 浅/深底对照图），只用于目检。
    [string]$Preview,
    # 无头浏览器可执行文件（默认自动找 Edge，其次 Chrome）。
    [string]$Browser
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path -Parent $PSScriptRoot
$outPath = Join-Path $repoRoot 'assets/app.ico'
$rampPath = Join-Path $repoRoot 'src/ScreenMate.Core/Themes/ThemeRamps.cs'

# ── 1. 调色板：唯一来源是 ThemeRamps.cs ────────────────────────────────────────
function Get-RampHex {
    param([string]$Name)

    $text = Get-Content -Raw -LiteralPath $rampPath
    $start = $text.IndexOf("Dictionary<int, string> $Name = new()")
    if ($start -lt 0) { throw "ThemeRamps.cs 里找不到 $Name（类结构变了？这里要跟着改）" }
    $end = $text.IndexOf('};', $start)
    $map = @{}
    foreach ($m in [regex]::Matches($text.Substring($start, $end - $start), '\[(\d+)\]\s*=\s*"(#[0-9A-Fa-f]{6})"')) {
        $map[[int]$m.Groups[1].Value] = $m.Groups[2].Value
    }
    if ($map.Count -eq 0) { throw "$Name 里没解析到颜色" }
    return $map
}

$brand = Get-RampHex 'BrandHex'
$grey = Get-RampHex 'GreyHex'
foreach ($step in 30, 80, 100, 120) { if (-not $brand.ContainsKey($step)) { throw "brand 色阶缺 $step" } }
foreach ($step in 76, 84, 96) { if (-not $grey.ContainsKey($step)) { throw "grey 色阶缺 $step" } }

# ── 2. 设计参数（256 画布；改这里就是改图标） ──────────────────────────────────
# 主屏（前景，左下）与副屏（背景，右上）。副屏绕自身中心旋转 BackRot（负值 = 右侧上扬）。
$Front = @{ X = 10.0; Y = 106.0; W = 160.0; H = 112.0; R = 22.0 }
$Back = @{ X = 76.0; Y = 20.0; W = 176.0; H = 128.0; R = 22.0 }
$BackRot = -10.0
$FrontRot = 0.0
# 笑脸圆心（最大内切圆的解）；半径由各档 variant 的 FaceR 决定。
$FaceCx = 196.0
$FaceCy = 68.0
# 整体留边：四周 Margin，底部额外给投影留 ShadowRoom。
$FitMargin = 10.0
$FitShadowRoom = 8.0

$Variants = @{
    # 完整版（≥48px）
    full = @{
        Flat = $false; Edge = $true; Sheen = $true
        FaceR = 44.74; FaceSw = 7.0; EyeDot = $false; SmileOnly = $false
        BarH = 15.0; BarGap = 12.0; BarW = @(76.0, 116.0, 60.0)
        BarFills = @('grad', $grey[76], $grey[84])
        ShadowBack = @{ Dy = 8.0; Blur = 10.0; Op = 0.42; Color = $brand[80] }
        ShadowFront = @{ Dy = 6.0; Blur = 9.0; Op = 0.30; Color = $brand[30] }
    }
    # 32px：去渐变 / 高光，保留描边与收紧的投影，横条两条
    lod32 = @{
        Flat = $true; Edge = $true; Sheen = $false
        FaceR = 49.71; FaceSw = 9.0; EyeDot = $false; SmileOnly = $false
        BarH = 18.0; BarGap = 13.0; BarW = @(84.0, 116.0)
        BarFills = @($brand[80], $grey[76])
        ShadowBack = @{ Dy = 2.0; Blur = 2.5; Op = 0.36; Color = $brand[80] }
        ShadowFront = @{ Dy = 2.0; Blur = 2.5; Op = 0.28; Color = $brand[30] }
    }
    # 24px：再去描边，眼睛改圆点
    lod24 = @{
        Flat = $true; Edge = $false; Sheen = $false
        FaceR = 49.71; FaceSw = 12.0; EyeDot = $true; SmileOnly = $false
        BarH = 21.0; BarGap = 14.0; BarW = @(80.0, 112.0)
        BarFills = @($brand[80], $grey[76])
        ShadowBack = @{ Dy = 1.5; Blur = 1.5; Op = 0.32; Color = $brand[80] }
        ShadowFront = @{ Dy = 1.5; Blur = 1.5; Op = 0.26; Color = $brand[30] }
    }
    # 16px：只留一条横条 + 一条笑弧
    lod16 = @{
        Flat = $true; Edge = $false; Sheen = $false
        FaceR = 49.71; FaceSw = 15.0; EyeDot = $false; SmileOnly = $true
        BarH = 26.0; BarGap = 0.0; BarW = @(104.0)
        BarFills = @($brand[80])
        ShadowBack = @{ Dy = 1.0; Blur = 1.0; Op = 0.28; Color = $brand[80] }
        ShadowFront = @{ Dy = 1.0; Blur = 1.0; Op = 0.22; Color = $brand[30] }
    }
}

$Frames = @(
    @{ Size = 16; Variant = 'lod16' }
    @{ Size = 24; Variant = 'lod24' }
    @{ Size = 32; Variant = 'lod32' }
    @{ Size = 48; Variant = 'full' }
    @{ Size = 64; Variant = 'full' }
    @{ Size = 128; Variant = 'full' }
    @{ Size = 256; Variant = 'full' }
)

# ── 3. 几何工具 ────────────────────────────────────────────────────────────────
function Format-Num {
    param([double]$Value)
    return ([Math]::Round($Value, 2)).ToString('0.##', [System.Globalization.CultureInfo]::InvariantCulture)
}

# 圆角矩形轮廓（顺时针采样点；直边不需要采样，path 会自动连起来）
function Get-RoundRectPoints {
    param([double]$X, [double]$Y, [double]$W, [double]$H, [double]$R, [int]$Seg = 12)

    $points = [System.Collections.Generic.List[object]]::new()
    $arcs = @(
        @{ Cx = $X + $W - $R; Cy = $Y + $R; A0 = -90.0 }
        @{ Cx = $X + $W - $R; Cy = $Y + $H - $R; A0 = 0.0 }
        @{ Cx = $X + $R; Cy = $Y + $H - $R; A0 = 90.0 }
        @{ Cx = $X + $R; Cy = $Y + $R; A0 = 180.0 }
    )
    foreach ($arc in $arcs) {
        for ($i = 0; $i -le $Seg; $i++) {
            $rad = ($arc.A0 + (90.0 * $i / $Seg)) * [Math]::PI / 180.0
            $points.Add(@(($arc.Cx + $R * [Math]::Cos($rad)), ($arc.Cy + $R * [Math]::Sin($rad))))
        }
    }
    return $points
}

# 二次贝塞尔采样（笑脸弧线）
function Get-QuadPoints {
    param([double]$X0, [double]$Y0, [double]$X1, [double]$Y1, [double]$X2, [double]$Y2, [int]$Seg = 24)

    $points = [System.Collections.Generic.List[object]]::new()
    for ($i = 0; $i -le $Seg; $i++) {
        $t = $i / [double]$Seg
        $u = 1.0 - $t
        $points.Add(@(
            ($u * $u * $X0 + 2.0 * $u * $t * $X1 + $t * $t * $X2)
            ($u * $u * $Y0 + 2.0 * $u * $t * $Y1 + $t * $t * $Y2)
        ))
    }
    return $points
}

# 绕 (Cx, Cy) 旋转 Deg 度，再做整体缩放 + 平移（把内容摆进 256 画布）
function Invoke-Transform {
    param([object]$Points, [double]$Cx, [double]$Cy, [double]$Deg, [double]$Scale, [double]$Tx, [double]$Ty)

    $rad = $Deg * [Math]::PI / 180.0
    $cos = [Math]::Cos($rad)
    $sin = [Math]::Sin($rad)
    $out = [System.Collections.Generic.List[object]]::new()
    foreach ($p in $Points) {
        $dx = $p[0] - $Cx
        $dy = $p[1] - $Cy
        $x = $Cx + $dx * $cos - $dy * $sin
        $y = $Cy + $dx * $sin + $dy * $cos
        $out.Add(@(($x * $Scale + $Tx), ($y * $Scale + $Ty)))
    }
    return $out
}

function Format-Path {
    param([object]$Points, [bool]$Close = $true)

    $sb = [System.Text.StringBuilder]::new()
    [void]$sb.Append('M ')
    for ($i = 0; $i -lt $Points.Count; $i++) {
        if ($i -gt 0) { [void]$sb.Append(' L ') }
        [void]$sb.Append((Format-Num $Points[$i][0]))
        [void]$sb.Append(' ')
        [void]$sb.Append((Format-Num $Points[$i][1]))
    }
    if ($Close) { [void]$sb.Append(' Z') }
    return $sb.ToString()
}

# 整体适配：内容包围盒 → 缩放 + 平移（水平居中；垂直在扣掉投影预留后居中）
$backCx = $Back.X + $Back.W / 2.0
$backCy = $Back.Y + $Back.H / 2.0
$frontCx = $Front.X + $Front.W / 2.0
$frontCy = $Front.Y + $Front.H / 2.0

$backOutlinePts = Invoke-Transform -Points (Get-RoundRectPoints $Back.X $Back.Y $Back.W $Back.H $Back.R) `
    -Cx $backCx -Cy $backCy -Deg $BackRot -Scale 1.0 -Tx 0.0 -Ty 0.0
$frontOutlinePts = Invoke-Transform -Points (Get-RoundRectPoints $Front.X $Front.Y $Front.W $Front.H $Front.R) `
    -Cx $frontCx -Cy $frontCy -Deg $FrontRot -Scale 1.0 -Tx 0.0 -Ty 0.0
$allX = @($backOutlinePts | ForEach-Object { $_[0] }) + @($frontOutlinePts | ForEach-Object { $_[0] })
$allY = @($backOutlinePts | ForEach-Object { $_[1] }) + @($frontOutlinePts | ForEach-Object { $_[1] })
$boxX0 = ($allX | Measure-Object -Minimum).Minimum
$boxX1 = ($allX | Measure-Object -Maximum).Maximum
$boxY0 = ($allY | Measure-Object -Minimum).Minimum
$boxY1 = ($allY | Measure-Object -Maximum).Maximum
$boxW = $boxX1 - $boxX0
$boxH = $boxY1 - $boxY0
$fitScale = [Math]::Min((256.0 - $FitMargin * 2.0 - $FitShadowRoom) / $boxW, (256.0 - $FitMargin * 2.0) / $boxH)
$fitTx = (256.0 - $boxW * $fitScale) / 2.0 - $boxX0 * $fitScale
$fitTy = $FitMargin + (256.0 - $FitMargin * 2.0 - $FitShadowRoom - $boxH * $fitScale) / 2.0 - $boxY0 * $fitScale

function Convert-Back {
    param([object]$Points)
    return Invoke-Transform -Points $Points -Cx $backCx -Cy $backCy -Deg $BackRot -Scale $fitScale -Tx $fitTx -Ty $fitTy
}

function Convert-Front {
    param([object]$Points)
    return Invoke-Transform -Points $Points -Cx $frontCx -Cy $frontCy -Deg $FrontRot -Scale $fitScale -Tx $fitTx -Ty $fitTy
}

# ── 4. 生成一帧的 SVG ──────────────────────────────────────────────────────────
function New-IconSvg {
    param([hashtable]$V, [int]$Size)

    $backFill = if ($V.Flat) { $brand[80] } else { 'url(#gB)' }
    $frontFill = if ($V.Flat) { '#ffffff' } else { 'url(#gF)' }

    $backOutline = Format-Path (Convert-Back (Get-RoundRectPoints $Back.X $Back.Y $Back.W $Back.H $Back.R))
    $frontOutline = Format-Path (Convert-Front (Get-RoundRectPoints $Front.X $Front.Y $Front.W $Front.H $Front.R))

    # 高光带：渐变方向垂直于带的右缘，渐变到右缘时正好归零（否则会留一条硬边）
    $sheenPath = ''
    $sheenGradient = ''
    if ($V.Sheen) {
        $sheenPts = @(
            @($Back.X, $Back.Y)
            @(($Back.X + $Back.W * 0.62), $Back.Y)
            @(($Back.X + $Back.W * 0.26), ($Back.Y + $Back.H))
            @($Back.X, ($Back.Y + $Back.H))
        )
        $sheenPath = "<path d=`"$(Format-Path (Convert-Back $sheenPts))`" fill=`"url(#gS)`" clip-path=`"url(#clipB)`"/>"
        $left = @($Back.X, ($Back.Y + $Back.H / 2.0))
        $nx = $Back.H
        $ny = 0.36 * $Back.W
        $nLen = [Math]::Sqrt($nx * $nx + $ny * $ny)
        $dist = (0.44 * $Back.W * $Back.H) / [Math]::Sqrt((0.36 * $Back.W) * (0.36 * $Back.W) + $Back.H * $Back.H)
        $right = @(($left[0] + ($nx / $nLen) * $dist), ($left[1] + ($ny / $nLen) * $dist))
        $g = Convert-Back @($left, $right)
        $sheenGradient = "<linearGradient id=`"gS`" gradientUnits=`"userSpaceOnUse`" x1=`"$(Format-Num $g[0][0])`" y1=`"$(Format-Num $g[0][1])`" x2=`"$(Format-Num $g[1][0])`" y2=`"$(Format-Num $g[1][1])`">" +
            "<stop offset=`"0`" stop-color=`"#ffffff`" stop-opacity=`"0.32`"/><stop offset=`"1`" stop-color=`"#ffffff`" stop-opacity=`"0`"/></linearGradient>"
    }

    # 描边（内高光 / 主屏边线）：线宽固定 1.5 画布像素
    $backEdge = ''
    $frontEdge = ''
    if ($V.Edge) {
        $backEdge = "<path d=`"$(Format-Path (Convert-Back (Get-RoundRectPoints ($Back.X + 0.75) ($Back.Y + 0.75) ($Back.W - 1.5) ($Back.H - 1.5) ($Back.R - 0.75))))`" fill=`"none`" stroke=`"#ffffff`" stroke-opacity=`"0.30`" stroke-width=`"1.5`"/>"
        $frontEdge = "<path d=`"$(Format-Path (Convert-Front (Get-RoundRectPoints ($Front.X + 0.75) ($Front.Y + 0.75) ($Front.W - 1.5) ($Front.H - 1.5) ($Front.R - 0.75))))`" fill=`"none`" stroke=`"$($grey[84])`" stroke-width=`"1.5`"/>"
    }

    # 笑脸：两只眼睛（竖胶囊 / 圆点）+ 一条笑弧
    $face = ''
    $eyeW = $V.FaceSw
    $eyeH = if ($V.EyeDot) { $V.FaceSw } else { $V.FaceSw * 1.7 }
    $eyeDx = $V.FaceR * 0.38
    $eyeCy = $FaceCy - $V.FaceR * 0.24
    if (-not $V.SmileOnly) {
        foreach ($sign in -1, 1) {
            $cx = $FaceCx + $sign * $eyeDx
            $eye = Get-RoundRectPoints ($cx - $eyeW / 2.0) ($eyeCy - $eyeH / 2.0) $eyeW $eyeH ($eyeW / 2.0) 6
            $face += "<path d=`"$(Format-Path (Convert-Back $eye))`" fill=`"#ffffff`"/>"
        }
    }
    $smile = Get-QuadPoints ($FaceCx - $V.FaceR * 0.5) ($FaceCy + $V.FaceR * 0.14) `
        $FaceCx ($FaceCy + $V.FaceR * 0.78) ($FaceCx + $V.FaceR * 0.5) ($FaceCy + $V.FaceR * 0.14)
    $face += "<path d=`"$(Format-Path (Convert-Back $smile) $false)`" fill=`"none`" stroke=`"#ffffff`" stroke-width=`"$(Format-Num ($V.FaceSw * $fitScale))`" stroke-linecap=`"round`" stroke-linejoin=`"round`"/>"

    # 主屏横条（整体垂直居中）
    $bars = ''
    $barCount = $V.BarW.Count
    $barsX = $Front.X + 22.0
    $barsY = $Front.Y + ($Front.H - ($V.BarH * $barCount + $V.BarGap * ($barCount - 1))) / 2.0
    for ($i = 0; $i -lt $barCount; $i++) {
        $bar = Get-RoundRectPoints $barsX ($barsY + $i * ($V.BarH + $V.BarGap)) $V.BarW[$i] $V.BarH ($V.BarH / 2.0) 6
        $fill = if ($V.BarFills[$i] -eq 'grad') { 'url(#gB)' } else { $V.BarFills[$i] }
        $bars += "<path d=`"$(Format-Path (Convert-Front $bar))`" fill=`"$fill`"/>"
    }

    $shadow = {
        param([string]$Id, [hashtable]$S)
        "<filter id=`"$Id`" x=`"-35%`" y=`"-35%`" width=`"170%`" height=`"185%`" color-interpolation-filters=`"sRGB`">" +
        "<feDropShadow dx=`"0`" dy=`"$(Format-Num ($S.Dy * $fitScale))`" stdDeviation=`"$(Format-Num ($S.Blur * $fitScale))`" flood-color=`"$($S.Color)`" flood-opacity=`"$($S.Op)`"/></filter>"
    }

    return @"
<svg xmlns="http://www.w3.org/2000/svg" width="$Size" height="$Size" viewBox="0 0 256 256">
  <defs>
    $(& $shadow 'shB' $V.ShadowBack)
    $(& $shadow 'shF' $V.ShadowFront)
    <linearGradient id="gB" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="$($brand[120])"/><stop offset="0.45" stop-color="$($brand[100])"/><stop offset="1" stop-color="$($brand[80])"/>
    </linearGradient>
    <linearGradient id="gF" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="$($grey[96])"/>
    </linearGradient>
    $sheenGradient
    <clipPath id="clipB"><path d="$backOutline"/></clipPath>
  </defs>
  <g filter="url(#shB)"><path d="$backOutline" fill="$backFill"/></g>
  $sheenPath
  $backEdge
  $face
  <g filter="url(#shF)"><path d="$frontOutline" fill="$frontFill"/></g>
  $frontEdge
  $bars
</svg>
"@
}

# ── 5. 无头浏览器栅格化 ────────────────────────────────────────────────────────
function Resolve-Browser {
    param([string]$Explicit)

    if ($Explicit) {
        if (-not (Test-Path -LiteralPath $Explicit)) { throw "找不到浏览器：$Explicit" }
        return $Explicit
    }
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe')
        (Join-Path $env:ProgramFiles 'Microsoft\Edge\Application\msedge.exe')
        (Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe')
        (Join-Path ${env:ProgramFiles(x86)} 'Google\Chrome\Application\chrome.exe')
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) { return $candidate }
    }
    throw '找不到 Edge / Chrome（用 -Browser 指定可执行文件路径）'
}

$browserPath = Resolve-Browser $Browser
$workDir = Join-Path ([System.IO.Path]::GetTempPath()) ("screenmate-icon-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $workDir | Out-Null

try {
    # 所有帧排成一行，一次截图（每帧都是按自己的像素尺寸直接栅格化，不是从大图缩小）
    $gap = 8
    $offsetX = 0
    $divs = [System.Text.StringBuilder]::new()
    foreach ($frame in $Frames) {
        $svg = New-IconSvg -V $Variants[$frame.Variant] -Size $frame.Size
        [void]$divs.AppendLine("<div style=`"position:absolute;left:${offsetX}px;top:0;width:$($frame.Size)px;height:$($frame.Size)px`">$svg</div>")
        $frame.OffsetX = $offsetX
        $offsetX += $frame.Size + $gap
    }
    $sheetWidth = $offsetX - $gap
    $html = @"
<!doctype html><html><head><meta charset="utf-8"><style>html,body{margin:0;padding:0;background:transparent}</style></head><body>
$($divs.ToString())
</body></html>
"@
    $htmlPath = Join-Path $workDir 'frames.html'
    $sheetPath = Join-Path $workDir 'frames.png'
    [System.IO.File]::WriteAllText($htmlPath, $html, (New-Object System.Text.UTF8Encoding $false))

    $browserArgs = @(
        '--headless=new'
        '--disable-gpu'
        '--hide-scrollbars'
        '--default-background-color=00000000'
        '--force-device-scale-factor=1'
        "--window-size=$sheetWidth,256"
        "--screenshot=`"$sheetPath`""
        ([System.Uri]$htmlPath).AbsoluteUri
    )
    $stderrPath = Join-Path $workDir 'stderr.txt'
    $proc = Start-Process -FilePath $browserPath -ArgumentList $browserArgs -Wait -PassThru -NoNewWindow `
        -RedirectStandardError $stderrPath
    if ($proc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $sheetPath)) {
        throw "无头浏览器栅格化失败（退出码 $($proc.ExitCode)）：$(Get-Content -Raw -LiteralPath $stderrPath -ErrorAction SilentlyContinue)"
    }

    $sheet = [System.Drawing.Bitmap]::FromFile($sheetPath)
    try {
        if ($sheet.Width -ne $sheetWidth -or $sheet.Height -ne 256) {
            throw "截图尺寸不对：期望 ${sheetWidth}x256，实际 $($sheet.Width)x$($sheet.Height)"
        }

        # ── 6. 裁出每一帧 → DIB 帧（BGRA + 1 位 AND 掩码） ────────────────────────
        $frameBytes = [System.Collections.Generic.List[byte[]]]::new()
        $frameBitmaps = [System.Collections.Generic.List[System.Drawing.Bitmap]]::new()
        foreach ($frame in $Frames) {
            $size = $frame.Size
            $bmp = New-Object System.Drawing.Bitmap -ArgumentList $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
            $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
            $g.Clear([System.Drawing.Color]::Transparent)
            $src = New-Object System.Drawing.Rectangle($frame.OffsetX, 0, $size, $size)
            $dst = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
            $g.DrawImage($sheet, $dst, $src, [System.Drawing.GraphicsUnit]::Pixel)
            $g.Dispose()

            $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
            $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            try {
                $stride = $data.Stride
                $pixels = New-Object byte[] ($stride * $size)
                [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
            }
            finally {
                $bmp.UnlockBits($data)
            }

            $maskRow = [int][Math]::Ceiling($size / 32.0) * 4
            $bytes = New-Object byte[] (40 + ($size * $size * 4) + ($maskRow * $size))
            [Array]::Copy([System.BitConverter]::GetBytes([int]40), 0, $bytes, 0, 4)
            [Array]::Copy([System.BitConverter]::GetBytes([int]$size), 0, $bytes, 4, 4)
            [Array]::Copy([System.BitConverter]::GetBytes([int]($size * 2)), 0, $bytes, 8, 4)
            $bytes[12] = 1   # biPlanes
            $bytes[14] = 32  # biBitCount
            for ($row = 0; $row -lt $size; $row++) {
                $sourceRow = $size - 1 - $row   # DIB 自下而上
                [Array]::Copy($pixels, ($sourceRow * $stride), $bytes, (40 + ($row * $size * 4)), ($size * 4))
                $maskOffset = 40 + ($size * $size * 4) + ($row * $maskRow)
                for ($x = 0; $x -lt $size; $x++) {
                    # AND 掩码：alpha < 128 记为透明（不认 alpha 的老渲染器靠它）
                    if ($pixels[($sourceRow * $stride) + ($x * 4) + 3] -lt 128) {
                        $bytes[$maskOffset + ($x -shr 3)] = $bytes[$maskOffset + ($x -shr 3)] -bor (1 -shl (7 - ($x -band 7)))
                    }
                }
            }

            $frameBytes.Add($bytes)
            $frameBitmaps.Add($bmp)
        }

        # ── 7. 打包 .ico ────────────────────────────────────────────────────────
        $headerSize = 6 + (16 * $frameBytes.Count)
        $total = $headerSize
        foreach ($bytes in $frameBytes) { $total += $bytes.Length }
        $ico = New-Object byte[] $total
        $ico[2] = 1
        $ico[4] = [byte]($frameBytes.Count -band 0xFF)
        $ico[5] = [byte](($frameBytes.Count -shr 8) -band 0xFF)
        $offset = $headerSize
        for ($i = 0; $i -lt $frameBytes.Count; $i++) {
            $entry = 6 + ($i * 16)
            $size = $Frames[$i].Size
            $ico[$entry] = [byte]($(if ($size -ge 256) { 0 } else { $size }))
            $ico[$entry + 1] = [byte]($(if ($size -ge 256) { 0 } else { $size }))
            $ico[$entry + 4] = 1
            $ico[$entry + 6] = 32
            [Array]::Copy([System.BitConverter]::GetBytes([int]$frameBytes[$i].Length), 0, $ico, ($entry + 8), 4)
            [Array]::Copy([System.BitConverter]::GetBytes([int]$offset), 0, $ico, ($entry + 12), 4)
            [Array]::Copy($frameBytes[$i], 0, $ico, $offset, $frameBytes[$i].Length)
            $offset += $frameBytes[$i].Length
        }
        [System.IO.File]::WriteAllBytes($outPath, $ico)
        Write-Output "已生成 $outPath（$($frameBytes.Count) 帧，$total 字节；渲染器 $browserPath）"

        # ── 8. 可选：PNG 预览（目检用） ──────────────────────────────────────────
        if ($Preview) {
            New-Item -ItemType Directory -Path $Preview -Force | Out-Null
            $pad = 16
            $rowHeight = 256 + $pad * 2
            $totalWidth = [int]((($Frames | ForEach-Object { $_.Size }) | Measure-Object -Sum).Sum + $pad * ($Frames.Count + 1))
            $previewBitmap = New-Object System.Drawing.Bitmap -ArgumentList $totalWidth, ($rowHeight * 2), ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $g = [System.Drawing.Graphics]::FromImage($previewBitmap)
            $g.Clear([System.Drawing.Color]::FromArgb(255, 243, 243, 243))
            $g.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 28, 28, 28))), 0, $rowHeight, $totalWidth, $rowHeight)
            $x = $pad
            for ($i = 0; $i -lt $Frames.Count; $i++) {
                $size = $Frames[$i].Size
                $frameBitmaps[$i].Save((Join-Path $Preview ("app-{0}.png" -f $size)), [System.Drawing.Imaging.ImageFormat]::Png)
                $y = [int]($pad + (256 - $size) / 2)
                $g.DrawImage($frameBitmaps[$i], [int]$x, $y, $size, $size)
                $g.DrawImage($frameBitmaps[$i], [int]$x, ($rowHeight + $y), $size, $size)
                $x += $size + $pad
            }
            $g.Dispose()
            $previewBitmap.Save((Join-Path $Preview 'sheet.png'), [System.Drawing.Imaging.ImageFormat]::Png)
            $previewBitmap.Dispose()
            Write-Output "预览已写到 $Preview"
        }

        foreach ($bmp in $frameBitmaps) { $bmp.Dispose() }
    }
    finally {
        $sheet.Dispose()
    }
}
finally {
    Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
}
