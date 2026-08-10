@echo off
setlocal EnableExtensions
set "ROOT=%~dp0"

if not defined APPICONCHANGER_SIGNING_THUMBPRINT (
  echo [ERROR] APPICONCHANGER_SIGNING_THUMBPRINT is required.
  echo Install the public code-signing certificate first, then set its SHA1 thumbprint without spaces.
  exit /b 2
)
if not defined APPICONCHANGER_TIMESTAMP_URL (
  echo [ERROR] APPICONCHANGER_TIMESTAMP_URL is required.
  echo Use the RFC3161 timestamp URL supplied by the certificate authority.
  exit /b 2
)
if not defined APPICONCHANGER_SIGNING_STORE set "APPICONCHANGER_SIGNING_STORE=CurrentUser"
if /i not "%APPICONCHANGER_SIGNING_STORE%"=="CurrentUser" if /i not "%APPICONCHANGER_SIGNING_STORE%"=="LocalMachine" (
  echo [ERROR] APPICONCHANGER_SIGNING_STORE must be CurrentUser or LocalMachine.
  exit /b 2
)

set "APPICONCHANGER_SIGNING_THUMBPRINT=%APPICONCHANGER_SIGNING_THUMBPRINT: =%"
if not defined APPICONCHANGER_SIGNTOOL_PATH (
  for /f "delims=" %%D in ('dir /b /ad /o-n "%ProgramFiles(x86)%\Windows Kits\10\bin\10.*" 2^>nul') do (
    if not defined APPICONCHANGER_SIGNTOOL_PATH if exist "%ProgramFiles(x86)%\Windows Kits\10\bin\%%D\x64\signtool.exe" set "APPICONCHANGER_SIGNTOOL_PATH=%ProgramFiles(x86)%\Windows Kits\10\bin\%%D\x64\signtool.exe"
  )
)
if not defined APPICONCHANGER_SIGNTOOL_PATH if exist "%ProgramFiles(x86)%\Windows Kits\10\bin\x64\signtool.exe" set "APPICONCHANGER_SIGNTOOL_PATH=%ProgramFiles(x86)%\Windows Kits\10\bin\x64\signtool.exe"
if not defined APPICONCHANGER_SIGNTOOL_PATH (
  for /f "delims=" %%F in ('where signtool.exe 2^>nul') do if not defined APPICONCHANGER_SIGNTOOL_PATH set "APPICONCHANGER_SIGNTOOL_PATH=%%F"
)
if not defined APPICONCHANGER_SIGNTOOL_PATH (
  echo [ERROR] SignTool.exe was not found. Install the Windows SDK Signing Tools or set APPICONCHANGER_SIGNTOOL_PATH.
  exit /b 2
)
if not exist "%APPICONCHANGER_SIGNTOOL_PATH%" (
  echo [ERROR] SignTool.exe does not exist: %APPICONCHANGER_SIGNTOOL_PATH%
  exit /b 2
)

set "APPICONCHANGER_SIGNING_ENABLED=true"
echo [INFO] SignTool: %APPICONCHANGER_SIGNTOOL_PATH%
echo [INFO] Certificate store: %APPICONCHANGER_SIGNING_STORE%\My
echo [INFO] Release signing is enabled. Any signing, timestamp, or verification failure will stop the build.
call "%ROOT%Build-Release-Native.cmd" "%~1" "%~2"
exit /b %ERRORLEVEL%
