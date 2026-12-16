# Release checklist

Each tag produces one GitHub Release for both clients. The
[release workflow](../.github/workflows/release.yml) expects exactly these six
application assets.

| Platform | Archive | Checksum |
| --- | --- | --- |
| macOS, Apple Silicon | `rayline-macos-arm64.zip` | `rayline-macos-arm64.zip.sha256` |
| macOS, Intel | `rayline-macos-x86_64.zip` | `rayline-macos-x86_64.zip.sha256` |
| Windows x64 | `rayline-windows-x64.zip` | `rayline-windows-x64.zip.sha256` |

## Prepare the version

- Set `CFBundleShortVersionString` in `App/Info.plist` to `X.Y.Z` and
  increment `CFBundleVersion`. Update [CHANGELOG.md](../CHANGELOG.md).
- Use `vX.Y.Z` for stable releases. For a suffix such as `-rc.1` or
  `-beta.2`, follow the [pre-release checklist](PREPROD_RELEASE_CHECKLIST.md).
  The numeric version must match the plist. The Windows package receives
  the full version without the leading `v`.
- Check the proposed tag locally with `git tag --list 'v*'` and on the remote.
  Confirm the release commit, repository, tag and destination before pushing.
- Review `git status --short` and the entire outgoing diff. Exclude secrets,
  proxy links, private logs, machine-specific paths, binaries and local outputs.
  Check changes to the NuGet lock files against the expected ZXing.Net version
  and package hash.

## Local checks

Run the following commands from the repository root on macOS. Set `arch` to
`x86_64` for the Intel build. Use a fresh output directory for each build.
For an offline build, set `SING_BOX_BINARY` to a verified executable for
the target architecture.

```bash
set -euo pipefail
git diff --check
bash scripts/privacy_scan.sh
swift test
arch=arm64
out="$(mktemp -d)"
CI=1 BUILD_ARCH="$arch" APP_OUTPUT="$out/Rayline.app" bash App/build.sh
zip="rayline-macos-$arch.zip"
ditto -c -k --keepParent "$out/Rayline.app" "$out/$zip"
(cd "$out" && shasum -a 256 "$zip" > "$zip.sha256")
```

On Windows x64, use PowerShell 7.3+ and the .NET 10 SDK. Replace `X.Y.Z`
with the intended version, including any pre-release suffix.

```powershell
dotnet restore Windows/Client --locked-mode
dotnet restore Windows/Tests --locked-mode
dotnet build Windows/Client -c Release --no-restore
dotnet run --project Windows/Tests -c Release --no-restore
$out = Join-Path $env:TEMP ("rayline-" + [guid]::NewGuid())
./scripts/package_windows.ps1 -OutputDirectory $out -Version 'X.Y.Z'
```

The isolated tests use synthetic profiles and a fake proxy adapter. They
do not launch either client or sing-box. Keep local package output outside
the checkout. Packaging retrieves and checks the Apache 2.0 license text
for ZXing.Net. Runtime licenses come from the restored .NET packages.

## Rehearse and publish

- Run **Build & Release** manually against the release commit. A manual run
  uses the plist version, builds all three packages and verifies their names,
  ZIP integrity and checksums. It cannot publish a release.
- Linux checks the version and scans for private data first. Windows and
  macOS then build in parallel. One Mac runs the Swift tests and builds
  both architectures in separate directories. Verification requires all
  three packages before a tag can publish the release.
- Check the privacy scan, Swift tests, Windows tests and all three builds.
  Verify the platform artifacts as described below. Keep the existing
  [manual macOS checklist](MANUAL_GUI_CHECKLIST.md) separate from automated
  results. Record any untested platforms and review
  [known limitations](KNOWN_LIMITATIONS.md).
- When approved, push only the intended release tag for the reviewed commit.
  A tag push triggers publication after all builds and verification succeed.
  Only the publish job has write access to repository contents.
- Check that the release page for the tag contains all six application assets
  and has the correct stable or pre-release status. If publication fails,
  inspect any existing draft and uploaded assets before retrying.

## Verify the packages

Verify the downloaded files from the same release before extraction.
On macOS, from the directory containing the archives and checksums, run

```bash
shasum -a 256 -c rayline-macos-arm64.zip.sha256
shasum -a 256 -c rayline-macos-x86_64.zip.sha256
```

Each macOS archive contains one `Rayline.app` with the expected version,
build, architecture and bundled sing-box. Verify the signing and notarization
status for the release. The optional
[macOS artifact verifier](../scripts/verify_release_artifact.sh) invokes the
bundled sing-box to read its version. Use it only with trusted packages
when execution is appropriate. Supply `EXPECTED_VERSION=X.Y.Z` and
`EXPECTED_BUILD=N` from the plist.

On Windows, from the directory containing the Windows pair, run

```powershell
$zip = 'rayline-windows-x64.zip'
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
$line = (Get-Content -LiteralPath "$zip.sha256" -Raw).TrimEnd()
if ($line -ne "$hash  $zip") { throw 'Windows archive or checksum mismatch' }
```

The Windows archive must contain `Rayline.exe` and the self-contained
.NET runtime. It must exclude `sing-box.exe`, user profiles and local
configuration. The Windows client offers a SHA-256-verified download of
sing-box and supports selecting a verified local copy. See the
[Windows instructions](../Windows/README.md).
