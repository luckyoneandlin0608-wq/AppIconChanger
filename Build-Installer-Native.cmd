@echo off
setlocal
set "ROOT=%~dp0"
set "PACKAGE_OUTPUT=%~1"
set "INSTALLER_OUTPUT=%~2"
if "%PACKAGE_OUTPUT%"=="" set "PACKAGE_OUTPUT=%ROOT%Builds\AppIconChanger-Native"
if "%INSTALLER_OUTPUT%"=="" set "INSTALLER_OUTPUT=%ROOT%Builds\AppIconChanger-Installer-Native"
set "MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" set "MSBUILD=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" (
  echo [ERROR] .NET Framework MSBuild was not found.
  exit /b 1
)

"%MSBUILD%" "%ROOT%AppIconChanger.Native.proj" /nologo /m /t:Installer /p:Configuration=Release /p:OutputRoot="%PACKAGE_OUTPUT%" /p:InstallerOutputRoot="%INSTALLER_OUTPUT%"
exit /b %ERRORLEVEL%
