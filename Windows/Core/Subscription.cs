using System.Net;
using System.Text;

namespace Rayline;

internal static class Subscription
{
    public static Uri Address(string value)
    {
        // URI normalization can fold another pasted profile into the HTTP request path.
        if (value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\')
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Host.Length == 0)
            throw new FormatException();
        return uri;
    }

    public static async Task<string> Fetch(Uri source, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All
        });
        using var response = await client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        Validate(response);
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        return await Read(stream, ProxyProfile.MaxInputBytes, timeout.Token);
    }

    internal static void Validate(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException();
        var headers = response.Content.Headers;
        if (headers.Contains("Content-Range") || headers.ContentLength > ProxyProfile.MaxInputBytes)
            throw new InvalidDataException();
    }

    internal static async Task<string> Read(Stream stream, int limit, CancellationToken cancellation)
    {
        byte[] buffer = new byte[limit + 1];
        int size = 0;
        while (size <= limit)
        {
            int count = await stream.ReadAsync(buffer.AsMemory(size), cancellation);
            if (count == 0) return new UTF8Encoding(false, true).GetString(buffer, 0, size);
            size += count;
        }
        throw new InvalidDataException();
    }
}
