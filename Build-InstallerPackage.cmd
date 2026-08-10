@echo off
setlocal
set "SCRIPT_DIR=%~dp0"
call "%SCRIPT_DIR%Build-Installer-Native.cmd" %*
exit /b %ERRORLEVEL%
