@echo off
setlocal
set "SCRIPT_DIR=%~dp0"
call "%SCRIPT_DIR%Resolve-PowerShellHost.cmd" >nul 2>nul
if not defined APPICONCHANGER_POWERSHELL set "APPICONCHANGER_POWERSHELL=powershell.exe"
"%APPICONCHANGER_POWERSHELL%" -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%Test-AppIconChangerRegressionCases.ps1" %*
exit /b %ERRORLEVEL%
