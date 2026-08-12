# Contributing

Contributions are welcome when they preserve AppIconChanger's safety model, rollback guarantees, and reproducible tests.

By participating, you agree to follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## Before opening an issue

- Search existing issues and [Known limitations](KNOWN_LIMITATIONS.md).
- Use the GUI preflight and export diagnostics or an issue package where possible.
- Remove private paths, usernames, images, executables, shortcuts, credentials, and application data.
- For a security issue, stop and follow [SECURITY.md](SECURITY.md) instead of opening a public issue.

Support questions belong in [SUPPORT.md](SUPPORT.md); reproducible defects belong in the bug-report template.

## Development setup

1. Use Windows 10 or Windows 11.
2. Install the .NET Framework 4.8 Developer Pack and Visual Studio Build Tools.
3. Fork and clone the repository.
4. Create a focused branch from `main`.
5. Build and test using [docs/BUILDING.md](docs/BUILDING.md).

## Design rules

- Keep `NativeGui` responsible for presentation and orchestration; put reusable behavior in `NativeCore`.
- Detect and classify a target before enabling a write path.
- Fail closed for uncertain, protected, system, shared-host, or signed targets.
- Preserve transactional backup and rollback for every enhanced write.
- Validate backup metadata and preserve current state before rollback.
- Do not bypass ACLs, signatures, `WindowsApps` ownership, or protected-system controls.
- Do not patch browser hosts, system launchers, or `Update.exe` as if they were the target app.
- Do not add PowerShell, `cmd.exe`, or another shell as a production backend.
- Keep asset scans mechanism-aware and restricted to icon-name allowlists.
- Keep Chinese and English localization semantically equivalent without putting both languages in the same normal UI string.
- Keep the Store experiment's restricted policy separate from desktop-full behavior.

## Tests required by change type

| Change | Minimum evidence |
| --- | --- |
| Detection rule | Positive fixture, negative fixture, preflight output, and disabled-action policy |
| Shortcut or resource write | Backup, apply, recent rollback, selected rollback, and hash restoration |
| Installer | Fresh install, upgrade, injected failure rollback, uninstall, and reinstall |
| UI or DPI | Relevant DPI screenshots, maximize/restore/resize, no clipping or repaint artifacts |
| Diagnostic format | Privacy review and backward-compatible parser/fixture |
| Packaging | Boundary verification, manifest verification, and clean source rebuild |
| Bug fix | Sanitized regression case that fails before the fix and passes after it |

## Pull requests

Keep pull requests small enough to review. The description should include:

- the problem and root cause;
- the chosen approach and safety impact;
- files and modules changed;
- exact commands run and their results;
- remaining risks or real-device evidence not collected;
- screenshots for visible UI changes.

Before requesting review, verify:

```bat
Build-Native.cmd
Builds\AppIconChanger-Native\AppIconChanger-SelfTest.exe -ReportPath "%TEMP%\AppIconChanger-SelfTest.json"
```

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerDocs.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerGoalCoverage.ps1
```

CI passing proves the automated scope only. Do not state that a change is public-release ready unless the release manifest, trusted signature, and real-device evidence gate also pass.

## Repository hygiene

Do not commit:

- build output or downloaded binaries;
- diagnostics, issue archives, field reports, or raw screenshots containing private data;
- certificates, private keys, tokens, Partner Center data, or signing endpoints tied to private infrastructure;
- user-specific absolute paths;
- third-party artwork without clear redistribution rights.

Use ASCII in source unless localized text or an existing Unicode file requires otherwise. Preserve the repository's configured line endings.
