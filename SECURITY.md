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

An unsigned SmartScreen unknown-publisher prompt is a reputation warning. A Microsoft Defender malware or potentially unwanted application detection is a separate security event: do not disable Defender or create an exclusion. Preserve the detection name, affected file SHA256, build commit, and Windows security intelligence version, then use the private reporting flow.
