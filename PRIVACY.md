# Privacy

Rayline runs locally on macOS and Windows. It does not include analytics,
telemetry, crash reporting, advertising SDKs, or a remote account system.

## Windows preview

The Windows app uses `%LOCALAPPDATA%\Rayline`. Current-user DPAPI protects
`profiles.dat` (links, names, subscription URLs, selected profile and backend
path/hash) and `proxy-state.dat` (temporary recovery state). A separate
`session.lock` prevents two instances from editing the same state. Applications
running as the same user may still decrypt the files. Configuration is sent to
sing-box over a pipe. The client discards backend output.

Only explicit actions read or write clipboard links, fetch HTTPS subscriptions
or probe server latency. TCP probes go directly to the displayed servers.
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

## Logs

Logs may include server names, ports, sing-box messages, and operational errors.
Do not share logs publicly without reviewing and redacting sensitive details.

## Diagnostics Export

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
