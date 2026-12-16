namespace Rayline;

internal sealed class Connection(Func<IProxyProcess> create, SystemProxy proxy,
                                 bool useSystemProxy, bool autoReconnect, bool guard) : IDisposable
{
    private const int MaxAttempts = 6;
    private static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(30);
    internal Func<TimeSpan> Now { get; init; } = () => TimeSpan.FromMilliseconds(Environment.TickCount64);
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    private readonly ProxySession session = new(proxy, useSystemProxy);
    private TimeSpan connectedAt;
    private int attempts;
    private bool started, disposed;

    public bool HasExited => session.HasExited;
    public bool GuardActive => guard && session.GuardActive;
    public bool ProxyChanged => session.ProxyChanged;
    public bool CheckSystemProxy() => session.CheckSystemProxy();

    public async Task Start(CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (started) throw new InvalidOperationException("Connection already started.");
        cancellation.ThrowIfCancellationRequested();
        started = true;
        await session.Launch(create(), cancellation, retry: false);
        connectedAt = Now();
    }

    public async Task<bool> Reconnect(Action<int, TimeSpan> onRetry, CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!session.HasExited) throw new InvalidOperationException("No exited session.");
        if (Now() - connectedAt >= StableAfter) attempts = 0;
        bool unchanged = CheckSystemProxy();
        session.Stop(keepProxy: guard && unchanged);
        if (!autoReconnect || ProxyChanged) return false;

        while (CheckSystemProxy() && attempts < MaxAttempts)
        {
            cancellation.ThrowIfCancellationRequested();
            var delay = TimeSpan.FromSeconds(Math.Min(1 << attempts, 30));
            onRetry(++attempts, delay);
            await Delay(delay, cancellation);
            cancellation.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!CheckSystemProxy()) return false;
            if (!await session.Launch(create(), cancellation, retry: true)) continue;
            connectedAt = Now();
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        disposed = true;
        session.Dispose();
    }
}
