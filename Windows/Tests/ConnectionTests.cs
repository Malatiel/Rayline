using static Rayline.Program;

namespace Rayline;

internal static class ConnectionTests
{
    public static async Task Run()
    {
        await RetryBudget();
        await GuardLifetime();
        await Cancellation();
        await CancelDuringLaunch();
        await DisposeDuringLaunch();
        await RecoveryFailure();
        await ExternalChanges();
        await GuardChanges();
        await BorrowedProxy();
        await LocalOnly();
    }

    private static async Task RetryBudget()
    {
        var host = new Host();
        using var connection = host.Create(guard: false);
        await connection.Start(default);
        Require(!connection.HasExited && !connection.GuardActive, "Session is running.");
        host.Child.HasExited = true;
        host.RemainingFailures = 2;
        var delays = new List<int>();
        void Retry(int attempt, TimeSpan delay)
        {
            Require(attempt == delays.Count + 1, "Attempts are one-based.");
            Require(host.Child.Disposed && host.Snapshot == null && host.Current == Host.Original,
                "Restore the system proxy and stop the process before waiting.");
            delays.Add((int)delay.TotalSeconds);
        }

        Require(await connection.Reconnect(Retry, default), "Transient launch failure must be retryable.");
        Require(host.Launches == 4 && host.Snapshot != null, "A new child owns the re-applied proxy.");
        host.Now += TimeSpan.FromSeconds(29);
        host.Child.HasExited = true;
        host.RemainingFailures = 10;
        Require(!await connection.Reconnect(Retry, default), "Short connections must not reset the budget.");
        Require(delays.SequenceEqual([1, 2, 4, 8, 16, 30]) && host.Launches == 7, "Capped retry delays.");
        Require(!connection.HasExited && !connection.GuardActive, "No recurring exit event after exhaustion.");
    }

    private static async Task GuardLifetime()
    {
        var host = new Host();
        var connection = host.Create(guard: true);
        await connection.Start(default);
        var originalSnapshot = host.Snapshot;
        var delays = new List<int>();
        void Retry(int attempt, TimeSpan delay)
        {
            Require(connection.GuardActive && !connection.HasExited, "Guard owns the proxy between processes.");
            Require(host.Snapshot == originalSnapshot && host.Writes == 1, "Never snapshot the loopback proxy.");
            delays.Add((int)delay.TotalSeconds);
        }

        host.Child.HasExited = true;
        host.RemainingFailures = 1;
        Require(connection.HasExited && await connection.Reconnect(Retry, default), "Reconnect under guard.");
        Require(!connection.GuardActive && !host.Child.Disposed, "A working process leaves guard mode.");
        host.Now += TimeSpan.FromSeconds(30);
        host.Child.HasExited = true;
        host.RemainingFailures = 6;
        Require(!await connection.Reconnect(Retry, default), "Stop after six failed attempts.");
        Require(delays.SequenceEqual([1, 2, 1, 2, 4, 8, 16, 30]), "Reset retries exactly at 30 seconds.");
        Require(connection.GuardActive && host.Snapshot != null, "Guard survives exhaustion.");
        connection.Dispose();
        connection.Dispose();
        Require(host.Writes == 2 && host.Current == Host.Original && host.Snapshot == null &&
                !connection.GuardActive, "Manual disconnect restores the original once.");

        var disabled = new Host();
        using (var guarded = disabled.Create(guard: true, automatic: false))
        {
            await guarded.Start(default);
            disabled.Child.HasExited = true;
            Require(!await guarded.Reconnect(NoRetry, default) && guarded.GuardActive,
                "Guard is independent of automatic retries.");
        }
        Require(disabled.Current == Host.Original, "Release guard even without a retry.");
    }

    private static async Task Cancellation()
    {
        var host = new Host();
        using var cancel = new CancellationTokenSource();
        using (var connection = host.Create(guard: true))
        {
            await connection.Start(default);
            host.Child.HasExited = true;
            try
            {
                await connection.Reconnect((_, _) => cancel.Cancel(), cancel.Token);
                throw new InvalidOperationException("Cancelled reconnect must not restart.");
            }
            catch (OperationCanceledException) { }
            Require(host.Launches == 1 && connection.GuardActive, "Cancellation wins over a pending retry.");
        }
        Require(host.Snapshot == null && host.Current == Host.Original, "Cancelled guard releases on dispose.");
    }

