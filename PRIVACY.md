# Privacy

Rayline runs locally on macOS and Windows. It does not include analytics,
telemetry, crash reporting, advertising SDKs, or a remote account system.

## Windows preview

The Windows app uses `%LOCALAPPDATA%\Rayline`. Current-user DPAPI protects
`profiles.dat` (links, names, subscription URLs, refresh times, counts and
failure categories, TCP results, profile IDs, backend paths and hashes),
`settings.dat` (preferences) and
`proxy-state.dat` (temporary recovery state). A separate
`session.lock` prevents two instances from editing the same state. Applications
running as the same user may still decrypt the files. Configuration is sent to
sing-box over a pipe. The client discards backend output.

Clipboard access and QR image import require user action. QR decoding is
local. **Connect once** keeps the draft out of the saved profile catalog.
Only confirmed subscription URLs are fetched. Confirmation stores the URL
even if the first request fails. Enabling scheduled
updates permits later requests to saved sources in the background. Direct
TCP tests expose the source IP to the tested servers, including automatic
measurements when enabled. Testing every server after refresh is a separate
opt-in. Optional tunnel verification sends a HEAD request
to `https://example.com/` through the local SOCKS5 proxy. Failover permits
sing-box to request `https://www.gstatic.com/generate_204` through each
server in the selected subscription. It can select any of those servers.

The optional backend download contacts GitHub and its release asset host.
Each download uses a fresh subdirectory in the data directory. Clearing
the selection leaves the files in place. Enabling launch at sign-in puts
the executable path in the current user's Windows Run key. Disable this
option before moving or removing the application. Notifications use
fixed messages. The Windows event log holds up to 300 timestamped events
in memory. A diagnostic export writes the version, settings, session flags,
protocol, transport, security mode and visible events to a new text file
you choose. It excludes search text, profile names, endpoints and raw errors.

The local proxy is unauthenticated and reachable by other processes on the
machine. Disconnect and quit before removing the data directory. Keep the
recovery file until the Windows proxy settings have been restored.

## macOS data stored locally

Rayline may store the following data on your Mac:

- proxy profiles in `~/.rayline/profiles.json`;
- subscription sources in `~/.rayline/subscriptions.json`;
- generated sing-box configuration in `~/.rayline/singbox.json` while connected;
- sing-box logs in `~/.rayline/singbox.log`;
- previous SOCKS proxy settings in `~/.rayline/proxy-state.json` while Rayline is
  connected or recovering after an interrupted session;
- downloaded sing-box binary in `~/.rayline/sing-box`;
- app preferences in macOS UserDefaults, such as theme, language, auto-connect,
  selected profile id, and custom sing-box path.

Profiles, subscription URLs, and generated config files may contain proxy
credentials or account tokens. These files are intended to be written with
owner-only permissions.

## macOS network access

Rayline connects to:

- the proxy server configured by the user;
- HTTP(S) subscriptions on manual refresh and by default when due, plus TCP
  checks of servers returned by the provider;
- the connection-check and optional failover destinations described in
  [outgoing requests](docs/KNOWN_LIMITATIONS.md#outgoing-requests-you-should-know-about);
- GitHub releases when downloading the pinned sing-box archive;
- local macOS system tools used to read and update SOCKS proxy settings.

Rayline does not intentionally send proxy profiles, credentials, logs, or app
preferences to the project maintainer.

## macOS logs

Logs may include server names, ports, sing-box messages, and operational errors.
Do not share logs publicly without reviewing and redacting sensitive details.

## macOS diagnostics export

The app can export a local diagnostics text file from the log screen. The export
redacts proxy URLs, UUIDs, common secret query parameters, email addresses, and
local filesystem paths before writing the file with owner-only permissions.

## Clipboard

Rayline can copy proxy links or logs only after an explicit user action. Copied
content may contain credentials.

## Removing macOS data

Quit Rayline, disconnect first if needed, then remove local app data:

```bash
rm -rf ~/.rayline
```

You may also remove Rayline-related preferences from macOS UserDefaults if desired.
