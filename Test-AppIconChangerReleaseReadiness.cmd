@echo off
setlocal
chcp 65001 >nul

set "SCRIPT_DIR=%~dp0"
for /f "delims=" %%P in ('call "%SCRIPT_DIR%Resolve-PowerShellHost.cmd" script') do set "PS_HOST=%%P"
if not defined PS_HOST set "PS_HOST=powershell.exe"

"%PS_HOST%" -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%Test-AppIconChangerReleaseReadiness.ps1" %*

echo.
pause
