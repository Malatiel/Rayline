using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Rayline;

internal sealed record ProxyProfile
{
    public const int MaxInputBytes = 2_000_000;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private ProxyProfile() { }

    public string Link { get; private init; } = "";
    public string Name { get; private init; } = "";
    public string Protocol { get; private init; } = "";
    public string Server { get; private init; } = "";
    public int Port { get; private init; }
    public string Credential { get; private init; } = "";
    public string Method { get; private init; } = "";
    public string Security { get; private init; } = "none";
    public string Network { get; private init; } = "tcp";
    public string Sni { get; private init; } = "";
    public string Host { get; private init; } = "";
    public string Path { get; private init; } = "/";
    public string Fingerprint { get; private init; } = "";
    public string PublicKey { get; private init; } = "";
    public string ShortId { get; private init; } = "";
    public string Flow { get; private init; } = "";
    public bool AllowInsecure { get; private init; }

    public override string ToString() => nameof(ProxyProfile);
    public string Endpoint => Server.Contains(':') ? $"[{Server}]:{Port}" : $"{Server}:{Port}";

    // Record equality then compares only the parsed connection settings,
    // including VMess fields normally hidden inside the Base64 payload.
    public ProxyProfile Connection => this with { Link = "", Name = "" };

    // A broken subscription must never replace a saved set with a partial result.
    public static IReadOnlyList<ProxyProfile> Import(string text) => Import(text, out _);

    internal static string Expand(string text)
    {
        CheckSize(text);
        return text.Contains("://", StringComparison.Ordinal) ? text : DecodeBase64(text);
    }

    internal static IReadOnlyList<ProxyProfile> Import(string text, out int count)
    {
        string[] links = Expand(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (links.Length == 0) throw Invalid();
        count = links.Length;
        return links.Distinct(StringComparer.Ordinal).Select(Parse).ToArray();
    }

    public static ProxyProfile Parse(string link)
    {
        CheckSize(link);
        link = link.Trim();
        if (link.Any(char.IsWhiteSpace) || link.Any(char.IsControl)) throw Invalid();
        int separator = link.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0) throw Invalid();
        string scheme = link[..separator].ToLowerInvariant();
        string[] parts = link[(separator + 3)..].Split('#', 2);
        string name = parts.Length == 2 ? Decode(parts[1]) : "";
        var profile = scheme switch
        {
            "vmess" => ParseVMess(parts[0]),
            "vless" or "trojan" or "ss" => ParseAuthority(scheme, parts[0]),
            _ => throw Invalid()
        };
        if (string.IsNullOrWhiteSpace(profile.Credential) ||
            Uri.CheckHostName(profile.Server) == UriHostNameType.Unknown ||
            profile.Network is not ("tcp" or "ws" or "grpc" or "h2") ||
            profile.Security is not ("none" or "tls" or "reality") ||
            profile.Security == "reality" && (scheme != "vless" || string.IsNullOrWhiteSpace(profile.PublicKey)))
            throw Invalid();
        if (string.IsNullOrWhiteSpace(name)) name = profile.Name;
        return profile with { Link = link, Name = string.IsNullOrWhiteSpace(name) ? profile.Server : name };
    }

