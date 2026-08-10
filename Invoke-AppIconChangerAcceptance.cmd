@echo off
setlocal
cd /d "%~dp0"
for /f "delims=" %%P in ('call "%~dp0Resolve-PowerShellHost.cmd" script "%~dp0AppIconChanger-GUI.ps1"') do (
  if not defined PSHOST set "PSHOST=%%P"
)
if not defined PSHOST set "PSHOST=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
"%PSHOST%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0Invoke-AppIconChangerAcceptance.ps1" %*
exit /b %errorlevel%
