using System.Security.Cryptography;
using System.Text;

namespace Rayline;

internal static class Program
{
    private static async Task Main()
    {
        TestStore();
        TestBackend();
        Console.WriteLine("Protected storage passed.");
        ParserTests.Run();
        await ProfileTests.Run();
        Console.WriteLine("Parser, configuration and profiles passed.");
        await SystemProxyTests.Run();
        TestListener();
        Console.WriteLine("Proxy transactions and listener ownership passed.");
    }

    private static void TestListener()
    {
        // A synthetic MIB_TCPTABLE_OWNER_PID with a single listening row.
        byte[] table = new byte[28];
        table[0] = 1;
        table[4] = 2;
        table[8] = 127;
        table[11] = 1;
        table[12] = 0x2a;
        table[13] = 0x38;
        table[24] = 42;
        Require(WindowsProcess.OwnsListener(table, 42, 10808), "Local listener");
        Require(!WindowsProcess.OwnsListener(table, 43, 10808), "Unrelated process");
        Require(!WindowsProcess.OwnsListener(table, 42, 10809), "Wrong port");
        table[8] = table[11] = 0;
        Require(!WindowsProcess.OwnsListener(table, 42, 10808), "Wildcard listener");
    }

    private static void TestBackend()
    {
        string directory = Directory.CreateTempSubdirectory("rayline-").FullName;
        string path = Path.Combine(directory, "sing-box.exe");
        try
        {
            Reject<ArgumentException>(() => Backend.Select("sing-box.exe"));
            Reject<ArgumentException>(() => Backend.Select(Path.Combine(directory, "other.exe")));
            File.WriteAllText(path, "inert synthetic bytes");
            var backend = Backend.Select(path);
            using (backend.Verify())
            {
                var start = backend.StartInfo();
                Require(!start.UseShellExecute && start.RedirectStandardInput
                        && start.ArgumentList.SequenceEqual(["run", "-c", "stdin"]), "Secret-free arguments");
                Reject<IOException>(() => File.WriteAllText(path, "replacement"));
            }
            File.WriteAllText(path, "replacement");
            Reject<CryptographicException>(() => backend.Verify());
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
    }

    internal static void Require(bool condition, string rule)
    {
        if (!condition) throw new InvalidOperationException(rule);
    }

    internal static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private static void TestStore()
    {
        string directory = Directory.CreateTempSubdirectory("rayline-").FullName;
        var store = new ProtectedStore(directory);
        const string name = "test.dat";
        const string sample = "synthetic input";
        string path = Path.Combine(directory, name);
        try
        {
            Require(store.Read<string>(name) == null, "Missing state");
            Reject<ArgumentException>(() => store.Write("../other", sample));
            store.Write(name, sample);
            byte[] data = File.ReadAllBytes(path);
            Require(data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(sample)) < 0, "Plaintext on disk");
            Require(store.Read<string>(name) == sample, "DPAPI round trip");
            store.Write(name, "updated");
            Require(store.Read<string>(name) == "updated", "Atomic overwrite");
            var catalog = new Catalog().Import("trojan://demo@server.example:443", "https://provider.example/source");
            store.Write(name, catalog);
            var restored = store.Read<Catalog>(name);
            Require(restored?.Profiles.Single() == catalog.Profiles.Single() && restored.Selected == catalog.Selected,
                    "Encrypted subscription and selection round trip");
            var state = new ProxySnapshot(new LanProxy(3, "proxy.example:8080"), ProxySession.Port, true);
            store.Write(name, state);
            Require(store.Read<ProxySnapshot>(name) == state, "Encrypted system proxy snapshot round trip");
            data[^1] ^= 1;
            File.WriteAllBytes(path, data);
            Reject<CryptographicException>(() => store.Read<string>(name));
            store.Delete(name);
            Require(!File.Exists(path), "Recovery state cleared");
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
    }
}
