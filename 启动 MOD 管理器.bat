@echo off
title PST MOD Manager
cd /d "%~dp0"
if exist "PSTModManagerWPF.exe" (
    start "" "PSTModManagerWPF.exe" %*
    exit /b 0
)
echo.
echo   [X] PSTModManagerWPF.exe not found.
echo       Build first (see README.md) or use the exe from the release package.
echo.
pause
