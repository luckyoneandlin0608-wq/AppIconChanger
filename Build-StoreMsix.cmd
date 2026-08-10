@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-StoreMsix.ps1" %*
exit /b %ERRORLEVEL%
