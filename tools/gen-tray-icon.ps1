# 生成 ScreenMate 的两态**静态**托盘图标（多尺寸 ICO）—— 运行时渲染失败时的回退。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File tools\gen-tray-icon.ps1 [-OutDir assets]
#
# 为什么这么薄（2026-12 换新图标后）：静态图标必须与运行时渲染的图标**同形**，
# 所以绘制只有**一份** —— 这里先构建，再调 `ScreenMate.App.exe --tray-icon-ico <目录>`
# （见 App/Diagnostics/TrayIconIcoExport.cs：走 TrayIconRenderer.RenderIco，
#  几何 = Core/Tray/TrayIconShape，颜色 = ThemeRamps 的 grey54 / brand80）。
# 另写一套绘制 = 渲染失败回退时图标会「变了个形状」，用户会以为换了程序。
#
# 形状：两块屏叠放 + 副屏里的线条笑脸（与应用图标同一套轮廓，docs/design/40 §4.4）；
# 两态同形，只靠颜色区分：空闲 = 中性灰（浅 / 深任务栏都看得清），接管 = 品牌蓝。
# 静态图标没法跟随系统主题 —— 运行时渲染的图标才是主力。

param(
    # 输出目录（相对仓库根）。
    [string]$OutDir = 'assets',
    # 构建配置。
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $repoRoot ("src\ScreenMate.App\bin\{0}\net10.0-windows\ScreenMate.App.exe" -f $Configuration)

Write-Host "构建 ScreenMate.App（$Configuration）..."
dotnet build (Join-Path $repoRoot 'src\ScreenMate.App\ScreenMate.App.csproj') -c $Configuration --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "构建失败（退出码 $LASTEXITCODE）" }
if (-not (Test-Path -LiteralPath $exe)) { throw "找不到 $exe" }

$outPath = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path $repoRoot $OutDir }
& $exe --tray-icon-ico $outPath
if ($LASTEXITCODE -ne 0) { throw "导出失败（退出码 $LASTEXITCODE）" }

Write-Host "已生成 $outPath\tray.ico 与 tray-active.ico"
