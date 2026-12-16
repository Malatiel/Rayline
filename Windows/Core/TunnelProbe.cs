using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Rayline;

internal static class TunnelProbe
{
    public static Task<int?> Measure(int port, CancellationToken cancellation) =>
        Measure(Handler(port), cancellation);

    internal static SocketsHttpHandler Handler(int port)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        return new SocketsHttpHandler
        {
            UseProxy = true,
            Proxy = new WebProxy($"socks5://127.0.0.1:{port}"),
            UseCookies = false,
            AllowAutoRedirect = false,
            // Even if proxy resolution is bypassed, never dial the target directly.
            ConnectCallback = async (context, token) =>
            {
                if (context.DnsEndPoint.Host != "127.0.0.1" || context.DnsEndPoint.Port != port)
                    throw new HttpRequestException("Tunnel unavailable.");
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(IPAddress.Loopback, port, token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
    }

    internal static async Task<int?> Measure(HttpMessageHandler handler, CancellationToken cancellation)
    {
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Head, "https://example.com/");
        cancellation.ThrowIfCancellationRequested();
        var clock = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            return response.IsSuccessStatusCode ? (int)clock.ElapsedMilliseconds : null;
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return null; }
    }
}
