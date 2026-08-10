@echo off
setlocal
set "ROOT=%~dp0"
set "OUTPUT=%~1"
if "%OUTPUT%"=="" set "OUTPUT=%ROOT%Builds\AppIconChanger-Native"
set "MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" set "MSBUILD=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" (
  echo [ERROR] .NET Framework MSBuild was not found.
  exit /b 1
)

"%MSBUILD%" "%ROOT%AppIconChanger.Native.proj" /nologo /m /t:Package /p:Configuration=Release /p:OutputRoot="%OUTPUT%"
exit /b %ERRORLEVEL%
