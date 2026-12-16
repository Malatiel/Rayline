using static Rayline.Program;

namespace Rayline;

internal static class SystemProxyTests
{
    private const int Port = 10808;
    private const string Local = "http=127.0.0.1:10808;https=127.0.0.1:10808";

    public static async Task Run()
    {
        var empty = new Fake();
        Require(!empty.Client().Restore(), "Nothing was recovered without a snapshot.");
        Reject<ArgumentOutOfRangeException>(() => empty.Client().Enable(0));
        Reject<ArgumentOutOfRangeException>(() => empty.Client().Enable(65536));
        Require(empty.Reads == 0 && empty.Writes == 0, "Empty recovery and invalid ports must not access WinINet.");

        var pac = new Fake { Current = new(5, "") };
        Reject<InvalidOperationException>(() => pac.Client().Enable(Port));
        Require(pac.Snapshot == null && pac.Writes == 0, "PAC must not be overridden.");

        var diskError = new Fake { OnSave = () => throw new IOException() };
        Reject<IOException>(() => diskError.Client().Enable(Port));
        Require(diskError.Writes == 0, "Recovery data must be saved before enabling.");

        var raced = new Fake();
        raced.OnSave = () => raced.Current = new(3, "new.example:80");
        Reject<InvalidOperationException>(() => raced.Client().Enable(Port));
        Require(raced.Writes == 0 && raced.Snapshot == null, "Respect changes while saving the snapshot.");

        var restart = new Fake();
        var initial = restart.Current;
        restart.Client().Enable(Port);
        Require(restart.Current == new LanProxy(11, Local), "Preserve auto-detect without activating dormant rules.");
        Reject<InvalidOperationException>(() => restart.Client().Enable(Port + 1));
        Require(restart.Client().Restore(), "Report recovery of a saved snapshot.");
        Require(restart.Current == initial && restart.Snapshot == null, "A new instance must recover the original settings.");

        var single = new Fake { Current = new(3, "old.example:80") };
        single.Client().Enable(Port);
        Require(single.Current.Server == Local, "A previous all-protocol proxy must not be a fallback.");
        single.Client().Restore();
        Require(single.Current == new LanProxy(3, "old.example:80"), "Restore the original all-protocol address.");

        single.Client().Enable(Port);
        single.Current = new(3, "http=127.0.0.1:10808;https=changed.example:443");
        single.Client().Restore();
        Require(single.Current == new LanProxy(3, "https=changed.example:443;http=old.example:80"),
            "Restore the unchanged protocol while keeping the manual override.");

        var manual = new Fake { Current = new(3, "http=old.example:80;socks=other.example:1080") };
        manual.Client().Enable(Port);
        Require(manual.Current.Server == Local + ";socks=other.example:1080", "Preserve other active protocols.");
        manual.Current = new(1, "new.example:8080");
        Require(manual.Client().Restore(), "A superseded snapshot is still processed.");
        Require(manual.Writes == 1 && manual.Snapshot == null, "Never overwrite a manual server replacement.");

        var edit = new Fake();
        edit.Client().Enable(Port);
        edit.Current = new(3, "http=127.0.0.1:10808;https=new.example:8443");
        edit.Client().Restore();
        Require(edit.Current == new LanProxy(3, "https=new.example:8443"), "Keep edits and remove the remaining local rule.");

        var flags = new Fake();
        flags.Client().Enable(Port);
        flags.Current = flags.Current with { Flags = 3 };
        flags.Client().Restore();
        Require(flags.Current == (initial with { Flags = 1 }), "Restore only the proxy bit Rayline enabled.");

        var historical = new Fake();
        historical.Client().Enable(Port);
        historical.Current = initial with { Flags = 11 };
        historical.Client().Restore();
        Require(historical.Current.Flags == 11, "A later decision to enable a previous proxy must be respected.");

        var notification = new Fake();
        notification.OnRefresh = () =>
        {
            notification.OnRefresh = null;
            throw new IOException();
        };
        Reject<IOException>(() => notification.Client().Enable(Port));
        Require(notification.Current == initial && notification.Snapshot == null, "Roll back a notification failure.");

        foreach (bool serverOnly in new[] { true, false })
        {
            var partial = new Fake();
            partial.OnWrite = next =>
            {
                partial.OnWrite = null;
                partial.Current = serverOnly ? initial with { Server = next.Server } : initial with { Flags = next.Flags };
                throw new IOException();
            };
            Reject<IOException>(() => partial.Client().Enable(Port));
            Require(partial.Current == initial && partial.Snapshot == null, "Roll back a partial native write.");
        }

        var retry = new Fake();
        retry.Client().Enable(Port);
        retry.OnWrite = next =>
        {
            retry.Current = retry.Current with { Server = next.Server };
            throw new IOException();
        };
        Reject<IOException>(() => retry.Client().Restore());
        Require(retry.Snapshot != null, "Failed restoration must retain the snapshot.");
        retry.OnWrite = null;
        retry.Client().Restore();
        Require(retry.Current == initial && retry.Snapshot == null, "Recovery must be retryable.");

        CheckExitRecovery();

        var local = new Fake { Snapshot = new(initial, Port, true) };
        var child = new FakeProcess();
        using (await ProxySession.Start(child, local.Client(), false, default))
            Require(!child.Disposed, "Local backend should remain active.");
        Require(child.Disposed && local.Reads == 0 && local.Snapshot != null, "Local mode cannot claim a snapshot.");
        var stopped = new FakeProcess { HasExited = true };
        var exited = new Fake();
        try
        {
            using var unexpected = await ProxySession.Start(stopped, exited.Client(), true, default);
            throw new InvalidOperationException("Exited backend accepted.");
        }
        catch (IOException) { }
        Require(stopped.Disposed && exited.Snapshot == null && exited.Current == initial, "Startup rollback.");
        using var cancel = new CancellationTokenSource();
        var pending = new Fake { OnWrite = _ => cancel.Cancel() };
        var starting = new FakeProcess();
        try
        {
            using var unexpected = await ProxySession.Start(starting, pending.Client(), true, cancel.Token);
            throw new InvalidOperationException("Cancellation lost.");
        }
        catch (OperationCanceledException) { }
        Require(starting.Disposed && pending.Snapshot == null && pending.Current == initial, "Cancellation rollback.");
    }

