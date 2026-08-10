@echo off
setlocal
chcp 65001 >nul

set "SCRIPT_DIR=%~dp0"
for /f "delims=" %%P in ('call "%SCRIPT_DIR%Resolve-PowerShellHost.cmd" gui "%SCRIPT_DIR%AppIconChanger-GUI.ps1"') do set "PS_HOST=%%P"
if not defined PS_HOST set "PS_HOST=powershell.exe"

"%PS_HOST%" -NoProfile -STA -ExecutionPolicy Bypass -File "%SCRIPT_DIR%AppIconChanger-Updater.ps1" %*

echo.
pause
