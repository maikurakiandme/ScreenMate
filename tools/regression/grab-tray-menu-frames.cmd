@echo off
chcp 65001 >nul
rem ============================================================================
rem  Grab tray-menu frames (debugging the "dashed black border" artifact).
rem  Double-click this file. Requires ScreenMate running.
rem  Output: <repo>\.pi\generated-tray\menu-frames\*.png
rem ============================================================================
rem 双击时 cmd 的工作目录 = 本文件所在目录 → 先回到仓库根目录，别用相对路径。
cd /d "%~dp0..\.."
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0grab-tray-menu-frames.ps1"
echo.
pause
