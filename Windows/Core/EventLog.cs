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

// Only known events enter the log. No profile text, exceptions or subprocess output.
internal sealed class EventLog(Func<DateTimeOffset>? now = null)
{
    private const int Capacity = 300;
    private readonly Queue<LogEntry> events = new(Capacity);
    private readonly Lock gate = new();

    public void Add(LogEvent value)
    {
        if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
        var entry = new LogEntry(now?.Invoke() ?? DateTimeOffset.UtcNow, value);
        lock (gate)
        {
            if (events.Count == Capacity) events.Dequeue();
            events.Enqueue(entry);
        }
    }

    public LogEntry[] Entries(LogLevel? level = null)
    {
        lock (gate) return events.Where(e => level == null || e.Level == level).ToArray();
    }

    public void Clear()
    {
        lock (gate) events.Clear();
    }

    public string Diagnostics(Preferences settings, LogLevel? level = null)
    {
        var text = new StringBuilder()
            .AppendLine($"Rayline Windows {typeof(EventLog).Assembly.GetName().Version}")
            .AppendLine($"AutoConnect={settings.AutoConnect} UseSystemProxy={settings.UseSystemProxy}")
            .AppendLine($"AutoReconnect={settings.AutoReconnect} Failover={settings.Failover} ProxyGuard={settings.ProxyGuard}")
            .AppendLine($"AutoRefresh={settings.AutoRefresh} VerifyTunnel={settings.VerifyTunnel} AutoLatency={settings.AutoLatency}")
            .AppendLine();
        foreach (var e in Entries(level)) text.AppendLine($"{e.Time:O}  {e.Level}  {e.Event}");
        return text.ToString();
    }
}
