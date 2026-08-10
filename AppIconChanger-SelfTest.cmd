@echo off
setlocal
chcp 65001 >nul

set "SCRIPT_DIR=%~dp0"
set "NATIVE_ROOT=%SCRIPT_DIR%Builds\AppIconChanger-Native"
set "SELFTEST=%NATIVE_ROOT%\AppIconChanger-SelfTest.exe"

if not exist "%SELFTEST%" (
  echo [INFO] Native self-test binary was not found. Building it now...
  call "%SCRIPT_DIR%Build-Native.cmd" "%NATIVE_ROOT%"
  if errorlevel 1 exit /b %ERRORLEVEL%
)

if not exist "%SELFTEST%" (
  echo [ERROR] Native self-test binary was not generated: "%SELFTEST%"
  exit /b 1
)

"%SELFTEST%" %*
exit /b %ERRORLEVEL%
