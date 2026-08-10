# Native regression fixtures

This directory contains sanitized `appiconchanger.regression-case.v1` fixtures only.
Fixtures must not contain raw paths, user files, diagnostics logs, images, shortcuts or executables.

Current matrix:

- `standard-lnk-cache-stale`: shortcut-only user flow and icon-cache guidance.
- `standard-exe-no-group-icon`: standard EXE resource fallback guidance.
- `flutter-runtime-file-in-use`: EXE plus Flutter runtime asset policy.
- `squirrel-update-cache`: Squirrel app-* EXE and updater-host policy.
- `chrome-pwa-cache`: Chrome PWA icon source and shortcut policy.
- `edge-pwa-path-missing`: Edge PWA path-loss recovery guidance.
- `msix-uwp-diagnostics-only`: MSIX/UWP diagnostics-only policy.
- `unsupported-invalid-image`: unknown target and image validation guidance.
- `system-launcher-access-cache`: protected Windows/WSL/system host shortcut-only policy.

Replay all fixtures with:

```cmd
AppIconChanger-SelfTest.exe -RegressionCases "RegressionCases" -ReportPath "replay-report.json"
```

Every fixed failure class should add or update a fixture. A changed policy or recommendation must be reviewed explicitly instead of silently rewriting expectations.
