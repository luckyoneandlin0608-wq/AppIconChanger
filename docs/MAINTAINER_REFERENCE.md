# Maintainer reference

This index records development and migration entry points that are intentionally kept out of the end-user README. The active production path is the native C# package described in [BUILDING.md](BUILDING.md).

## Active native entry points

- `AppIconChanger.exe`: GUI, preflight, apply, diagnostics, backup management, and evidence operations.
- `AppIconChanger-SelfTest.exe`: native self-test, regression replay, installer lifecycle, source rebuild, release manifest, and field-evidence gates.
- `AppIconChanger-Updater.exe`: isolated self-icon update.
- `Resolve-AppIconChangerFailure.exe`: migrated failure-analysis entry retained in source-package compatibility checks.
- `New-AppIconChangerRegressionCase.exe`: migrated issue-package to regression-case entry.
- `Test-AppIconChangerRegressionCases.exe`: migrated regression replay entry.
- `New-AppIconChangerFieldTestReport.exe`: migrated field-test report entry.
- `Test-AppIconChangerFieldEvidence.exe`: migrated field-evidence validation entry.
- `Merge-AppIconChangerFieldReports.exe`: migrated report merge entry.
- `Test-AppIconChangerReleaseReadiness.exe`: migrated release-readiness entry.
- `Test-AppIconChangerGoalCoverage.exe`: migrated goal-coverage entry.
- `AppIconChanger-IssuePackage.exe`: migrated issue-package entry.

Production packages consolidate these capabilities into the three native executables and do not ship script or shell-host backends.

## Source build and compatibility scripts

- `AppIconChanger-SelfTest.cmd`: developer convenience launcher for the native self-test.
- `Build-InstallerPackage.cmd`: migration-era installer build path.
- `Build-ExePackage.cmd`: migration-era executable package build path.
- `Build-ProtectedPackage.cmd`: legacy protected-package comparison path.
- `Invoke-AppIconChangerAcceptance.cmd`: legacy aggregate acceptance path.
- `New-AppIconChangerFieldTestReport.cmd`: field report template launcher.
- `Test-AppIconChangerFieldEvidence.cmd`: field evidence validator launcher.
- `Merge-AppIconChangerFieldReports.cmd`: field report merge launcher.
- `Test-AppIconChangerReleaseReadiness.cmd`: release-readiness audit launcher.
- `Test-AppIconChangerGoalCoverage.cmd`: engineering-goal coverage audit launcher.
- `Build-StoreMsix.ps1`: paused Store-safe experiment build.
- `Test-AppIconChangerSignatures.ps1`: Authenticode verification and publisher-consistency check.

The signing workflow is named `Artifact-signed release candidate` and its setup is documented in `ARTIFACT_SIGNING_zh-CN.md`. Store limitations are documented in `STORE_SUBMISSION_zh-CN.md`.

## Documentation and goal audits

`Test-AppIconChangerDocs.ps1` performs 文档一致性 checks. `Test-AppIconChangerGoalCoverage.ps1` performs the 目标覆盖审计. The detailed acceptance matrix remains in `VALIDATION_zh-CN.md`, while user-facing mechanism limits remain in `KNOWN_LIMITATIONS.md`.

## Diagnostics and issue workflow fields

Compatibility parsers and reports retain these stable fields:

- `Evidence` and `http/https` evidence references;
- `MechanismRule` and `MechanismRollback`;
- `RunOptions`, `ReproCommand`, and `ReproCommands`;
- `failure-summary.json`;
- `IssueSummaryUsed` and `IssueSummarySchema`;
- `PrimaryFinding` and `PrimaryFindingId`;
- `NextActions` and MissingEvidence details.

The GUI exposes 复制完整日志, a structured 失败弹窗, and 建议下一步. The EXE 包入口生成现场测试报告模板 remains a migration-time compatibility requirement.

## Release-readiness fields

Machine-readable release reports expose:

- `ReleaseReady`;
- `ReadyToPublish`;
- `NextActions`;
- `MissingEvidence`;
- 发布就绪 JSON and validation records.

These fields distinguish a successful build from a publishable release. Current beta builds remain blocked by signing and external field evidence.

## Compatibility policy

Experimental coverage and `MSIX / UWP` detection remain guarded. The Store experiment is paused; `desktop-full` is the active mode. No compatibility request may weaken the protected-target, backup, rollback, privacy, or no-shell-backend invariants.
