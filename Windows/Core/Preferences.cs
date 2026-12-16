namespace Rayline;

internal enum AppLanguage { System, Russian, English }
internal enum AppTheme { System, Light, Dark }

internal sealed record Preferences
{
    public AppLanguage Language { get; init; }
    public AppTheme Theme { get; init; }
    public bool AutoConnect { get; init; }
    public bool UseSystemProxy { get; init; }
    public bool AutoReconnect { get; init; } = true;
    public bool Failover { get; init; }
    public bool ProxyGuard { get; init; }
    public bool AutoRefresh { get; init; }
    public bool VerifyTunnel { get; init; }
    public bool AutoLatency { get; init; }
    public bool ProbeOnRefresh { get; init; }
    public bool Notifications { get; init; } = true;
}
