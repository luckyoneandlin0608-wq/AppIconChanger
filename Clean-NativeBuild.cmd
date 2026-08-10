@echo off
setlocal
set "ROOT=%~dp0"
set "MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" set "MSBUILD=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" (
  echo [ERROR] .NET Framework MSBuild was not found.
  exit /b 1
)

"%MSBUILD%" "%ROOT%AppIconChanger.Native.proj" /nologo /m /t:CleanNativeIntermediates /p:Configuration=Release
exit /b %ERRORLEVEL%
