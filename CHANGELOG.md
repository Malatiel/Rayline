# Changelog

All notable user-facing changes should be documented in this file.

This project uses semantic versioning where possible:

- patch releases for bug fixes, documentation, CI, and packaging improvements;
- minor releases for backward-compatible features;
- major releases for breaking changes.

## Unreleased

## 1.3.0 - 2026-12-16

The first release with packages for both macOS and Windows. Windows x64
is a portable preview with a bundled .NET runtime and a separate sing-box
download. The Windows executable is unsigned. GUI behavior was not tested
for this release.

### Added

- Rayline Möbius app icon for macOS and Windows, including the Windows
  tray and window icons.
- Windows x64 preview with encrypted profiles, HTTPS subscriptions,
  tray controls, TCP latency checks and optional Windows proxy management.
- Windows QR import from clipboard or image, bounded reconnects, Proxy Guard,
  subscription failover, scheduled refresh, fastest server selection and tunnel checks.
- Windows startup options, Russian and English UI, appearance settings,
  notifications, event diagnostics and verified sing-box download.
- Shared parser examples, locked Windows dependencies and isolated tests.
- One release workflow for two macOS ZIPs and a portable Windows x64 ZIP,
  each with a separate SHA-256 checksum.
- Windows import preview, one-time connections, named subscription filters,
  refresh history, persistent latency results and live filtered diagnostics.

### Fixed on Windows

- Respect external proxy changes during startup, active sessions and retries.
  Keep recovery available after a failed startup restore.
- Preserve profile selection and other TCP results when testing a filtered list.
- Rebuild links with local names and supported settings. Handle legacy
  Shadowsocks escapes and empty transport paths.

### Fixed on macOS

- Reject empty credentials and unsupported security modes, recognize mixed-case
  TLS, preserve gRPC service names and enable uTLS for REALITY without a fingerprint.
- Bound subscription downloads while reading, prevent overlapping refreshes
  and redact HTTP(S) URLs from diagnostics.
- Replace private files atomically, verify sing-box extraction before replacing
  an existing binary and restrict cleanup to matching orphan processes.
- Save proxy settings before changing them, retain recovery data on failure
  and wait for pending changes on disconnect and quit.

## 1.2.2 - 2026-12-14

### Fixed

- Deleting a subscription during a refresh no longer restores its profiles
  or changes the refresh status of another subscription.
- Profiles stay with their own subscription when two subscriptions share a
  name or include the same connection.
- Fatal log messages are highlighted as errors and excluded from the Info filter.
- Profile timeout labels follow the selected interface language.

## 1.2.1 - 2026-07-20

### Added

- Copying a profile link now asks for confirmation first, since the link
  carries the server password and the clipboard is readable by other apps.

### Fixed

- Release notes no longer list Apple Silicon by chip generation. The previous
  wording named M1, M2 and M3, which went stale with every new chip and read as
  if newer Macs were unsupported. Every Apple Silicon Mac runs the same arm64
  build.

### Documentation

- The roadmap now describes what actually shipped, and records the release's
  outstanding verification work instead of implying there is none.

## 1.2.0 - 2026-07-20

### Added

- Rayline can now start automatically when you log in, from a new Settings
  toggle.
- A connection that drops on its own is now retried automatically with a
  growing delay, up to six attempts. It can be turned off in Settings, and it
  never retries a connection that failed before it was established.
- The status card now reports when the tunnel is connected but not actually
  carrying traffic, which a latency reading alone cannot detect.
- Saved subscriptions can now refresh themselves every six hours.
- Optional server failover picks a working server within a subscription
  automatically. Off by default, because it makes sing-box probe a test URL
  through every server on repeat.

### Fixed

- Traffic to private and loopback addresses is now routed directly instead of
  through the proxy, so routers, NAS devices, printers, and other machines on
  your own network stay reachable while connected.
- Reconnecting after a Proxy Guard drop no longer overwrites the saved record
  of your own proxy settings, which previously left you restored onto a proxy
  that was no longer running.
- Pasting a proxy link into the subscription URL field now explains that it
  belongs in the import field below, instead of only reporting a bad URL.

### Documentation

- Known Limitations now states which traffic Rayline actually covers: it sets
  the macOS system SOCKS5 proxy rather than creating a TUN interface, so
  applications that ignore that setting connect directly.
- Known Limitations now lists every outgoing request Rayline can make, and how
  to turn each one off.
- The README no longer calls Rayline a VPN client, since it is a proxy client.

## 1.1.0 - 2026-06-14

### Added