    private static void CheckExitRecovery()
    {
        var foreign = new ProxySnapshot(new(3, "other.example:80"), Port, true);
        var replaced = new Fake();
        var proxy = replaced.Client();
        proxy.Enable(Port);
        replaced.Snapshot = foreign;
        Require(!proxy.RestoreOnExit() && replaced.Snapshot == foreign && replaced.Writes == 1,
            "The application exit handler cannot apply a replacement snapshot.");

        var pending = new Fake();
        var owner = pending.Client();
        var original = pending.Current;
        owner.Enable(Port);
        pending.OnWrite = _ => throw new IOException();
        Reject<IOException>(() => owner.Restore());
        pending.OnWrite = null;
        Require(owner.RestoreOnExit() && pending.Snapshot == null && pending.Current == original,
            "Exit can retry a failed restore of this session.");
        pending.Snapshot = new(original, Port, true);
        Require(!owner.RestoreOnExit() && pending.Snapshot != null,
            "A completed restore releases the exit handler's claim.");
        Require(!pending.Client().RestoreOnExit() && pending.Snapshot != null,
            "A local-only session must not claim any snapshot at exit.");
    }

    private sealed class FakeProcess : IProxyProcess
    {
        public bool Disposed { get; private set; }
        public bool HasExited { get; init; }
        public Task Launch(CancellationToken cancellation) => Task.CompletedTask;
        public void Dispose() => Disposed = true;
    }

    private sealed class Fake
    {
        public LanProxy Current = new(9, "socks=dormant.example:1080");
        public ProxySnapshot? Snapshot;
        public int Reads, Writes;
        public Action? OnSave, OnRefresh;
        public Action<LanProxy>? OnWrite;

        public SystemProxy Client() => new(
            () => { Reads++; return Current; },
            next =>
            {
                Require(Snapshot != null, "WinINet write without a snapshot.");
                Writes++;
                OnWrite?.Invoke(next);
                Current = next;
            },
            () => OnRefresh?.Invoke(),
            () => Snapshot,
            snapshot => { OnSave?.Invoke(); Snapshot = snapshot; },
            () => Snapshot = null);
    }
}