    // Keep the original link for storage. Only known settings and the current
    // display name belong in a shared link, never extra provider parameters.
    public string ToLink(string? alias = null)
    {
        string name = string.IsNullOrWhiteSpace(alias) ? Name : alias;
        if (name.Any(char.IsControl)) throw Invalid();
        string result;
        if (Protocol == "vmess")
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                v = "2",
                ps = name,
                add = Server,
                port = Port.ToString(CultureInfo.InvariantCulture),
                id = Credential,
                aid = "0",
                net = Network,
                type = "none",
                host = Host,
                path = Path,
                tls = Security == "none" ? "" : Security,
                sni = Sni,
                fp = Fingerprint
            });
            result = "vmess://" + Convert.ToBase64String(payload);
        }
        else
        {
            string host = Server.Contains(':') ? $"[{Server}]" : Server;
            string endpoint = host + ":" + Port.ToString(CultureInfo.InvariantCulture);
            if (Protocol == "shadowsocks")
            {
                string user = Convert.ToBase64String(Utf8.GetBytes($"{Method}:{Credential}"))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                result = $"ss://{user}@{endpoint}";
            }
            else
            {
                result = $"{Protocol}://{Uri.EscapeDataString(Credential)}@{endpoint}?{Query()}";
            }
            result += "#" + Uri.EscapeDataString(name);
        }
        CheckSize(result);
        return result;
    }

    private string Query()
    {
        var fields = new List<string> { "security=" + Security, "type=" + Network };
        void Add(string key, string value)
        {
            if (value != "") fields.Add(key + "=" + Uri.EscapeDataString(value));
        }
        Add("sni", Sni);
        Add("host", Host);
        if (Path != "/") Add(Network == "grpc" ? "serviceName" : "path", Path);
        Add("fp", Fingerprint);
        if (AllowInsecure) fields.Add("allowInsecure=1");
        if (Protocol == "vless")
        {
            fields.Add("encryption=none");
            Add("pbk", PublicKey);
            Add("sid", ShortId);
            // An explicitly empty flow disables the TCP Reality default.
            if (Flow != "" || Security == "reality" && Network == "tcp")
                fields.Add("flow=" + Uri.EscapeDataString(Flow));
        }
        return string.Join('&', fields);
    }

    private static ProxyProfile ParseAuthority(string scheme, string body)
    {
        string[] parts = body.Split('?', 2);
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (parts.Length == 2)
        {
            foreach (string pair in parts[1].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] item = pair.Split('=', 2);
                if (!query.TryAdd(Decode(item[0]), item.Length == 2 ? Decode(item[1]) : "")) throw Invalid();
            }
        }

        bool legacy = scheme == "ss" && !parts[0].Contains('@');
        string authority = legacy ? Decode(parts[0]) : parts[0];
        if (legacy && !authority.Contains('@')) authority = DecodeBase64(authority);
        int at = authority.LastIndexOf('@');
        int colon = authority.LastIndexOf(':');
        if (at <= 0 || colon <= at + 1 || authority.Any(char.IsControl) ||
            !legacy && authority.IndexOf('@') != at) throw Invalid();
        string user = legacy ? authority[..at] : Decode(authority[..at]);
        string server = authority[(at + 1)..colon];
        if (server.Contains(':'))
        {
            if (!server.StartsWith('[') || !server.EndsWith(']')) throw Invalid();
            server = server[1..^1];
        }
        int port = ParsePort(authority[(colon + 1)..].TrimEnd('/'));
        if (scheme == "ss")
        {
            if (!user.Contains(':')) user = DecodeBase64(user);
            int split = user.IndexOf(':');
            if (split <= 0 || string.IsNullOrWhiteSpace(user[..split]) || query.ContainsKey("plugin"))
                throw Invalid();
            return new ProxyProfile
            {
                Protocol = "shadowsocks",
                Server = server,
                Port = port,
                Method = user[..split],
                Credential = user[(split + 1)..]
            };
        }

        string Value(string key, string fallback = "") => query.GetValueOrDefault(key, fallback);
        string network = Value("type", "tcp").ToLowerInvariant();
        string security = Value("security", scheme == "trojan" ? "tls" : "none").ToLowerInvariant();
        if (Value("encryption", "none") != "none") throw Invalid();
        string path = network == "grpc" ? Value("serviceName") : "";
        if (path == "") path = Value("path");
        string defaultFlow = security == "reality" && network == "tcp" ? "xtls-rprx-vision" : "";
        return new ProxyProfile
        {
            Protocol = scheme,
            Server = server,
            Port = port,
            Credential = user,
            Security = security,
            Network = network,
            Sni = Value("sni"),
            Host = Value("host"),
            Path = path == "" ? "/" : path,
            Fingerprint = Value("fp"),
            PublicKey = scheme == "vless" ? Value("pbk") : "",
            ShortId = scheme == "vless" ? Value("sid") : "",
            Flow = scheme == "vless" ? Value("flow", defaultFlow) : "",
            AllowInsecure = Value("allowInsecure").ToLowerInvariant() is "true" or "1"
        };
    }

    private static ProxyProfile ParseVMess(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(DecodeBase64(body));
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw Invalid();
            var fields = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in json.RootElement.EnumerateObject())
                if (!fields.TryAdd(field.Name, field.Value)) throw Invalid();
            string Value(string key, string fallback = "")
            {
                if (!fields.TryGetValue(key, out var item)) return fallback;
                if (item.ValueKind != JsonValueKind.String) throw Invalid();
                string text = item.GetString()!;
                if (text.Any(char.IsControl)) throw Invalid();
                return text.Length == 0 ? fallback : text;
            }
            if (!fields.TryGetValue("port", out var port)) throw Invalid();
            return new ProxyProfile
            {
                Protocol = "vmess",
                Server = Value("add"),
                Port = ParsePort(port.ToString()),
                Credential = Value("id"),
                Name = Value("ps"),
                Network = Value("net", "tcp").ToLowerInvariant(),
                Security = Value("tls", "none").ToLowerInvariant(),
                Fingerprint = Value("fp"),
                Sni = Value("sni"),
                Host = Value("host"),
                Path = Value("path", "/")
            };
        }
        catch (JsonException) { throw Invalid(); }
        catch (InvalidOperationException) { throw Invalid(); }
    }

    private static int ParsePort(string text) =>
        text.All(char.IsAsciiDigit) &&
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= 1 and <= 65535
            ? port : throw Invalid();

    private static void CheckSize(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text) > MaxInputBytes) throw Invalid();
    }

    private static string DecodeBase64(string text)
    {
        string compact = string.Concat(text.Where(c => !char.IsWhiteSpace(c))).Replace('-', '+').Replace('_', '/');
        try { return Utf8.GetString(Convert.FromBase64String(compact.PadRight((compact.Length + 3) / 4 * 4, '='))); }
        catch (FormatException) { throw Invalid(); }
        catch (DecoderFallbackException) { throw Invalid(); }
    }

    // Decode percent escapes as strict UTF-8. A literal '+' is part of the credential.
    private static string Decode(string text)
    {
        if (!text.Contains('%')) return text;
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int count = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            if (b == '%')
            {
                if (i + 2 >= bytes.Length || !byte.TryParse(bytes.AsSpan(i + 1, 2),
                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out b)) throw Invalid();
                i += 2;
            }
            bytes[count++] = b;
        }
        try
        {
            string decoded = Utf8.GetString(bytes, 0, count);
            return decoded.Any(char.IsControl) ? throw Invalid() : decoded;
        }
        catch (DecoderFallbackException) { throw Invalid(); }
    }

    private static FormatException Invalid() => new("Invalid or unsupported proxy link.");
}
