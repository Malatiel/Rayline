using System.Net;
using System.Text.Json;
using static Rayline.Program;

namespace Rayline;

internal static class FailoverTests
{
    public static async Task Run()
    {
        const string first = "trojan://demo@one.example:443";
        const string second = "vless://sample@two.example:443?security=tls";
        const string source = "https://provider.example/source-a";
        var catalog = new Catalog().Import(first + "\n" + second)
            .Import(first + "\n" + second, source)
            .Import(first, "https://provider.example/source-b");
        var selected = catalog.Profiles[3];
        Require(SingBoxConfig.Group(catalog, catalog.Profiles[0], true).Single().Link == first,
                "Manual profiles never form a failover group");
        var single = SingBoxConfig.Group(catalog, selected, false);
        Require(single.Single().Link == second, "Disabled failover");
        Require(SingBoxConfig.Build(single, 1234).SequenceEqual(SingBoxConfig.Build(single[0], 1234)),
                "Single profile configuration");
        Reject<FormatException>(() => SingBoxConfig.Build(Array.Empty<ProxyProfile>(), 1234));

        var members = SingBoxConfig.Group(catalog, selected, true);
        Require(!SingBoxConfig.RequiresConfirmation(members), "Safe group can start unattended");
        var unsafeGroup = catalog.Import(second + "\ntrojan://demo@other.example:80?security=none", source);
        Require(SingBoxConfig.RequiresConfirmation(SingBoxConfig.Group(unsafeGroup, selected, true)),
                "Any insecure fallback blocks unattended connection");
        Require(!SingBoxConfig.RequiresConfirmation(SingBoxConfig.Group(unsafeGroup, selected, false)),
                "Disabled fallback does not affect the selected profile");
        Require(members.Select(p => p.Link).SequenceEqual([second, first]), "Selection first, same source only");
        using var document = JsonDocument.Parse(SingBoxConfig.Build(members, 1234));
        var root = document.RootElement;
        var outbounds = root.GetProperty("outbounds").EnumerateArray()
            .ToDictionary(item => item.GetProperty("tag").GetString()!);
        var group = outbounds["proxy"];
        Require(outbounds.Count == 4 && group.GetProperty("type").GetString() == "urltest"
                && group.GetProperty("url").GetString() == "https://www.gstatic.com/generate_204"
                && group.GetProperty("interval").GetString() == "3m"
                && group.GetProperty("tolerance").GetInt32() == 50, "Failover settings");
        Require(group.GetProperty("outbounds").EnumerateArray().Select(v => v.GetString())
                .SequenceEqual(["proxy-0", "proxy-1"]), "Member tags");
        Require(outbounds["proxy-0"].GetProperty("server").GetString() == "two.example"
                && outbounds["proxy-1"].GetProperty("server").GetString() == "one.example", "Member endpoints");
        var route = root.GetProperty("route");
        var rule = route.GetProperty("rules")[0];
        Require(route.GetProperty("final").GetString() == "proxy" && rule.GetProperty("ip_is_private").GetBoolean()
                && rule.GetProperty("outbound").GetString() == "direct"
                && outbounds["direct"].GetProperty("type").GetString() == "direct", "Failover routing");
        await TestProbe();
    }

    private static async Task TestProbe()
    {
        using var handler = TunnelProbe.Handler(1234);
        var target = new Uri("https://example.com/");
        Require(handler.UseProxy && handler.Proxy is { } proxy && !proxy.IsBypassed(target)
                && proxy.GetProxy(target) == new Uri("socks5://127.0.0.1:1234")
                && handler.ConnectCallback != null && !handler.AllowAutoRedirect && !handler.UseCookies
                && handler.SslOptions.RemoteCertificateValidationCallback == null, "Tunnel-only transport");
        Require(await TunnelProbe.Measure(new Reply(HttpStatusCode.OK), default) is >= 0, "Valid tunnel response");
        Require(await TunnelProbe.Measure(new Reply(HttpStatusCode.Redirect), default) == null, "Redirect");
        Require(await TunnelProbe.Measure(new Reply(null), default) == null, "Proxy failure");
        try
        {
            await TunnelProbe.Measure(new Reply(HttpStatusCode.OK), new CancellationToken(true));
            throw new InvalidOperationException("Ignored tunnel check cancellation");
        }
        catch (OperationCanceledException) { }
    }

    private sealed class Reply(HttpStatusCode? status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Require(request.Method == HttpMethod.Head && request.RequestUri == new Uri("https://example.com/")
                    && request.Content == null && token.CanBeCanceled, "Bounded HTTPS HEAD");
            if (status == null) throw new HttpRequestException();
            return Task.FromResult(new HttpResponseMessage(status.Value));
        }
    }
}
