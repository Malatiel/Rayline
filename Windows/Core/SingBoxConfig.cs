using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rayline;

internal static class SingBoxConfig
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static byte[] Build(ProxyProfile profile, int port)
    {
        if (port is < 1 or > 65535) throw new FormatException("Invalid local port.");
        var proxy = new
        {
            type = profile.Protocol,
            tag = "proxy",
            server = profile.Server,
            server_port = profile.Port,
            uuid = profile.Protocol is "vless" or "vmess" ? profile.Credential : null,
            password = profile.Protocol is "shadowsocks" or "trojan" ? profile.Credential : null,
            method = profile.Protocol == "shadowsocks" ? profile.Method : null,
            security = profile.Protocol == "vmess" ? "auto" : null,
            flow = profile.Protocol == "vless" && profile.Flow != "" ? profile.Flow : null,
            tls = Tls(profile),
            transport = Transport(profile)
        };
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            log = new { disabled = true },
            inbounds = new[] { new { type = "mixed", listen = "127.0.0.1", listen_port = port } },
            outbounds = new object[] { proxy, new { type = "direct", tag = "direct" } },
            route = new
            {
                rules = new[] { new { ip_is_private = true, outbound = "direct" } },
                final = "proxy"
            }
        }, Options);
    }

    private static object? Tls(ProxyProfile profile)
    {
        if (profile.Security == "none") return null;
        bool reality = profile.Security == "reality";
        string fingerprint = reality && profile.Fingerprint == "" ? "chrome" : profile.Fingerprint;
        return new
        {
            enabled = true,
            server_name = profile.Sni == "" ? profile.Server : profile.Sni,
            insecure = profile.AllowInsecure,
            utls = fingerprint == "" ? null : new { enabled = true, fingerprint },
            reality = reality ? new { enabled = true, public_key = profile.PublicKey, short_id = profile.ShortId } : null
        };
    }

    private static object? Transport(ProxyProfile profile) => profile.Network switch
    {
        "tcp" => null,
        "ws" => new
        {
            type = "ws",
            path = profile.Path,
            headers = profile.Host == "" ? null : new { profile.Host }
        },
        "grpc" => new { type = "grpc", service_name = profile.Path },
        "h2" => new { type = "http", path = profile.Path, host = profile.Host == "" ? null : new[] { profile.Host } },
        _ => throw new FormatException("Unsupported transport.")
    };
}
