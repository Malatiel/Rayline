namespace Rayline;

internal sealed record LanProxy(uint Flags, string Server)
{
    public override string ToString() => nameof(LanProxy);
}

internal sealed record ProxySnapshot(LanProxy Original, int Port, bool Applied);

internal sealed class SystemProxy(
    Func<LanProxy> read, Action<LanProxy> write, Action refresh,
    Func<ProxySnapshot?> load, Action<ProxySnapshot> save, Action discard)
{
    private const string FileName = "proxy-state.dat";
    private const uint Manual = 2, Pac = 4;
    private readonly Lock gate = new();
    private ProxySnapshot? pending;

    public SystemProxy(ProtectedStore store) : this(
        WinInet.Read, WinInet.Write, WinInet.Refresh,
        () => store.Read<ProxySnapshot>(FileName),
        snapshot => store.Write(FileName, snapshot),
        () => store.Delete(FileName))
    { }

    internal LanProxy Read()
    {
        lock (gate) return read();
    }

    internal bool Matches(ProxySnapshot held)
    {
        lock (gate)
        {
            if (held.Applied && load() != held) return false;
            return read() == (held.Applied ? Target(held) : held.Original);
        }
    }

    public bool Enable(int port) => TryEnable(port, null)?.Applied
        ?? throw new InvalidOperationException("Proxy settings changed during activation.");

    // A null result means the user changed settings while the backend was starting.
    // An unchanged, pre-existing local proxy does not give us ownership.
    internal ProxySnapshot? TryEnable(int port, LanProxy? expected)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        lock (gate)
        {
            if (load() != null) throw new InvalidOperationException("Previous proxy settings still need recovery.");
            var original = read();
            if (expected != null && original != expected) return null;
            if ((original.Flags & Pac) != 0)
                throw new InvalidOperationException("An automatic proxy script (PAC) is active.");

            var snapshot = new ProxySnapshot(original, port, Applied: false);
            var target = Target(snapshot);
            if (target == original) return snapshot;
            save(snapshot);
            pending = snapshot;
            if (read() != original)
            {
                discard();
                pending = null;
                return null;
            }

            try
            {
                Apply(target);
                // Distinguish an interrupted native write from a later manual edit.
                var applied = snapshot with { Applied = true };
                save(applied);
                return applied;
            }
            catch (Exception activation)
            {
                try { Recover(snapshot); }
                catch (Exception recovery)
                {
                    throw new AggregateException("Proxy activation and recovery failed.", activation, recovery);
                }
                throw;
            }
        }
    }

    public bool Restore() => Restore(null);

    // Startup and explicit recovery may claim a saved snapshot from a previous
    // run. Exit only retries an unfinished change made by this instance.
    public bool RestoreOnExit()
    {
        lock (gate) return pending != null && Restore(pending);
    }

    internal bool Restore(ProxySnapshot? expected)
    {
        lock (gate)
        {
            // An interrupted restore may have reset Applied before retrying.
            if (load() is not { } snapshot ||
                expected != null && (snapshot.Original != expected.Original || snapshot.Port != expected.Port))
            {
                pending = null;
                return false;
            }
            if (snapshot.Original?.Server == null || snapshot.Original.Server.Contains('\0') ||
                snapshot.Port is < 1 or > 65535 || (snapshot.Original.Flags & Pac) != 0)
                throw new InvalidDataException("Invalid proxy recovery data.");
            Recover(snapshot);
            return true;
        }
    }

    private void Apply(LanProxy value)
    {
        write(value);
        refresh();
        if (read() != value) throw new IOException("Windows did not apply the requested proxy settings.");
    }

    private void Recover(ProxySnapshot snapshot)
    {
        var current = read();
        var original = snapshot.Original;
        var target = Target(snapshot);
        LanProxy restored;
        if (current.Server == target.Server || (!snapshot.Applied && current.Server == original.Server))
        {
            // Only remove the manual flag if Rayline was responsible for enabling it.
            uint flags = (original.Flags & Manual) == 0 ? current.Flags & ~Manual : current.Flags;
            restored = new(flags, original.Server);
        }
        else
        {
            restored = current.Server == original.Server ? current : RemoveRemainingRules(current, snapshot);
        }

        if (current != restored)
        {
            // A crash after restoring just the server must not leave the manual flag enabled.
            if (snapshot.Applied && current.Flags != restored.Flags && current.Server != restored.Server)
                save(snapshot with { Applied = false });
            if (read() != current) throw new InvalidOperationException("Proxy settings changed during recovery.");
            Apply(restored);
        }
        else if (current == original) refresh(); // A prior attempt may have failed during notification.
        discard();
        pending = null;
    }

    private static LanProxy Target(ProxySnapshot snapshot)
    {
        string local = $"127.0.0.1:{snapshot.Port}";
        var entries = new List<string> { $"http={local}", $"https={local}" };
        var original = snapshot.Original;
        if ((original.Flags & Manual) != 0)
            entries.AddRange(Rules(original.Server).Where(rule =>
                rule.IndexOf('=') > 0 &&
                !rule.StartsWith("http=", StringComparison.OrdinalIgnoreCase) &&
                !rule.StartsWith("https=", StringComparison.OrdinalIgnoreCase)));
        return new(original.Flags | Manual, string.Join(';', entries));
    }

    private static LanProxy RemoveRemainingRules(LanProxy current, ProxySnapshot snapshot)
    {
        // The user may replace just one protocol while connected.
        var entries = Rules(current.Server).ToList();
        bool changed = false;
        foreach (string prefix in new[] { "http=", "https=" })
        {
            string local = $"{prefix}127.0.0.1:{snapshot.Port}";
            if (entries.RemoveAll(rule => rule.Equals(local, StringComparison.OrdinalIgnoreCase)) == 0) continue;
            changed = true;
            if ((snapshot.Original.Flags & Manual) == 0 ||
                entries.Any(rule => rule.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) continue;
            var old = Rules(snapshot.Original.Server);
            if (old.Length == 1 && !old[0].Contains('=')) entries.Add(prefix + old[0]);
            else entries.AddRange(old.Where(rule => rule.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
        }
        if (!changed) return current;
        if (entries.Count == 0 && (snapshot.Original.Flags & Manual) == 0)
            return new(current.Flags & ~Manual, snapshot.Original.Server);
        return current with { Server = string.Join(';', entries) };
    }

    private static string[] Rules(string server) =>
        server.Split([';', ' '], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
