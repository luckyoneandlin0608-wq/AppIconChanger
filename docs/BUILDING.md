# Building and testing

AppIconChanger is built with the classic MSBuild toolchain for .NET Framework 4.8. Commands below must be run on Windows.

## Prerequisites

- Windows 10 or Windows 11
- .NET Framework 4.8 Developer Pack
- Visual Studio 2022 Build Tools or Visual Studio with MSBuild
- Git
- Windows 10/11 SDK only for the paused MSIX experiment

The .NET Framework runtime alone is insufficient for a source build. If MSBuild reports `MSB3644`, install the 4.8 Developer Pack/Targeting Pack.

## Build the native package

```bat
Build-Native.cmd
```

Default output:

```text
Builds\AppIconChanger-Native
```

Use an isolated output directory when comparing builds:

```bat
Build-Native.cmd C:\Temp\AppIconChanger-Native
```

## Run the self-test

```bat
Builds\AppIconChanger-Native\AppIconChanger-SelfTest.exe -ReportPath "%TEMP%\AppIconChanger-SelfTest.json"
```

CI uses `-SkipGuiSelfTest` because no interactive desktop is available. A local release audit should also run the GUI self-test on a real desktop.

## Build the installer

```bat
Build-Installer-Native.cmd
```

Default outputs:

```text
Builds\AppIconChanger-Native
Builds\AppIconChanger-Installer-Native\AppIconChangerSetup.exe
```

The installer is per-user and defaults to `%LOCALAPPDATA%\Programs\AppIconChanger`.

## Build a versioned candidate

```bat
Build-Release-Native.cmd ".\Builds\Releases" 0.3.2-beta-local
```

This creates timestamped portable, installer, and source ZIP files plus a release manifest. It does not create a GitHub Release and an unsigned candidate must remain `ReadyToPublish=false`.

## Clean generated intermediates

```bat
Clean-NativeBuild.cmd
```

Generated output belongs under `Builds`, `bin`, or `obj` and is ignored by Git.

## Repository checks

Parse all development PowerShell files with Windows PowerShell 5.1:

```powershell
$failures = @()
Get-ChildItem -Recurse -Filter *.ps1 |
  Where-Object FullName -NotMatch '[\\/](Builds|bin|obj)[\\/]' |
  ForEach-Object {
    $tokens = $null
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$tokens, [ref]$errors)
    $failures += $errors
  }
if ($failures.Count) { $failures; exit 1 }
```

Run documentation and engineering-goal checks:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerDocs.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerGoalCoverage.ps1
```

Run persisted regression cases:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerRegressionCases.ps1
```

## Full release-readiness test

A public candidate needs more than a successful local self-test:

```bat
AppIconChanger-SelfTest.exe ^
  -InstallerPath ".\AppIconChangerSetup.exe" ^
  -SourcePackage ".\AppIconChanger-Source.zip" ^
  -ReleaseManifest ".\AppIconChanger-Release.json" ^
  -RegressionCases ".\RegressionCases" ^
  -FieldEvidencePath ".\field-evidence.json" ^
  -RequireFieldEvidence ^
  -ReportPath ".\release-readiness.json"
```

The expected public gate is `ReleaseReady=true` and `ReadyToPublish=true`. Without trusted Authenticode and the required real-device evidence, these values must remain false.

## Signed builds

Local certificate-store signing is documented in [SIGNING_zh-CN.md](../SIGNING_zh-CN.md). The optional Microsoft Artifact Signing workflow is documented in [ARTIFACT_SIGNING_zh-CN.md](../ARTIFACT_SIGNING_zh-CN.md). Signing credentials and certificates must never enter the repository.

## Store experiment

The Store/MSIX line is paused and is not part of the default build or CI. Maintainers can run the manual `Store MSIX experiment` workflow or use `Build-StoreMsix.ps1` for boundary testing. Its package identity is developmental; do not publish it as a Store-ready artifact. See [STORE_SUBMISSION_zh-CN.md](../STORE_SUBMISSION_zh-CN.md).
