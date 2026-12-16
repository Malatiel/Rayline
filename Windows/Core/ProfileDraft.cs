using System.Text.RegularExpressions;

namespace Rayline;

// Only a manual review can accept a partial set. Subscription refresh remains atomic.
internal sealed record ProfileDraft(ProxyProfile[] Profiles, int Invalid, int Duplicates)
{
    private static readonly Regex Link = new(
        """(?:^|[\s<"'])(?<link>(?:vless|vmess|ss|trojan)://[^\s<>"']*)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public override string ToString() => nameof(ProfileDraft);

    public static ProfileDraft Parse(string text)
    {
        string body = ProxyProfile.Expand(text);
        if (body.Contains("https://", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("http://", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Import subscription addresses separately.");
        var profiles = new List<ProxyProfile>();
        var seen = new HashSet<ProxyProfile>();
        int invalid = 0, duplicates = 0;
        foreach (Match match in Link.Matches(body))
        {
            try
            {
                var profile = ProxyProfile.Parse(match.Groups["link"].Value);
                if (seen.Add(profile.Connection)) profiles.Add(profile);
                else duplicates++;
            }
            catch (FormatException) { invalid++; }
        }
        if (profiles.Count == 0) throw new FormatException();
        return new(profiles.ToArray(), invalid, duplicates);
    }

    public SavedProfile Temporary(string? alias)
    {
        if (Profiles.Length != 1) throw new InvalidOperationException();
        return new(Guid.Empty, Profiles[0].Link, null, string.IsNullOrWhiteSpace(alias) ? null : alias.Trim());
    }

    public Catalog Save(Catalog catalog, string? alias, out ProfileChanges changes)
    {
        var next = catalog.Merge(Profiles, Profiles.Length + Duplicates, null, out changes);
        if (changes.Added == 0) return catalog;
        Guid selected = next.Profiles[^changes.Added].Id;
        if (Profiles.Length == 1 && !string.IsNullOrWhiteSpace(alias)) next = next.Rename(selected, alias);
        return next with { Selected = selected };
    }
}
