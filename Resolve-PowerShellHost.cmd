@echo off
setlocal EnableExtensions

set "MODE=%~1"
set "GUI_SCRIPT=%~2"
set "SELECTED="

if /I "%MODE%"=="gui" (
  call :try_gui_hosts
) else (
  call :try_script_hosts
)

if not defined SELECTED set "SELECTED=powershell.exe"
echo %SELECTED%
exit /b 0

:try_gui_hosts
for /f "delims=" %%P in ('where pwsh.exe 2^>nul') do (
  if not defined SELECTED (
    "%%P" -NoProfile -STA -ExecutionPolicy Bypass -File "%GUI_SCRIPT%" -SelfTest >nul 2>nul
    if not errorlevel 1 set "SELECTED=%%P"
  )
)

for /f "delims=" %%P in ('where powershell.exe 2^>nul') do (
  if not defined SELECTED (
    "%%P" -NoProfile -STA -ExecutionPolicy Bypass -File "%GUI_SCRIPT%" -SelfTest >nul 2>nul
    if not errorlevel 1 set "SELECTED=%%P"
  )
)
exit /b 0

:try_script_hosts
for /f "delims=" %%P in ('where pwsh.exe 2^>nul') do (
  if not defined SELECTED set "SELECTED=%%P"
)

for /f "delims=" %%P in ('where powershell.exe 2^>nul') do (
  if not defined SELECTED set "SELECTED=%%P"
)
exit /b 0
