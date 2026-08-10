# Security Policy

## Supported Version

Only the latest source on the default branch is actively reviewed. Published beta binaries are provided for testing and may be unsigned.

## Reporting a Vulnerability

Please use the repository's private GitHub Security Advisory reporting flow. Do not publish a working exploit, private user path, diagnostic archive, certificate, or token in a public issue.

Include:

- affected commit or release tag;
- Windows version and privilege level;
- the target mechanism, without private file contents;
- a minimal reproduction;
- whether backup or rollback was affected;
- hashes of relevant artifacts when available.

## Security Boundaries

AppIconChanger intentionally refuses to bypass Windows ACLs, Authenticode checks, WindowsApps ownership, UWP/MSIX package protection, or protected system-file controls. A report that requires disabling these boundaries should be described as a feature proposal, not a vulnerability fix.

Never commit signing certificates, private keys, GitHub tokens, Partner Center credentials, or unredacted field-evidence packages.
