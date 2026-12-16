using System.Diagnostics;
using System.Net.Sockets;

namespace Rayline;

internal static class Latency
{
    // Measure reachability on request only. No credentials or application
    // payload are sent, and a TCP response does not imply a working tunnel.
    public static async Task<int?> Measure(ProxyProfile profile, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var client = new TcpClient();
        var clock = Stopwatch.StartNew();
        try
        {
            await client.ConnectAsync(profile.Server, profile.Port, timeout.Token);
            return (int)clock.ElapsedMilliseconds;
        }
        catch (SocketException) { return null; }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return null; }
    }

    public static async Task<Dictionary<Guid, int?>> MeasureAll(
        SavedProfile[] entries, CancellationToken cancellation,
        Func<ProxyProfile, CancellationToken, Task<int?>> probe)
    {
        var results = new Dictionary<Guid, int?>();
        await Parallel.ForEachAsync(entries, new ParallelOptions
        {
            MaxDegreeOfParallelism = 6,
            CancellationToken = cancellation
        }, async (entry, token) =>
        {
            int? value = await probe(ProxyProfile.Parse(entry.Link), token);
            lock (results) results[entry.Id] = value;
        });
        return results;
    }
}
