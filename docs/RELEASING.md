# Release process

AppIconChanger has no stable public binary release yet. This checklist defines what must be true before a maintainer publishes one.

## 1. Select and freeze a commit

- Work from a clean `main` checkout.
- Record the commit SHA.
- Choose a unique version and build timestamp.
- Do not overwrite a previous ZIP, installer, manifest, checksum file, or audit report.
- Review the diff from the previous candidate and account for every production change.

## 2. Build from an approved environment

- Use the .NET Framework 4.8 Developer Pack and Visual Studio Build Tools.
- Clean intermediates.
- Build the native package, installer, source ZIP, and release manifest from the same commit.
- Keep generated artifacts outside Git.

## 3. Run automated gates

- Parse all PowerShell development scripts.
- Run the native production self-test.
- Run documentation consistency and engineering-goal coverage.
- Replay persisted regression cases.
- Validate installer install, upgrade, rollback-on-failure, uninstall, and reinstall.
- Verify package contents, manifest paths, byte counts, and SHA256 values.
- Confirm the production package contains no scripts, PDBs, DLL payloads, `bin`, or `obj` directories.
- Confirm the process tree contains no `cmd.exe`, `powershell.exe`, `pwsh.exe`, or `powershell_ise.exe` backend.

## 4. Collect real-device evidence

At least three environments should cover:

- Windows 10 and Windows 11;
- 100%, 125%, 150%, and 200% DPI, including a cross-monitor DPI transition;
- standard-user and administrator-required paths;
- normal shortcut, standard EXE, Flutter, Squirrel/Electron, PWA, Program Files, and protected/system-launcher behavior;
- SmartScreen/Defender observations and UAC cancellation;
- recent and selected rollback with before/after hashes.

Evidence must use SHA256 references or HTTPS links and must not expose raw private paths.

## 5. Sign and verify

For a trusted desktop release, sign:

- `AppIconChanger.exe`;
- `AppIconChanger-SelfTest.exe`;
- `AppIconChanger-Updater.exe`;
- `AppIconChangerSetup.exe`.

Use SHA256 and an RFC 3161 timestamp. Verify all files with `signtool verify /pa /all /v`, and ensure the publisher certificate is consistent. An unsigned package cannot be labeled ready for public release under the current policy.

## 6. Review release metadata

- `ReleaseReady=true`;
- `ReadyToPublish=true`;
- all `*Validated` fields are true;
- `MissingEvidence` is empty;
- checksums match every uploaded artifact;
- README, limitations, security policy, version, and release notes agree;
- branded-asset redistribution rights are confirmed.

## 7. Publish without rewriting history

- Create an annotated version tag.
- Create a GitHub pre-release first for beta candidates.
- Upload the installer ZIP, portable ZIP, source ZIP, release manifest, and checksum file.
- State the Windows requirements, beta status, signing publisher, known limitations, and rollback behavior.
- Never replace an uploaded binary under the same tag. Publish a new version for every byte change.

## Store/MSIX status

The Store line is paused. A local MSIX safety test does not satisfy Partner Center identity, certification, or public distribution requirements. Do not attach a development-identity MSIX to a public GitHub Release.
