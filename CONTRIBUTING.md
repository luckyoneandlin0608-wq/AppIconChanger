# Contributing

Contributions should preserve the project's safety boundaries and reproducible build checks.

## Development Setup

1. Use Windows 10 or Windows 11.
2. Install the .NET Framework 4.8 Developer Pack and Visual Studio Build Tools with MSBuild.
3. Clone the repository and run `Build-Native.cmd`.
4. Run `Builds\AppIconChanger-Native\AppIconChanger-SelfTest.exe` before opening a pull request.

## Change Rules

- Keep `NativeGui` focused on UI and orchestration; put reusable behavior in `NativeCore`.
- Preserve transactional backup and rollback for every write path.
- Do not add ACL bypasses, signature bypasses, WindowsApps ownership changes, or forced system-app modification.
- Do not add PowerShell, cmd, or another shell as a production backend.
- Add or update a sanitized regression case for a reproducible bug.
- Keep Chinese and English localization behavior consistent.
- Do not commit build output, diagnostics, field reports, certificates, tokens, or user-specific absolute paths.

## Pull Request Checks

- Native build succeeds with zero errors.
- Native self-test succeeds.
- PowerShell development scripts pass syntax parsing.
- Documentation and goal-coverage checks pass.
- New generated packages remain outside Git.
- UI changes are checked at relevant DPI scales and do not introduce clipping or repaint artifacts.

Real-device evidence is required before a change can be described as public-release ready. A passing CI build alone is not sufficient.
