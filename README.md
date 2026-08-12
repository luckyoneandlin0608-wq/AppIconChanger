# AppIconChanger

A native Windows utility for changing application icons with explicit detection, transactional backups, and rollback.

[![Native build and self-test](https://github.com/luckyoneandlin0608-wq/AppIconChanger/actions/workflows/ci.yml/badge.svg)](https://github.com/luckyoneandlin0608-wq/AppIconChanger/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/code-MIT-ec73b7.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-8d68db.svg)](docs/BUILDING.md)

[简体中文](README_zh-CN.md) | [Build from source](docs/BUILDING.md) | [Architecture](docs/ARCHITECTURE.md) | [Known limitations](KNOWN_LIMITATIONS.md)

> **Project status: beta.** The source repository is public and the native desktop application is the active development target. There is no signed stable release yet. Do not treat CI artifacts or local test packages as public-release binaries.

## Why this project exists

Windows does not use one universal icon source. A desktop shortcut, the taskbar, a tray icon, a Flutter asset, an Electron installation, and a browser PWA can all read different files or resources. AppIconChanger detects the target mechanism first, shows the proposed operations, and creates a backup before any enhanced write.

The project favors an explainable failure over modifying an uncertain or protected target.

## Capabilities

| Target | Support | What is changed |
| --- | --- | --- |
| Standard `.lnk` shortcut | Stable path | Shortcut `IconLocation` and the Windows icon cache notification |
| Standard Win32 EXE | Enhanced | Windows group-icon resources, after backup and confirmation |
| Flutter desktop app | Enhanced | Recognized `icon*.ico` and `icon*.png` runtime assets |
| Squirrel / Electron app | Enhanced | Current `app-*` executable and recognized app icon assets |
| Chrome / Edge PWA | Supported | Dedicated PWA icon source, MD5 metadata, and shortcuts; never the browser host EXE |
| WSL or system launcher | Shortcut only | Shortcut icon; protected host executables are not modified |
| MSIX / UWP / Store app | Diagnostics only | Detection and explanation; no `WindowsApps` or package mutation |

Additional features include:

- native Unicode Shell Link handling for Chinese, Japanese, spaces, and long paths;
- preflight plans with risk, confidence, recommended actions, and disabled actions;
- typed backups, recent/selected rollback, and backup maintenance;
- managed-app drift detection and user-confirmed reapply after an application update;
- privacy-conscious diagnostics, issue packages, regression cases, and field-evidence reports;
- Per-Monitor-V2-aware WinForms UI with separate Chinese and English modes;
- a production package boundary that forbids PowerShell or command-shell backends.

## Quick start from source

### Requirements

- Windows 10 or Windows 11
- .NET Framework 4.8 runtime
- .NET Framework 4.8 Developer Pack for compilation
- Visual Studio Build Tools or Visual Studio with MSBuild

Clone the repository, then build the portable native package:

```bat
Build-Native.cmd
```

Run the self-test:

```bat
Builds\AppIconChanger-Native\AppIconChanger-SelfTest.exe -ReportPath "%TEMP%\AppIconChanger-SelfTest.json"
```

Start the application:

```bat
Builds\AppIconChanger-Native\AppIconChanger.exe
```

Build the per-user installer:

```bat
Build-Installer-Native.cmd
```

See [Building and testing](docs/BUILDING.md) for clean builds, release candidates, test commands, and troubleshooting.

## Safety model

The default operation changes only the shortcut icon. EXE resources and runtime assets are opt-in enhanced operations.

AppIconChanger does not:

- take ownership of `WindowsApps`;
- bypass Windows ACLs or code-signing checks;
- patch protected system executables or shared browser hosts;
- silently monitor or rewrite managed applications in the background;
- preserve a third-party Authenticode signature after modifying that EXE.

Every supported enhanced write must have a corresponding backup and rollback path. See [Known limitations](KNOWN_LIMITATIONS.md) before testing against third-party software.

## SmartScreen and Defender

Current test binaries are unsigned, so SmartScreen may show an unknown-publisher warning. This is a reputation warning, not proof that a file is safe.

If Microsoft Defender reports malware or a potentially unwanted application, do not disable protection and do not add an exclusion. Preserve the detection name, file SHA256, source commit, and security intelligence version, then report it through the process in [SECURITY.md](SECURITY.md).

## Architecture

The production application is native C#/.NET Framework 4.8:

- `NativeGui` owns the WinForms interface and orchestration.
- `NativeCore` owns detection, mutation policies, backups, rollback, PWA handling, diagnostics, and managed-app state.
- `NativeSelfTest` owns non-interactive regression and release-readiness checks.
- `NativeInstaller` owns per-user install, upgrade, transaction recovery, and uninstall.
- `NativeUpdater` performs the isolated self-icon update flow.
- `NativeBuildTools` verifies package and release-manifest boundaries.

Production packages do not contain or invoke a PowerShell backend. Root PowerShell files remain development and migration tools only. See [Architecture](docs/ARCHITECTURE.md) for the component and transaction model.

## Distribution status

| Channel | Status | Notes |
| --- | --- | --- |
| Source | Public | MIT-licensed code; branded artwork has separate terms |
| Native desktop build | Active beta | Full feature set; public binaries remain unsigned |
| GitHub Release | Not published | Requires a reviewed candidate, checksums, test evidence, and signing decision |
| Microsoft Store / MSIX | Paused experiment | Safe-mode package builds locally, but Partner Center identity and submission are incomplete |

The Store experiment is intentionally outside the default CI path. Its reduced feature boundary and remaining requirements are documented in [STORE_SUBMISSION_zh-CN.md](STORE_SUBMISSION_zh-CN.md).

## Documentation

- [Building and testing](docs/BUILDING.md)
- [Architecture and safety invariants](docs/ARCHITECTURE.md)
- [Release process](docs/RELEASING.md)
- [Known limitations](KNOWN_LIMITATIONS.md)
- [Validation matrix (Chinese)](VALIDATION_zh-CN.md)
- [Contributing](CONTRIBUTING.md)
- [Security policy](SECURITY.md)
- [Support](SUPPORT.md)

## Contributing

Bug reports and focused pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) before changing a write path, detection rule, backup format, or package boundary.

## License

Source code is licensed under the [MIT License](LICENSE). The bundled font and branded product artwork have separate terms; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
