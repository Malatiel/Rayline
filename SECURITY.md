# Security Policy

Rayline is a desktop proxy client for macOS and Windows. It handles proxy credentials, generated
sing-box configuration files, system proxy settings, and network traffic routing.
Please treat security reports as sensitive.

## Supported Versions

Security fixes are provided for the latest public release and the current
`main` branch. Older releases may not receive backported fixes.

## Reporting a Vulnerability

Please do not open a public issue for vulnerabilities.

Use GitHub private vulnerability reporting if it is available for this
repository. If it is not available, contact the maintainer through GitHub and
share only the minimum information needed to establish a private channel.

Useful report details:

- affected Rayline version or commit;
- operating system version and CPU architecture;
- whether sing-box was bundled, downloaded by Rayline, or selected manually;
- reproduction steps with test credentials only;
- expected and actual impact.

Do not include real proxy links, passwords, private keys, Apple certificates,
personal network names, or logs containing credentials.

## Security Boundaries

Rayline aims to:

- use owner-only files on macOS and current-user DPAPI encryption on Windows;
- avoid shell execution for user-controlled command arguments;
- verify downloaded sing-box archives against pinned SHA256 checksums;
- restore previous macOS SOCKS or optional Windows HTTP/HTTPS settings on disconnect.

On Windows, Rayline offers a pinned download or a local selection. It
checks the SHA-256 of sing-box and the presence and digest of the adjacent
`libcronet.dll` before each launch. Verify manually selected downloads
independently and keep their directory private. See
[Windows setup and limitations](Windows/README.md).

Rayline does not claim to provide anonymity guarantees, censorship-resistance
guarantees, malware protection, or audited cryptographic implementations.

## Dependency Updates

The macOS bundled/downloaded sing-box version is pinned in both `App/build.sh` and
`App/VPNManager.swift`. Updating sing-box requires updating the version, release
tag, SHA256 checksums, and compatibility tests for generated configuration.
For Windows update the archive and all file sizes and digests in
[`BackendDownload.cs`](Windows/Core/BackendDownload.cs). Check upstream
release metadata and inspect the archive before changing the allowlist.
Review ZXing.Net version and hash changes in all three NuGet lock files
and the [packaging script](scripts/package_windows.ps1) together.
