# Security policy

## Supported versions

Only the latest source on the default branch receives security review. The project has not published a signed stable binary release. Test packages and CI artifacts are unsupported for long-term security maintenance.

## Report a vulnerability

Use GitHub's private vulnerability reporting or draft a private Security Advisory for this repository. Do not disclose a working exploit in a public issue.

Include only the information needed to reproduce the problem:

- affected commit SHA or release tag;
- Windows version, architecture, and privilege level;
- target mechanism and the operation selected;
- minimal reproduction steps;
- whether backup, rollback, install transaction, or package boundary was affected;
- SHA256 values for relevant artifacts;
- a sanitized log or issue-package summary.

Do not attach user images, application binaries, shortcuts, private application data, raw local paths, signing certificates, private keys, tokens, or credentials.

## Response expectations

This is a small open-source beta project without a guaranteed service-level agreement. Maintainers will try to acknowledge a complete private report within seven days, assess severity and reproducibility, and keep the reporter informed when practical. A fix is not considered complete until a sanitized regression case and the relevant backup/rollback tests pass.

## Security boundaries

AppIconChanger intentionally refuses to:

- bypass Windows ACLs or take ownership of `WindowsApps`;
- bypass or forge Authenticode and package signatures;
- force-modify protected system applications or shared browser hosts;
- continue after UAC is canceled;
- run PowerShell or a command shell as a production backend;
- silently mutate managed applications in a resident background process.

A proposal that requires removing one of these protections is a design change, not a routine bug fix, and may be rejected.

## SmartScreen and Defender

An unsigned SmartScreen unknown-publisher prompt is a reputation warning. It does not prove that a binary is malicious or safe.

A Microsoft Defender malware or potentially unwanted application detection is a separate security event. Do not disable Defender and do not create an exclusion. Preserve:

- the exact detection name;
- affected file SHA256;
- source commit and build method;
- Windows security intelligence version;
- whether the file came from a GitHub artifact, local build, or another source.

Send that information through private vulnerability reporting so the binary can be reproduced and investigated. Maintainers may submit a reproducible build to Microsoft as a suspected false positive; no detection should be dismissed without analysis.
