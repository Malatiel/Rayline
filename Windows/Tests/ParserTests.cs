using System.Text;
using System.Text.Json;
using static Rayline.Program;

namespace Rayline;

internal static class ParserTests
{
    public static void Run()
    {
        SharedCases();
        ExportLinks();
        BulkImport();
        InvalidInputs();
        GeneratedConfig();
    }

    private static void SharedCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "shared_test_cases.json");
        using var cases = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var test in cases.RootElement.GetProperty("parse_tests").EnumerateArray())
        {
            string name = test.GetProperty("name").GetString()!;
            string link = test.GetProperty("uri").GetString()!;
            var expected = test.GetProperty("expect");
            if (!expected.GetProperty("valid").GetBoolean())
            {
                Reject(() => ProxyProfile.Parse(link), name);
                continue;
            }

            var p = ProxyProfile.Parse(link);
            Require(p.Link == link, name);
            var copy = ProxyProfile.Parse(p.ToLink());
            Require(copy.Name == p.Name && copy.Connection == p.Connection, name + "/export");
            var actual = JsonSerializer.SerializeToElement(new
            {
                valid = true,
                protocol = p.Protocol,
                server = p.Server,
                port = p.Port,
                uuid = p.Credential,
                name = p.Name,
                method = p.Method,
                security = p.Security,
                network = p.Network,
                sni = p.Sni,
                host = p.Host,
                path = p.Path,
                pbk = p.PublicKey,
                short_id = p.ShortId,
                fp = p.Fingerprint,
                allow_insecure = p.AllowInsecure
            });
            foreach (var field in expected.EnumerateObject())
                Require(JsonElement.DeepEquals(field.Value, actual.GetProperty(field.Name)), name + "/" + field.Name);
        }
    }

    private static void ExportLinks()
    {
        const string alias = "Сервер #1 ?=&% /+";
        const string vmess = """{"id":"sample","add":"example.org","port":443,"tls":"tls","net":"h2","host":"cdn.example.org","path":"/a?b=c","sni":"example.org","fp":"chrome","extra":"private"}""";
        foreach (var link in new[]
        {
            "vmess://" + Base64(vmess) + "#Original",
            "ss://" + Base64("aes-256-gcm:a:b@c+/=[2]@[2001:db8::1]:8388") + "#Original",
            "trojan://p%40ss%3A%23+%2520@[2001:db8::1]:443?type=ws&path=%2Fa%3Fb%3D%26" +
                "&host=example.org&allowInsecure=true&extra=private&sid=private&pbk=private&flow=private#Original",
            "vless://u%40id@example.org:443?security=reality&pbk=sample&sid=00&flow=&fp=chrome&sni=cdn.example.org#Original",
            "vless://id@example.org:443?security=tls&type=grpc&serviceName=a%2Fb%3Dc%26d&extra=private#Original"
        })
        {
            var profile = ProxyProfile.Parse(link);
            string exported = profile.ToLink(alias);
            var copy = ProxyProfile.Parse(exported);
            Require(copy.Name == alias && copy.Connection == profile.Connection, "renamed link round trip");
            Require(profile.Name == "Original" && profile.Link == link, "export leaves original profile intact");
            string payload = profile.Protocol == "vmess"
                ? Encoding.UTF8.GetString(Convert.FromBase64String(exported["vmess://".Length..]))
                : exported;
            Require(!payload.Contains("private") && !payload.Contains("Original"), "only export connection fields");
            if (profile.Network == "grpc") Require(exported.Contains("serviceName="), "export gRPC service");
            Reject(() => profile.ToLink("sample\nalias"), "control in alias");
        }
        var ss = ProxyProfile.Parse("ss://aes-128-gcm%3Aa%3Ab%40c%40example.org%3A8388");
        Require(ss.Credential == "a:b@c" && ProxyProfile.Parse(ss.ToLink()).Connection == ss.Connection,
            "percent-encoded legacy Shadowsocks to SIP002");
    }

    private static void BulkImport()
    {
        string first = "ss://" + Base64("aes-256-gcm:a:b@c@[2001:db8::1]:8388");
        string second = "TROJAN://sample%40pass@example.org:443?security=TLS#Two";
        string text = $"{first}\r\n{second}\n{first}";
        foreach (var body in new[] { text, Base64(text).Insert(10, "\r\n") })
        {
            var profiles = ProxyProfile.Import(body);
            Require(profiles.Count == 2 && profiles[0].Credential == "a:b@c", "legacy SS and duplicates");
            Require(profiles[1].Name == "Two" && profiles[1].Security == "tls", "provider order");
            Require(!profiles[1].ToString().Contains("sample"), "secret in display string");
        }
        Reject(() => ProxyProfile.Import(text + "\ntrojan://@example.org:443"), "no partial replacements");
        const string prefix = "trojan://a+bc@example.org:443#";
        string boundary = prefix + new string('ы', (ProxyProfile.MaxInputBytes - prefix.Length) / 2);
        Require(ProxyProfile.Import(boundary).Single().Credential == "a+bc", "UTF-8 size limit and literal plus");
        Reject(() => ProxyProfile.Import(boundary + "a"), "UTF-8 import size");
        Reject(() => ProxyProfile.Import(" "), "empty input");
    }

    private static void InvalidInputs()
    {
        foreach (var input in new[]
        {
            "trojan://sample%@example.org:443", "trojan://sample%FF@example.org:443",
            "ss://sample@example.org:443", "vless://@example.org:443",
            "vless://sample@example.org:0", "vless://sample@example.org:65536",
            "vless://sample@[::1:443", "vless://sample@example.org:443?security=reality",
            "vless://sample@example.org:443?security=malformed",
            "vless://sample@example.org:443?security=",
            "vless://sample@example.org:443?encryption=unsupported",
            "vless://sample@example.org:443?security=tls&Security=none",
            "trojan://sample@one.example:443@two.example:443",
            "ss://" + Base64("aes-128-gcm:sample@example.org:443\0"),
            "ss://aes-128-gcm%3Asample%40example.org%3A443%00",
            "ss://aes-128-gcm%3Asample%40example.org%3A443?plugin=unsupported",
            "trojan://sample@example.org:443?type=unknown",
            "vmess://" + Base64("""{"id":"sample","add":"example.org","port":true}"""),
            "vmess://" + Base64("""{"id":"sample","add":"example.org","port":"443\u0000"}"""),
            "vmess://" + Base64("""{"id":"sample","add":"example.org","port":443,"tls":true}"""),
            "vmess://" + Base64("""{"id":"sample","add":"example.org","port":443,"tls":"tls","tls":""}""")
        })
            Reject(() => ProxyProfile.Parse(input), "invalid link");
    }

    private static void GeneratedConfig()
    {
        var p = ProxyProfile.Parse("trojan://a%22b@example.org:65535?type=ws&path=%2Fx&host=cdn.example.org#Quiet");
        Reject(() => SingBoxConfig.Build(p, 0), "invalid local port");
        byte[] bytes = SingBoxConfig.Build(p, 10808);
        Require(bytes[0] == '{' && !Encoding.UTF8.GetString(bytes).Contains("Quiet"), "no BOM or profile label");
        var root = JsonSerializer.Deserialize<JsonElement>(bytes);
        var inbound = root.GetProperty("inbounds")[0];
        Require(inbound.GetProperty("listen").GetString() == "127.0.0.1" &&
              inbound.GetProperty("listen_port").GetInt32() == 10808 &&
              inbound.GetProperty("type").GetString() == "mixed", "local mixed proxy");
        var route = root.GetProperty("route");
        var rule = route.GetProperty("rules")[0];
        Require(route.GetProperty("final").GetString() == "proxy" && rule.GetProperty("ip_is_private").GetBoolean()
              && rule.GetProperty("outbound").GetString() == "direct", "private routing");
        var proxy = root.GetProperty("outbounds")[0];
        Require(proxy.GetProperty("password").GetString() == "a\"b" &&
              proxy.GetProperty("tls").GetProperty("enabled").GetBoolean(), "Trojan TLS and escaping");
        var ws = proxy.GetProperty("transport");
        Require(ws.GetProperty("path").GetString() == "/x" &&
              ws.GetProperty("headers").GetProperty("Host").GetString() == "cdn.example.org", "WS headers");

        JsonElement Outbound(string link) => JsonSerializer.Deserialize<JsonElement>(
            SingBoxConfig.Build(ProxyProfile.Parse(link), 10808)).GetProperty("outbounds")[0];
        var tls = Outbound("vless://id@example.org:443?security=reality&pbk=sample").GetProperty("tls");
        Require(tls.GetProperty("utls").GetProperty("enabled").GetBoolean() &&
              tls.GetProperty("reality").GetProperty("public_key").GetString() == "sample", "Reality requires uTLS");
        var grpc = Outbound("vless://id@example.org:443?type=grpc&serviceName=a%2Fb&path=ignored");
        Require(grpc.GetProperty("transport").GetProperty("service_name").GetString() == "a/b", "gRPC service");
        var fallback = Outbound("vless://id@example.org:443?type=grpc&serviceName=&path=svc");
        Require(fallback.GetProperty("transport").GetProperty("service_name").GetString() == "svc", "gRPC fallback");
        var http = Outbound("vless://id@example.org:443?type=h2&path=&host=cdn.example.org").GetProperty("transport");
        Require(http.GetProperty("type").GetString() == "http" && http.GetProperty("path").GetString() == "/" &&
              http.GetProperty("host")[0].GetString() == "cdn.example.org", "HTTP/2 host and default path");
        var vmess = Outbound("vmess://" + Base64("""{"id":"sample","add":"example.org","port":443,"tls":"tls"}"""));
        Require(vmess.GetProperty("security").GetString() == "auto" &&
              vmess.GetProperty("tls").GetProperty("enabled").GetBoolean(), "VMess security");
        var ss = Outbound("ss://aes-128-gcm:sample%40pass@example.org:8388");
        Require(ss.GetProperty("method").GetString() == "aes-128-gcm" &&
              ss.GetProperty("password").GetString() == "sample@pass", "SS SIP002");
    }

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static void Reject(Action action, string scenario)
    {
        try { action(); }
        catch (FormatException error)
        {
            Require(!error.Message.Contains("sample") && error.InnerException == null, "secret in parse error");
            return;
        }
        throw new InvalidOperationException("Accepted " + scenario);
    }
}
