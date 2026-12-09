@echo off
chcp 65001 >nul
title 酒鬼女神的酒诡 · MOD 管理器
cd /d "%~dp0"
if exist "PSTModManagerWPF.exe" (
    start "" "PSTModManagerWPF.exe" %*
    exit /b 0
)
echo.
echo   [X] 找不到 PSTModManagerWPF.exe
echo       请先按 README.md 里的「构建」步骤生成，或直接使用发布包里的 exe。
echo.
pause
