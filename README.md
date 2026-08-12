# AppIconChanger

AppIconChanger is a native Windows utility for changing application icons while keeping the operation inspectable and reversible.

[![Native build and self-test](https://github.com/luckyoneandlin0608-wq/AppIconChanger/actions/workflows/ci.yml/badge.svg)](https://github.com/luckyoneandlin0608-wq/AppIconChanger/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-pink.svg)](LICENSE)

[Chinese documentation / 中文文档](README_zh-CN.md)

> **Beta status:** the project is suitable for testing and development. Current GitHub binaries are unsigned, so Windows SmartScreen may show an unknown-publisher warning. A successful local build is not the same as Microsoft Store submission approval.

SmartScreen reputation warnings and Microsoft Defender malware detections are different. If Defender reports a malware or potentially unwanted application detection, do not disable protection or add an exclusion. Keep the detection details and file SHA256, then report it through the security process so the build can be investigated or submitted to Microsoft as a suspected false positive.

## Download

Unsigned beta installers are available on [GitHub Releases](https://github.com/luckyoneandlin0608-wq/AppIconChanger/releases). Extract the downloaded ZIP completely before running `AppIconChangerSetup.exe`, and compare its SHA256 value with the release checksum file.

## Features

- Change a regular Windows shortcut (`.lnk`) without modifying the application.
- Read and write shortcut metadata through the Unicode Windows Shell Link API, including paths that contain Chinese or Japanese characters.
- Patch standard Windows EXE group-icon resources for taskbar and Alt+Tab icons.
- Synchronize supported runtime icon assets for Flutter and common desktop layouts.
- Detect and update dedicated Chrome/Edge PWA icon sources without patching the shared browser executable.
- Detect Squirrel/Electron application layouts and follow the current `app-*` executable.
- Create transactional backups and support recent or selected rollback.
- Track managed applications and explicitly reapply an icon after an application update.
- Export diagnostics, issue packages, regression cases, and field-evidence reports.
- Use a Per-Monitor-V2-aware native WinForms interface with Chinese and English UI modes.

## Safety Boundaries

The default path changes only the shortcut icon. Enhanced operations require an explicit selection and create a backup first.

AppIconChanger does not take ownership of `WindowsApps`, bypass ACLs, bypass code-signing checks, or force-edit protected system applications. MSIX/UWP targets and unsafe system launchers are diagnostics-only. Browser PWA handling updates the dedicated PWA icon source and shortcut; it does not patch Chrome or Edge itself.

The Store/MSIX build enables a restricted safe mode. It only changes user-directory shortcuts and dedicated Chrome/Edge PWA icon sources. It never elevates, patches/restores EXEs, writes runtime assets, or modifies protected/MSIX locations. See [STORE_SUBMISSION_zh-CN.md](STORE_SUBMISSION_zh-CN.md) for the packaging boundary and remaining Partner Center requirements.

## Architecture

- `NativeGui`: native C# WinForms application.
- `NativeCore`: detection, shortcut, EXE resource, PWA, backup, rollback, diagnostics, localization, and update-reapply services.
- `NativeSelfTest`: native regression and release-readiness checks.
- `NativeUpdater`: native self-icon update helper.
- `NativeInstaller`: native per-user installer and uninstaller.
- `NativeBuildTools`: package, manifest, and release-boundary verification.

Production packages contain no PowerShell backend. The PowerShell files in this repository are development, compatibility, and historical acceptance tools; the installed application does not require them.

## Requirements

- Windows 10 or Windows 11
- .NET Framework 4.8 runtime for users
- .NET Framework 4.8 Developer Pack and MSBuild for source builds
- Windows 10/11 SDK only when building MSIX packages

## Build

Build the native portable package:

```bat
Build-Native.cmd
```

The default output is `Builds\AppIconChanger-Native`.

Build the native installer:

```bat
Build-Installer-Native.cmd
```

Build a versioned unsigned release candidate:

```bat
Build-Release-Native.cmd ".\Builds\Releases" 0.3.2-beta-localization-v1
```

For a publicly trusted non-Store candidate, use either the local OV/EV certificate flow in [SIGNING_zh-CN.md](SIGNING_zh-CN.md) or the manual GitHub OIDC flow in [ARTIFACT_SIGNING_zh-CN.md](ARTIFACT_SIGNING_zh-CN.md). The Artifact Signing workflow signs the three native executables first, builds the installer from those signed files, signs the installer, and rejects mixed or invalid publisher certificates. It does not publish a GitHub Release automatically.

Build a development MSIX after configuring package identity and signing inputs:

```powershell
.\Build-StoreMsix.ps1 -IdentityName 'AppIconChanger.Dev' -Publisher 'CN=AppIconChanger Development' -PackageVersion '0.3.4.0'
```

## Test

Run the native package self-test:

```bat
Builds\AppIconChanger-Native\AppIconChanger-SelfTest.exe -ReportPath "%TEMP%\AppIconChanger-SelfTest.json"
```

Run source-document and goal-coverage checks:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerDocs.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerGoalCoverage.ps1
```

The repository CI builds the native package and runs the non-interactive native self-test. Public release readiness still requires real Windows 10/11, DPI, UAC, Defender/SmartScreen, and application-matrix evidence plus a valid code-signing result.

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) before submitting a change. Security reports should follow [SECURITY.md](SECURITY.md).

## License

Source code is licensed under the [MIT License](LICENSE). Bundled assets may have different terms; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and the font license in `Resources/Fonts/OFL-MaoKenTangYuan.txt`.