    private static async Task RecoveryFailure()
    {
        var host = new Host();
        using var connection = host.Create(guard: false);
        await connection.Start(default);
        host.Child.HasExited = true;
        host.FailWrite = true;
        try
        {
            await connection.Reconnect(NoRetry, default);
            throw new InvalidOperationException("Hidden recovery failure.");
        }
        catch (IOException) { }
        Require(host.Child.Disposed && host.Snapshot != null, "Failed restoration remains recoverable.");
        host.FailWrite = false;
        connection.Dispose();
        Require(host.Snapshot == null && host.Current == Host.Original, "Manual retry after a recovery failure.");
    }

    private static async Task CancelDuringLaunch()
    {
        var host = new Host();
        using var cancel = new CancellationTokenSource();
        using var connection = host.Create(guard: true);
        await connection.Start(default);
        host.Child.HasExited = true;
        host.OnLaunch = cancel.Cancel;
        try
        {
            await connection.Reconnect((_, _) => { }, cancel.Token);
            throw new InvalidOperationException("A cancelled backend was accepted.");
        }
        catch (OperationCanceledException) { }
        Require(host.Launches == 2 && host.Child.Disposed && connection.GuardActive && host.Writes == 1,
                "A cancelled replacement must leave the guard intact until manual disconnect.");
    }

    private static async Task LocalOnly()
    {
        var host = new Host { Snapshot = new(Host.Original, ProxySession.Port, true), FailRead = true };
        using (var connection = host.Create(guard: true, system: false))
        {
            await connection.Start(default);
            Require(connection.CheckSystemProxy(), "Local sessions never query the system proxy.");
            host.Child.HasExited = true;
            Require(await connection.Reconnect((_, _) => Require(!connection.GuardActive, "Local guard"), default),
                "Local sessions can reconnect.");
        }
        Require(host.Snapshot != null && host.Writes == 0 && host.Child.Disposed,
                "A local session cannot own another proxy snapshot.");
    }

    private static async Task ExternalChanges()
    {
        var other = new LanProxy(3, "new.example:80");
        var starting = new Host();
        starting.OnLaunch = () => starting.Current = other;
        using (var connection = starting.Create(guard: false))
        {
            bool rejected = false;
            try { await connection.Start(default); }
            catch (InvalidOperationException) when (connection.ProxyChanged) { rejected = true; }
            Require(rejected && starting.Child.Disposed && starting.Writes == 0,
                    "Respect changes while launching the initial process.");
        }

        foreach (bool guard in new[] { false, true })
        {
            var live = new Host();
            using (var connection = live.Create(guard))
            {
                await connection.Start(default);
                Require(connection.CheckSystemProxy(), "The active system proxy matches.");
                live.Current = other;
                live.Child.HasExited = true;
                Require(!await connection.Reconnect(NoRetry, default) && connection.ProxyChanged,
                        "A manual replacement before process exit must stop retries.");
            }
            Require(live.Current == other && live.Writes == 1 && live.Snapshot == null,
                    "Disconnect must leave a replacement server intact.");

            foreach (bool duringLaunch in new[] { false, true })
            {
                var host = new Host();
                using (var connection = host.Create(guard))
                {
                    await connection.Start(default);
                    host.Child.HasExited = true;
                    void Edit() => host.Current = other;
                    if (duringLaunch) host.OnLaunch = Edit;
                    bool restarted = await connection.Reconnect((_, _) =>
                    {
                        if (!duringLaunch) Edit();
                    }, default);
                    Require(!restarted && connection.ProxyChanged && !connection.GuardActive,
                            "A manual proxy change takes precedence over guard and reconnect.");
                    Require(host.Launches == (duringLaunch ? 2 : 1) && host.Child.Disposed,
                            "Stop retries immediately and dispose any pending process.");
                }
                Require(host.Current == other && host.Snapshot == null && host.Writes == (guard ? 1 : 2),
                        "Never claim the replacement server as the next original proxy.");
            }
        }
    }

