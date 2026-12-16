# Rayline

Native desktop proxy clients for **VLESS**, **VMess**, **Shadowsocks**, and **Trojan**.
Both use [sing-box](https://github.com/SagerNet/sing-box) for the network protocols.

| Platform | Client | Getting started |
|---|---|---|
| macOS 13+, Apple Silicon and Intel | SwiftUI menu bar app | [Release builds](../../releases/latest) or [build from source](#build-from-source) |
| Windows 10/11 x64 | C# / .NET 10, Windows Forms | [Windows preview and build instructions](Windows/README.md) |

> **Scope:** Neither client creates a TUN interface. Only proxy-aware applications
> are covered. macOS sets the system SOCKS5 proxy. Windows defaults to a local
> HTTP/SOCKS5 listener with optional Windows HTTP/HTTPS proxy integration. See
> [Traffic Coverage](docs/KNOWN_LIMITATIONS.md#traffic-coverage) before relying on it.

The [release workflow](docs/RELEASE_CHECKLIST.md) builds one release per
version. Choose `rayline-macos-arm64.zip` for Apple Silicon,
`rayline-macos-x86_64.zip` for Intel or `rayline-windows-x64.zip` for
Windows, plus its matching `.sha256`. Older releases may only have macOS builds.
The portable Windows ZIP includes .NET. See the [Windows setup guide](Windows/README.md)
for sing-box, QR import, reconnect, subscription failover and diagnostics.
The instructions below cover macOS.

![macOS 13+](https://img.shields.io/badge/macOS-13%2B-blue)
![Apple Silicon](https://img.shields.io/badge/Apple_Silicon-supported-green)
![Intel](https://img.shields.io/badge/Intel-supported-green)

---

## macOS features

- **Multiple profiles** — save, rename, delete, and switch between proxy profiles (stored locally in `~/.rayline/profiles.json` with `0600` permissions)
- **Bulk import** — paste multiple proxy links, import base64 subscription bodies, or decode a QR image from the clipboard
- **Persistent subscriptions** — refresh manually or on a schedule, keep provider order and label imported profiles by source
- **Subscription reconciliation** — refresh updates renamed profiles, removes stale profiles from that subscription, and fails safely when a subscription returns no valid profiles
- **Export / copy link** — reconstruct a shareable proxy URL from any saved profile
- **Auto-connect** — optionally reconnect to the active profile on app launch
- Supports **VLESS** (TCP / WS / gRPC / HTTP/2, TLS, REALITY), **VMess**, **Shadowsocks** (SIP002 + legacy), **Trojan**
- Live **TCP latency** display for the active connection and cached profile latency states (`ms`, `timeout`, or not checked)
- Packet sent / received counters
- **Theme switcher** — system, light, or dark appearance
- **Toast notifications** — on connect, disconnect, error, and clipboard actions
- **Log filtering** — search by text, filter by level (all / error / warning / info), copy to clipboard
- **Redacted diagnostics export** — support reports remove proxy links, UUIDs, passwords, emails, and local paths before writing to disk
- Automatic macOS system SOCKS5 proxy configuration with previous proxy settings restored on disconnect
- Startup recovery restores saved SOCKS proxy settings and stops stale Rayline-owned sing-box processes after crash or force quit
- Manual SOCKS proxy reset action in Settings for recovery after interrupted sessions
- First-run checklist for preparing sing-box and adding a profile
- Bundled sing-box support, automatic download, or local binary selection from the UI
- **Supply-chain protection**: sing-box is downloaded from a pinned release with SHA256 checksum verification
- IPv4 and **IPv6** endpoint support
- Bilingual UI (Russian / English)

---

## Requirements

| Requirement | Version |
|---|---|
| macOS | 13 Ventura or newer |
| Architecture | Apple Silicon (arm64) or Intel (x86_64) |
| Xcode Command Line Tools | any recent version (`xcode-select --install`) |
| sing-box | v1.11.4 (pinned; bundled, downloaded automatically, or selected locally) |

---

## Quick start (pre-built)

1. Download the archive for your Mac from the [latest stable release](../../releases/latest), or from the [releases page](../../releases) if you are testing a pre-release:
   - `rayline-macos-arm64.zip` for Apple Silicon
   - `rayline-macos-x86_64.zip` for Intel
2. Download the matching `.sha256` file and verify the archive:
   ```bash
   shasum -a 256 -c rayline-macos-arm64.zip.sha256
   ```
3. Unzip and drag `Rayline.app` to `/Applications`.
4. Open the app — if sing-box is missing, download it automatically or choose a local `sing-box` executable.
5. Paste a proxy URL, multiple proxy URLs, a subscription body, or add a subscription source from the Profiles tab.
6. Select a profile and click **Connect**.

> **Gatekeeper prompt:** if you use an unsigned local build, macOS may show an "unidentified developer" warning. Signed and notarized release builds should open normally.
>
> **Pre-releases:** release candidates are published for testing and feedback.
> Check [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md) before relying on
> a pre-release for daily use.

---

## Build from source

```bash
# Clone
git clone https://github.com/Malatiel/rayline-macos.git
cd rayline-macos

# Build the macOS app (uses SING_BOX_BINARY when set, otherwise downloads pinned sing-box)
cd App && bash build.sh

# The app is now at ../Rayline.app
open ../Rayline.app
```

Each macOS archive contains the SwiftUI app and bundled sing-box.
For offline/local builds, point `SING_BOX_BINARY` at an existing executable:

```bash
cd App
SING_BOX_BINARY=/path/to/sing-box bash build.sh
```

### Run tests

```bash
# Swift tests (proxy parser, profile manager, VPN manager)
swift test
```

Windows tests read the same parser fixtures as the Swift suite. See
[CONTRIBUTING.md](CONTRIBUTING.md) for local checks and privacy review steps.
For release steps, see [docs/RELEASE_CHECKLIST.md](docs/RELEASE_CHECKLIST.md).
For release-candidate checks, see
[docs/PREPROD_RELEASE_CHECKLIST.md](docs/PREPROD_RELEASE_CHECKLIST.md).
Release archives can be checked locally with:

```bash
EXPECTED_VERSION=X.Y.Z EXPECTED_BUILD=N scripts/verify_release_artifact.sh release/rayline-macos-arm64.zip
```

---

## Supported URL formats

| Protocol | Example |
|---|---|
| VLESS | `vless://uuid@host:port?security=reality&pbk=...&sid=...&fp=chrome#Name` |
| VMess | `vmess://base64encodedJSON` |
| Shadowsocks | `ss://base64(method:password)@host:port#Name` |
| Trojan | `trojan://password@host:port?security=tls&sni=host#Name` |

URLs can be pasted directly from share links — embedded whitespace and line-breaks (introduced by some messengers) are stripped automatically before parsing.

---

## Architecture

```
Rayline/
├── App/                        # Swift macOS app (SwiftUI)
│   ├── RaylineApp.swift           # App entry point (MenuBarExtra)
│   ├── ContentView.swift       # Navigation shell and app-level actions
│   ├── StatusScreen.swift      # Main connection screen
│   ├── ProfilesScreen.swift    # Profile list and import UI
│   ├── LogScreen.swift         # Connection diagnostics log
│   ├── SettingsScreen.swift    # App settings
│   ├── SharedViews.swift       # Reusable SwiftUI components
│   ├── AppPaths.swift          # Data directory selection and legacy fallback
│   ├── VPNManager.swift        # sing-box lifecycle, proxy settings, TCP ping
│   ├── ProxyParser.swift       # URL parser, config generator, URL export
│   ├── ProfileManager.swift    # Multi-profile CRUD, persistence (~/.rayline/)
│   ├── SubscriptionManager.swift # HTTP(S) subscription sources and refresh
│   ├── StatusSummary.swift     # Presentation model for connection state
│   ├── ProfilesSummary.swift   # Presentation model for profile state
│   ├── SettingsSummary.swift   # Presentation model for settings state
│   ├── LifecycleRecovery.swift # Startup cleanup after crash or force quit
│   ├── DiagnosticExporter.swift # Redacted support diagnostics export
│   ├── LanguageManager.swift   # Bilingual support (RU / EN)
│   ├── ThemeManager.swift      # System / light / dark appearance
│   ├── ToastManager.swift      # Toast notification state
│   └── build.sh                # Build script (downloads sing-box, compiles Swift)
│
├── Tests/
│   ├── ProxyParserTests.swift  # Parser, Codable, and toURL round-trip tests
│   ├── SubscriptionManagerTests.swift # Subscription refresh and latency tests
│   ├── ProfileManagerTests.swift # Profile persistence and permissions tests
│   └── shared_test_cases.json  # Shared Swift and C# parser fixtures
│
├── Windows/
│   ├── Client/                 # WinForms application and tray
│   ├── Core/                   # Profiles, sing-box, storage and WinINet
│   └── Tests/                  # Offline tests without a client process
│
└── .github/workflows/release.yml  # Builds both clients and verifies release archives
```

The Swift app (`App/`) bundles sing-box. The Windows preview (`Windows/`)
supports a separate verified download. Native protocol experiments are
kept outside `main`. The archived C++
experiment remains available on the `archive-native-cpp-core` branch for
history. See [docs/ROADMAP.md](docs/ROADMAP.md) for the product direction.

---

## How the macOS client works

1. **Parse** — the proxy URL is validated and decoded into a `ProxyConfig` struct.
2. **Generate** — a sing-box JSON configuration is written to `~/.rayline/singbox.json` with owner-only permissions (`0600`).
3. **Launch** — sing-box is started as a child process; its output is tailed into the log view.
4. **Proxy** — current macOS SOCKS5 proxy settings are saved, then the system SOCKS5 proxy is set to `127.0.0.1:10808` for all active network services.
5. **Monitor** — a background timer measures TCP RTT to the proxy server every 3 s and displays it in the status card.
6. **Cleanup** — on disconnect, sing-box is terminated, the saved SOCKS5 proxy settings are restored, and the generated config file is deleted.

---

## macOS security notes

- **sing-box supply chain**: the binary is downloaded from a **pinned release tag** (`v1.11.4`) with **SHA256 checksum verification** in both the build script and the Swift app. To update, change the version, tag, and hashes in `App/build.sh` and `App/VPNManager.swift`.
- **Profile storage**: saved profiles (`~/.rayline/profiles.json`) are written with `0600` permissions — only the owner can read credentials. No sensitive data is stored in UserDefaults.
- **Subscription storage**: saved subscription URLs (`~/.rayline/subscriptions.json`) are written with `0600` permissions. Treat subscription URLs as secrets because they may contain account tokens.
- The generated sing-box config file (`~/.rayline/singbox.json`) is written with `0600` permissions so other local users cannot read proxy credentials.
- **Input validation**: URI parsing includes bounds-checked IPv6 bracket stripping, guarded port parsing, and validation for supported proxy URL schemes.
- All user-supplied strings are JSON-escaped before being embedded in the sing-box config (including control characters such as `\n`, `\r`, `\t`).
- In the Swift app, `networksetup` is invoked via `Process` with an argument array — no shell is involved, so network service names with special characters cannot cause command injection.
- Before enabling the local SOCKS5 proxy, the Swift app snapshots each network service's previous SOCKS proxy state and restores it on disconnect instead of blindly disabling user proxy settings.
- Clipboard operations (copy link, copy log) are triggered only by explicit user action.

For vulnerability reporting and supported versions, see [SECURITY.md](SECURITY.md).
For local data handling, logs, clipboard behavior, and uninstall notes, see
[PRIVACY.md](PRIVACY.md).
For common local issues, see [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md).
For safe support requests, see [SUPPORT.md](SUPPORT.md).

---

## Known limitations

- GUI clickability is currently verified manually with
  [docs/MANUAL_GUI_CHECKLIST.md](docs/MANUAL_GUI_CHECKLIST.md).
- Latency values are TCP reachability and RTT signals, not throughput
  benchmarks.
- macOS builds are notarized only when Apple Developer ID credentials are
  configured in the release workflow.
- Rayline uses sing-box as the production protocol backend and does not ship a
  self-written production protocol engine.

See [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md) for the full list.

---

## Project documents

- [CHANGELOG.md](CHANGELOG.md) — release notes.
- [CONTRIBUTING.md](CONTRIBUTING.md) — local checks and pull request rules.
- [SECURITY.md](SECURITY.md) — vulnerability reporting and security boundaries.
- [PRIVACY.md](PRIVACY.md) — local data and log handling.
- [SUPPORT.md](SUPPORT.md) — safe support request guidance.
- [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md) — current release and testing limitations.
- [docs/MANUAL_GUI_CHECKLIST.md](docs/MANUAL_GUI_CHECKLIST.md) — manual GUI checks before release.
- [docs/PREPROD_RELEASE_CHECKLIST.md](docs/PREPROD_RELEASE_CHECKLIST.md) — release-candidate checklist.
- [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md) — common local issues.
- [docs/RELEASE_CHECKLIST.md](docs/RELEASE_CHECKLIST.md) — release process.
- [docs/ROADMAP.md](docs/ROADMAP.md) — product direction and planned work.

---

## License

MIT
