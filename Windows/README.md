# Rayline for Windows

Rayline is available as a portable preview for Windows 10/11 x64 starting with v1.3.0.
Download [rayline-windows-x64.zip](https://github.com/Malatiel/rayline-macos/releases/latest/download/rayline-windows-x64.zip)
and its [SHA-256 checksum](https://github.com/Malatiel/rayline-macos/releases/latest/download/rayline-windows-x64.zip.sha256).
[Verify the checksum](../docs/RELEASE_CHECKLIST.md#verify-the-packages),
extract the **entire** ZIP into a private folder and open `Rayline.exe`.
The .NET 10 Desktop Runtime is included. This package has no installer or
Windows code signature. Compare the release source and checksum before use.

## Build and offline tests

Use the x64 .NET 10 SDK from the repository root. Initial restore needs
NuGet or a local feed containing the locked dependencies and runtime packs.

```powershell
dotnet restore Windows/Client --locked-mode
dotnet restore Windows/Tests --locked-mode
dotnet build Windows/Client -c Release --no-restore
pwsh -File Windows/Tests/AppIcon.ps1
dotnet run --project Windows/Tests -c Release --no-restore
```

The client build is in `Windows/Client/bin/Release/net10.0-windows/`.
Keep the executable, assemblies and runtime metadata together. The icon
check uses PowerShell 7.3+ to compare the embedded images in Rayline.exe
with AppIcon.ico at all 11 sizes without launching the client. The test
runner references only `Core`, uses the [shared parser cases](../Tests/shared_test_cases.json)
and works without launching the client or sing-box. It uses synthetic data,
temporary files and a fake proxy adapter. It does exercise Windows DPAPI.

## Setup

1. Choose **sing-box → Download from GitHub** to fetch
   [sing-box 1.14.9](https://github.com/SagerNet/sing-box/releases/tag/v1.14.9)
   and verify the archive, executable, DLL and license against pinned SHA-256
   values. Alternatively, independently verify a Windows x64 build and select
   `sing-box.exe` on a fixed disk. Keep its `libcronet.dll` beside it when
   supplied. Other versions may need different configuration options.
2. Select **Import** and paste profile links separated by whitespace, a
   Base64 subscription body or an HTTPS subscription URL. Only use sources
   you trust. Rayline confirms the subscription host before fetching.
   **Paste QR** and **QR from file** use the same import rules. Decoding
   runs locally via [ZXing.Net](https://www.nuget.org/packages/ZXing.Net/0.16.11).
   Use one code per image. PNG and JPEG files are limited to 16 MiB,
   8192 pixels per side and 12 megapixels.
3. Select a profile and choose **Connect**. Local mode listens on
   `127.0.0.1:10808` for HTTP and SOCKS5. Set that address in applications
   you want to use with Rayline, or opt into Windows proxy settings.
4. Choose **Disconnect** before changing profiles. Minimize to the tray to
   stay connected. Closing the window or choosing **Quit** ends the session.

| Action | Control |
|---|---|
| Import clipboard text or an image outside search | Ctrl+V |
| Search by name, protocol, server or source | Ctrl+F |
| Connect to the highlighted profile | Enter or double-click |
| Set a local display name | F2 |
| Remove one profile after confirmation | Delete |
| Cancel an operation | Esc |
| Show the window, connect, disconnect or quit | Tray menu |

## Import and subscriptions

Review the detected profiles before saving. For manual imports the preview
shows valid entries and counts rejected links and duplicates. You can name
a single profile or use **Connect once** without adding it to the catalog
or changing the startup profile. **Copy link** asks before exporting
credentials. The rebuilt link uses the local name and supported connection
options. Unrecognized provider fields are omitted.

Enter an optional subscription name when confirming an HTTPS source.
The source selector filters by subscription or manual profiles. It also
lists sources whose first download failed, so you can retry or remove them.
The summary shows the last successful refresh, changes, errors and the best
recorded TCP result. The selected source's host is shown without the URL path.

**Test TCP** contacts the visible servers directly after confirmation, up to
six at once. They see the source IP. The result measures TCP reachability.
**Select fastest** tests the entire selected subscription and selects its
lowest reachable result. It keeps provider order and leaves connection
control to you. **Test TCP on subscription refresh** separately opts into
probing every server in each refreshed source, including background updates.
Refresh never selects the fastest result automatically. Measurements and
timeouts persist in the encrypted catalog. Hover over a profile for its
transport, security settings and measurement time.

**Refresh source** replaces only the selected subscription. Invalid links,
empty results, redirects, partial responses and bodies over 2,000,000 bytes
abort the update. A server rename preserves a local alias when connection
settings match. Removing the last profile of a source also forgets the source.
**Refresh all** handles failures separately for each provider. Scheduled
refresh is opt-in. The app checks at startup and every 30 minutes for
sources last updated at least six hours ago. Refreshing changes saved
profiles for the next connection. The running session keeps its configuration.

## Connection settings

- **Reconnect** defaults on. If the local process exits after startup,
  Rayline waits 1, 2, 4, 8, 16 and 30 seconds between attempts. A session
  lasting at least 30 seconds resets the budget. Cancel stops the retries.
  A remote server outage alone need not cause the local process to exit.
- **Failover** is opt-in. For a subscription with multiple entries, sing-box
  uses a [URL test group](https://github.com/SagerNet/sing-box/blob/v1.14.9/docs/configuration/outbound/urltest.md)
  with a three-minute interval and 50 ms tolerance. It can select any
  member of that subscription. Manual profiles stay separate.
- **Proxy Guard** keeps the Windows proxy pointed at the local port after
  a drop, including after retries run out or are cancelled. Choose
  **Disconnect** to release it. This setting only applies when Rayline
  changed the Windows proxy. If another application changes the proxy,
  Rayline ends the session and cancels pending reconnects when it detects the change.
  It cannot block direct traffic or reserve a free port after a process exits.
- **Verify tunnel** sends an HTTPS HEAD request through the local SOCKS5
  proxy. Automatic verification runs after connecting or reconnecting.
  **Profile TCP** tests the primary server directly after confirmation.
  Optional live TCP measurements contact the primary server directly
  every three seconds. Counters show probe replies and attempts. The active
  failover server may differ from the primary.
- **Start at sign-in** and **auto-connect** are separate options. Enabling
  auto-connect remembers the selection. Successful manual connections update
  it. An absent profile or a group requiring a TLS warning prevents unattended
  connection. Automatic Windows proxy changes require separate consent.
- Settings also control the UI language, theme and desktop notifications.
  **Log** filters local events by level and text. Copy uses the displayed
  text. Export includes settings flags, limited session details and only
  the events visible with both filters applied.

## Security and recovery

- Rayline verifies the executable and adjacent Cronet DLL against the saved
  selection before every launch. The recorded digest alone cannot establish
  publisher identity. Select a verified build again after updating it.
  **Clear selection** leaves files on disk.
- Profiles, subscription URLs, backend selection and recovery state use
  [current-user DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata).
  See [local data and privacy](../PRIVACY.md#windows-preview).
- Rayline sends credentials through [sing-box standard input](https://github.com/SagerNet/sing-box/blob/v1.14.9/cmd/sing-box/cmd_run.go).
  A Windows job ties the child to this session. The client checks that the
  local listener belongs to that process before changing any proxy settings.
- Windows mode changes the current user's default LAN HTTP/HTTPS proxy via
  [WinINet](https://learn.microsoft.com/en-us/windows/win32/api/wininet/ns-wininet-internet_per_conn_optionw).
  It preserves bypass rules and auto-detection. An active PAC script blocks
  this mode. A previous single proxy for all protocols is temporarily
  replaced by HTTP/HTTPS rules, so other protocols may go direct.
- Rayline saves a snapshot before changing settings. It attempts restoration
  on disconnect, unguarded backend exit and next startup after a crash.
  **Recover proxy** retries a pending restoration while disconnected. A crash can
  leave Windows pointing at a stopped proxy until the next launch. If
  recovery fails, inspect Windows proxy settings and keep `proxy-state.dat`
  for retry. The window stays available for recovery, with automatic
  connection and scheduled refresh suspended until recovery succeeds.
  Avoid using two system proxy managers at once.

## Limits

This preview has no TUN interface or system-wide kill switch. Local
processes can use the listener without authentication. Private destination
IPs route directly. Applications that ignore Windows settings and most UDP
traffic may bypass Rayline. A ready local proxy does not prove that the
remote server accepts the supplied credentials.

Live backend, Windows settings and interactive behavior require separate
validation before a stable release.