    private static async Task GuardChanges()
    {
        var host = new Host();
        using var connection = host.Create(guard: true, automatic: false);
        await connection.Start(default);
        host.Child.HasExited = true;
        Require(!await connection.Reconnect(NoRetry, default) && connection.GuardActive, "Paused guard.");
        host.FailRead = true;
        Reject<IOException>(() => connection.CheckSystemProxy());
        Require(!connection.GuardActive && !connection.ProxyChanged, "An unreadable proxy is unverified.");
        host.FailRead = false;
        Require(connection.CheckSystemProxy() && connection.GuardActive, "The guard can be verified again.");
        var active = host.Current;
        host.Current = active with { Flags = 1 };
        Require(!connection.CheckSystemProxy() && !connection.GuardActive && connection.ProxyChanged,
                "Manually disabling the proxy must end guard status.");
        host.Current = active;
        Require(!connection.CheckSystemProxy(), "Once lost, guard requires an explicit new session.");
    }

    private static async Task BorrowedProxy()
    {
        var host = new Host { Current = new(3, "http=127.0.0.1:10808;https=127.0.0.1:10808") };
        using (var connection = host.Create(guard: true, automatic: false))
        {
            await connection.Start(default);
            host.Child.HasExited = true;
            Require(!await connection.Reconnect(NoRetry, default) && !connection.GuardActive,
                    "Matching pre-existing proxy settings do not belong to the guard.");
        }
        Require(host.Writes == 0 && host.Snapshot == null, "Do not replace pre-existing loopback settings.");

        var replaced = new Host();
        var foreign = new ProxySnapshot(new(3, "other.example:80"), ProxySession.Port, true);
        using (var connection = replaced.Create(guard: false))
        {
            await connection.Start(default);
            replaced.Snapshot = foreign;
            replaced.Child.HasExited = true;
            Require(!await connection.Reconnect(NoRetry, default) && connection.ProxyChanged,
                    "Do not reconnect after losing the recovery snapshot.");
        }
        Require(replaced.Snapshot == foreign && replaced.Writes == 1, "Keep unrelated recovery data.");

        var guarded = new Host();
        using (var connection = guarded.Create(guard: true, automatic: false))
        {
            await connection.Start(default);
            guarded.Child.HasExited = true;
            Require(!await connection.Reconnect(NoRetry, default) && connection.GuardActive, "Hold the guard");
            guarded.Snapshot = foreign;
            Require(!connection.CheckSystemProxy() && !connection.GuardActive && connection.ProxyChanged,
                    "A guard cannot claim to own another recovery snapshot");
        }
        Require(guarded.Snapshot == foreign && guarded.Writes == 1, "Do not touch another session's backup");
    }

    private static async Task DisposeDuringLaunch()
    {
        var host = new Host();
        using var connection = host.Create(guard: true);
        host.OnLaunch = connection.Dispose;
        try
        {
            await connection.Start(default);
            throw new InvalidOperationException("Disposed connection accepted.");
        }
        catch (ObjectDisposedException) { }
        Require(host.Child.Disposed && host.Writes == 0, "A late startup cannot claim the system proxy.");
    }

    private static void NoRetry(int attempt, TimeSpan delay) => throw new InvalidOperationException("Unexpected retry.");

    private sealed class Host
    {
        public static readonly LanProxy Original = new(3, "original.example:8080");
        public LanProxy Current = Original;
        public ProxySnapshot? Snapshot;
        public FakeProcess Child = new(false);
        public TimeSpan Now;
        public int Launches, RemainingFailures, Writes;
        public bool FailRead, FailWrite;
        public Action? OnLaunch;

        public Connection Create(bool guard, bool automatic = true, bool system = true)
        {
            var proxy = new SystemProxy(() => FailRead ? throw new IOException() : Current, value =>
            {
                if (FailWrite) throw new IOException();
                Writes++;
                Current = value;
            }, () => { }, () => Snapshot, value => Snapshot = value, () => Snapshot = null);
            return new Connection(() =>
            {
                Launches++;
                Child = new FakeProcess(RemainingFailures > 0, OnLaunch);
                if (RemainingFailures > 0) RemainingFailures--;
                return Child;
            }, proxy, system, automatic, guard)
            {
                Now = () => Now,
                Delay = (delay, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    Now += delay;
                    return Task.CompletedTask;
                }
            };
        }
    }

    private sealed class FakeProcess(bool fail, Action? onLaunch = null) : IProxyProcess
    {
        public bool HasExited { get; set; }
        public bool Disposed { get; private set; }
        public Task Launch(CancellationToken cancellation)
        {
            onLaunch?.Invoke();
            return fail ? Task.FromException(new IOException("Synthetic startup failure.")) : Task.CompletedTask;
        }
        public void Dispose() => Disposed = true;
    }
}
