@echo off
setlocal
set "ROOT=%~dp0"
set "RELEASE_ROOT=%~1"
set "RELEASE_VERSION=%~2"
if "%RELEASE_ROOT%"=="" set "RELEASE_ROOT=%ROOT%Builds\Releases"
if "%RELEASE_VERSION%"=="" set "RELEASE_VERSION=0.3.2-beta-localization-v1"
set "MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" set "MSBUILD=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" (
  echo [ERROR] .NET Framework MSBuild was not found.
  exit /b 1
)

"%MSBUILD%" "%ROOT%AppIconChanger.Native.proj" /nologo /m /t:ReleaseArtifacts /p:Configuration=Release /p:ReleaseRoot="%RELEASE_ROOT%" /p:ReleaseVersion="%RELEASE_VERSION%"
exit /b %ERRORLEVEL%