- Bundled a native macOS app icon in release builds.
- GitHub issue templates now warn users not to paste proxy links, UUIDs,
  passwords, local paths, or raw logs.
- Support docs now describe safe redacted diagnostics export.
- Settings now includes a manual action to reset macOS SOCKS proxy state after
  interrupted sessions.
- The Status screen now shows a first-run setup checklist for sing-box and
  profile import.
- Profiles can now be imported in bulk from multiple links, base64 subscription
  bodies, one-shot HTTP(S) subscription URLs, or QR images copied to the
  clipboard.
- HTTP(S) subscription sources can now be saved locally, refreshed manually,
  and used to label imported profiles by source.
- Subscription refresh now reconciles saved profiles with the remote source by
  updating renamed profiles and removing stale profiles from that subscription.
- Empty or fully invalid subscription refreshes now fail safely without
  deleting previously saved profiles.
- Subscription rows now show profile counts, refresh status, and last refresh
  summaries or errors.
- Fastest-server selection now measures subscription latency with bounded
  concurrency instead of checking servers one by one.
- Profile rows now show cached latency states (`ms`, `timeout`, or not checked)
  while keeping the provider order from the subscription.

### Changed

- Renamed the project and macOS app to Rayline.
- Release archives are now named `rayline-macos-<arch>.zip`.
- New installations use `~/.rayline` for local data.

## 1.1.0-rc.1 - 2026-05-24

### Added

- GitHub issue templates now warn users not to paste proxy links, UUIDs,
  passwords, local paths, or raw logs.
- Support docs now describe safe redacted diagnostics export.
- Settings now includes a manual action to reset macOS SOCKS proxy state after
  interrupted sessions.
- The Status screen now shows a first-run setup checklist for sing-box and
  profile import.
- Profiles can now be imported in bulk from multiple links, base64 subscription
  bodies, one-shot HTTP(S) subscription URLs, or QR images copied to the
  clipboard.
- HTTP(S) subscription sources can now be saved locally, refreshed manually,
  and used to label imported profiles by source.
- Subscription refresh now reconciles saved profiles with the remote source by
  updating renamed profiles and removing stale profiles from that subscription.
- Empty or fully invalid subscription refreshes now fail safely without
  deleting previously saved profiles.
- Subscription rows now show profile counts, refresh status, and last refresh
  summaries or errors.
- Fastest-server selection now measures subscription latency with bounded
  concurrency instead of checking servers one by one.
- Profile rows now show cached latency states (`ms`, `timeout`, or not checked)
  while keeping the provider order from the subscription.

### Changed

- Renamed the project and macOS app to Rayline.
- Release archives are now named `rayline-macos-<arch>.zip`.
- New installations use `~/.rayline` for local data.

## 1.0.9 - 2026-05-21

### Changed

- Documented the product direction as a SwiftUI macOS app backed by sing-box,
  with native protocol experiments kept outside the production runtime path.
- Archived the legacy C++ native-core experiment on `archive-native-cpp-core`
  and removed the unused C++ build and test path from `main`.

## 1.0.8 - 2026-05-21

### Added

- Local release artifact verifier for ZIP archives, SHA256 files, app metadata,
  and bundled executables.
- Startup recovery for saved SOCKS proxy settings after interrupted sessions.
- Stale Rayline-owned sing-box process detection on app launch.
- Redacted diagnostics export from the log screen.

### Changed

- Connection error states now show targeted recovery hints.
- Release checklist and privacy docs now cover artifact verification,
  diagnostics export, and proxy recovery state.
- GitHub Actions workflows now opt into Node.js 24 and use Node 24-compatible
  checkout, artifact, and release actions.

## 1.0.7 - 2026-05-20

### Added

- Release workflow SHA256 checksum files for published macOS ZIP archives.
- BDD-style summary tests for Status, Profiles, and Settings screen behavior.

### Changed

- Split the SwiftUI app shell into focused Status, Profiles, Log, Settings, and
  shared view files.
- Reduced `ContentView` to navigation, orchestration, and app-level actions.
- Bumped macOS app version to `1.0.7`.

## 1.0.6 - 2026-05-20

### Added

- Public CI workflow for Swift and C++ tests on pull requests and pushes to
  `main`.
- Security policy with vulnerability reporting guidance and security boundaries.
- Privacy policy describing local data, logs, clipboard behavior, and network
  access.
- Contributor guide and pull request checklist with privacy/security review
  steps.

### Changed

- Bumped macOS app version to `1.0.6`.

## 1.0.5 - 2026-05-04

### Changed

- Prepared release `v1.0.5`.

### Notes

- See Git history for detailed changes before this changelog was introduced.
