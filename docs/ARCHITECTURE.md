# Architecture

This document describes the native desktop architecture and the invariants that contributors must preserve.

## Runtime boundary

The production package consists of three .NET Framework 4.8 executables and their DPI configuration files:

| Executable | Responsibility |
| --- | --- |
| `AppIconChanger.exe` | WinForms UI and user-driven orchestration |
| `AppIconChanger-SelfTest.exe` | Regression tests, package validation, and release-readiness reports |
| `AppIconChanger-Updater.exe` | Isolated replacement of AppIconChanger's own icon resources |

The installed application does not use PowerShell, `cmd.exe`, or another shell host as a backend. Development scripts in the repository are outside the production runtime boundary.

## Components

### NativeGui

`NativeGui` owns presentation and orchestration only. It collects user intent, renders preflight results, requests confirmation, and calls typed services in `NativeCore`.

UI code must not independently implement resource mutation, target discovery, backup formats, or rollback rules.

### NativeCore

`NativeCore` is linked into the native executables and contains the reusable application behavior:

- target and application-mechanism detection;
- shortcut parsing and Unicode Shell Link writes;
- standard EXE group-icon resource handling;
- Flutter, Squirrel/Electron, and whitelisted runtime-asset synchronization;
- Chrome/Edge PWA source and shortcut synchronization;
- target protection and Authenticode policy;
- typed backup, rollback, and backup maintenance;
- managed-app profiles and drift detection;
- diagnostics, issue classification, regression fixtures, and field evidence;
- localization, DPI helpers, and distribution-mode policy.

### NativeInstaller

`NativeInstaller` is a per-user installer. It stages files, applies changes transactionally, normalizes payload attributes, registers shortcuts and uninstall metadata, and rolls back a failed install. It must not leave a mixed-version directory after failure.

### NativeSelfTest

`NativeSelfTest` verifies behavior and release claims. Its checks include target fixtures, backup/rollback, installer lifecycle, package contents, forbidden shell-host descendants, regression replay, field evidence, and release-manifest contracts.

### NativeBuildTools

`NativeBuildTools` creates deterministic ZIP artifacts and verifies package boundaries, hashes, manifests, and forbidden entries. Build success and public-release readiness are separate states.

## Operation pipeline

An icon change follows this sequence:

1. Parse the selected shortcut or executable.
2. Detect the application kind, real executable, host relationship, and candidate assets.
3. Apply distribution and protected-target policy.
4. Produce a preflight plan with risk, confidence, recommendations, and disabled actions.
5. Validate the source image by file signature rather than extension alone.
6. Resolve whether elevation is required; cancellation stops the operation.
7. Create a typed backup and metadata before the first target write.
8. Apply the selected shortcut, EXE, PWA, or runtime-asset transaction.
9. Send the icon-cache refresh notification when required.
10. Record the managed-app profile only after a successful transaction.

## Safety invariants

Changes that violate any of these invariants should not be merged:

- Unknown, protected, shared-host, or system targets fail closed.
- `WindowsApps`, ACL ownership, and package-signature protections are not bypassed.
- Shared browser executables and system launchers are never treated as the target application EXE.
- Every enhanced write has a backup and a tested rollback path.
- Rollback validates backup metadata before restoring and preserves the current state first.
- A modified third-party EXE is reported as signature-impacting; the tool does not claim to preserve its publisher signature.
- Asset scans use mechanism-aware locations and whitelisted icon names. Generic business images are not bulk-replaced.
- Managed-app drift detection is user-visible and reapply requires confirmation; no resident watcher silently mutates files.
- Production packages contain no scripts, debug output, or shell-host backend.

## Distribution modes

`desktop-full` is the active desktop mode and exposes the complete guarded feature set.

`store-msix-safe` is a paused experimental mode. It restricts operations to user-directory shortcuts and dedicated Chrome/Edge PWA icon sources. EXE mutation, runtime-asset writes, elevation, protected-location writes, self mutation, and other MSIX/UWP writes are disabled. A successful development MSIX build is not proof of Partner Center submission readiness.

## Data locations

User-owned persistent data is stored below `%LOCALAPPDATA%\AppIconChanger`:

- `Icons`: durable ICO files referenced by shortcuts;
- `Backups`: typed backup sets and `backup-info.txt` metadata;
- `ManagedApps`: managed-app profiles and private icon-source copies;
- `settings.json`: selected UI language and user settings.

Diagnostics and issue packages record paths and summaries only where required. They must not copy the user's source image, application EXE, shortcut, private application data, signing material, or credentials.
