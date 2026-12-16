# Rayline for Windows

Source preview for Windows 10/11 x64. The client uses Windows Forms, the
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
and a separately verified copy of [sing-box](https://github.com/SagerNet/sing-box/releases).
The macOS release archives do not include a Windows build.

## Build and offline tests

Use the x64 .NET 10 SDK from the repository root.

```powershell
dotnet build Windows/Client -c Release
dotnet run --project Windows/Tests -c Release
```

The client build is in `Windows/Client/bin/Release/net10.0-windows/`.
Keep the executable, assemblies and runtime metadata together. The test
runner references only `Core`, uses the [shared parser cases](../Tests/shared_test_cases.json)
and works without launching the client or sing-box. It uses synthetic data,
temporary files and a fake proxy adapter. It does exercise Windows DPAPI.

## Setup

1. Verify the source and published checksum of a Windows x64 sing-box archive
   before extracting it. Select the local `sing-box.exe` from a fixed disk.
   The generated configuration targets the sing-box 1.11.4 schema used by
   macOS. Compatibility with other releases may vary.
2. Select **Import** and paste profile links separated by whitespace, a
   Base64 subscription body or an HTTPS subscription URL. Only use sources
   you trust. Rayline confirms the subscription host before fetching.
3. Select a profile and choose **Connect**. Local mode listens on
   `127.0.0.1:10808` for HTTP and SOCKS5. Set that address in applications
   you want to use with Rayline, or opt into Windows proxy settings.
4. Choose **Disconnect** before changing profiles. Minimize to the tray to
   stay connected. Closing the window or choosing **Quit** ends the session.

| Action | Control |
|---|---|
| Import clipboard text outside the search field | Ctrl+V |
| Search by name, protocol, server or source | Ctrl+F |
| Connect to the highlighted profile | Enter or double-click |
| Set a local display name | F2 |
| Remove one profile after confirmation | Delete |
| Cancel an operation | Esc |
| Show the window, connect, disconnect or quit | Tray menu |

**Test TCP** contacts the visible servers directly after confirmation, up to
six at once. They see the source IP. The result measures TCP reachability.
The fastest result is shown without automatically switching profiles.
The list keeps provider order. No external speed-test service is involved.

**Refresh source** replaces only the selected subscription. Invalid links,
empty results, redirects, partial responses and bodies over 2,000,000 bytes
abort the update. A server rename preserves a local alias when connection
settings match. Copying a link exports the original credentials and provider
label. Removing the last profile of a source also forgets the source.

## Security and recovery

- The first selection records a SHA-256 digest. It detects later file changes
  and cannot establish the publisher's identity. Select a verified binary
  again after updating it. No automatic download, PATH lookup or shell is used.
- Profiles, subscription URLs, backend selection and recovery state use
  [current-user DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata).
  See [local data and privacy](../PRIVACY.md#windows-preview).
- Rayline sends credentials through [sing-box standard input](https://github.com/SagerNet/sing-box/blob/v1.11.4/cmd/sing-box/cmd_run.go).
  A Windows job ties the child to this session. The client checks that the
  local listener belongs to that process before changing any proxy settings.
- Windows mode changes the current user's default LAN HTTP/HTTPS proxy via
  [WinINet](https://learn.microsoft.com/en-us/windows/win32/api/wininet/ns-wininet-internet_per_conn_optionw).
  It preserves bypass rules and auto-detection. An active PAC script blocks
  this mode. A previous single proxy for all protocols is temporarily
  replaced by HTTP/HTTPS rules, so other protocols may go direct.
- Rayline saves a snapshot before changing settings. It attempts restoration
  on disconnect, backend exit and next startup after a crash. A crash can
  leave Windows pointing at a stopped proxy until the next launch. If
  recovery fails, inspect Windows proxy settings and keep `proxy-state.dat`
  for retry. Avoid using two system proxy managers at once.

## Limits

This preview has no TUN interface, kill switch, automatic reconnection,
scheduled refresh, failover, QR import or tunnel verification. Local
processes can use the listener without authentication. Private destination
IPs route directly. Applications that ignore Windows settings and most UDP
traffic may bypass Rayline. A ready local proxy does not prove that the
remote server accepts the supplied credentials.

The interface follows the Windows UI language (Russian or English fallback).
The preview still needs live backend, Windows settings and interactive
validation before distribution.
