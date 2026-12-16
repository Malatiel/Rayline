using System.Text;

namespace Rayline;

internal enum LogEvent
{
    Started, SettingsSaved, ProfilesImported, ProfileDeleted, SubscriptionAdded, SubscriptionDeleted,
    SubscriptionRefreshed, BackendSelected, Connecting, Connected, Disconnected, ConnectionFailed,
    ConnectionLost, Reconnecting, ProxyEnabled, ProxyRestored, ProxyRecoveryFailed, GuardActive,
    TunnelVerified, TunnelFailed, LatencyChecked, RefreshFailed, OperationFailed, Canceled
}

internal enum LogLevel { Info, Warning, Error }

internal readonly record struct LogEntry(DateTimeOffset Time, LogEvent Event)
{
    public LogLevel Level => Event switch
    {
        LogEvent.ConnectionLost or LogEvent.Reconnecting or LogEvent.GuardActive => LogLevel.Warning,
        LogEvent.ConnectionFailed or LogEvent.ProxyRecoveryFailed or LogEvent.TunnelFailed
            or LogEvent.RefreshFailed or LogEvent.OperationFailed => LogLevel.Error,
        _ => LogLevel.Info
    };
}

// Do not retain a profile, its endpoint, or any free-form field in a diagnostic snapshot.
internal sealed class DiagnosticContext(bool backendSelected, bool connected, bool guardActive, ProxyProfile? primary,
                                        bool systemMode = false)
{
    public bool BackendSelected { get; } = backendSelected;
    public bool Connected { get; } = connected;
    public bool GuardActive { get; } = guardActive;
    public bool SystemMode { get; } = systemMode;
    public string? Protocol { get; } = primary?.Protocol is "vless" or "vmess" or "shadowsocks" or "trojan"
        ? primary.Protocol : null;
    public string? Security { get; } = primary?.Security is "none" or "tls" or "reality" ? primary.Security : null;
    public string? Transport { get; } = primary?.Network is "tcp" or "ws" or "grpc" or "h2" ? primary.Network : null;
}

// Only known events enter the log. No profile text, exceptions or subprocess output.
internal sealed class EventLog(Func<DateTimeOffset>? now = null)
{
    public const int Capacity = 300;
    private readonly Queue<LogEntry> events = new(Capacity);
    private readonly Lock gate = new();
    private long revision;

    public long Revision { get { lock (gate) return revision; } }
    public int Count { get { lock (gate) return events.Count; } }

    public void Add(LogEvent value)
    {
        if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
        var entry = new LogEntry(now?.Invoke() ?? DateTimeOffset.UtcNow, value);
        lock (gate)
        {
            if (events.Count == Capacity) events.Dequeue();
            events.Enqueue(entry);
            revision++;
        }
    }

    public LogEntry[] Entries(LogLevel? level = null)
    {
        lock (gate) return events.Where(e => level == null || e.Level == level).ToArray();
    }

    public LogEntry[] Entries(LogLevel? level, string search, Func<LogEntry, string> display)
    {
        var entries = Entries(level);
        string query = search.Trim();
        return query.Length == 0 ? entries
            : entries.Where(e => display(e).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public void Clear()
    {
        lock (gate)
        {
            events.Clear();
            revision++;
        }
    }

    public string Diagnostics(Preferences settings, LogLevel? level = null) =>
        Diagnostics(settings, Entries(level));

    public string Diagnostics(Preferences settings, IReadOnlyList<LogEntry> visible, DiagnosticContext? context = null)
    {
        var generated = now?.Invoke() ?? DateTimeOffset.UtcNow;
        var text = new StringBuilder()
            .AppendLine($"Rayline Windows {typeof(EventLog).Assembly.GetName().Version}")
            .AppendLine($"GeneratedUtc={generated.UtcDateTime:O}");
        if (context != null)
        {
            text.AppendLine($"BackendSelected={context.BackendSelected} Connected={context.Connected} GuardActive={context.GuardActive} SystemMode={context.SystemMode}");
            if (context.Protocol != null)
                text.AppendLine($"PrimaryProtocol={context.Protocol} Security={context.Security} Transport={context.Transport}");
        }
        text.AppendLine($"AutoConnect={settings.AutoConnect} StartupProxy={settings.UseSystemProxy}")
            .AppendLine($"AutoReconnect={settings.AutoReconnect} Failover={settings.Failover} ProxyGuard={settings.ProxyGuard}")
            .AppendLine($"AutoRefresh={settings.AutoRefresh} VerifyTunnel={settings.VerifyTunnel} AutoLatency={settings.AutoLatency}")
            .AppendLine($"ProbeOnRefresh={settings.ProbeOnRefresh}")
            .AppendLine()
            .AppendLine($"Events={visible.Count}");
        foreach (var e in visible) text.AppendLine($"{e.Time.UtcDateTime:O}  {e.Level}  {e.Event}");
        return text.ToString();
    }
}
