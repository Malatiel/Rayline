using System.Text.Json.Serialization;

namespace Rayline;

internal sealed record SavedProfile(Guid Id, string Link, string? Source, string? Alias = null)
{
    public override string ToString() => nameof(SavedProfile);
}

internal sealed record Catalog
{
    public SavedProfile[] Profiles { get; init; } = [];
    public Guid? Selected { get; init; }
    public Guid? StartupProfile { get; init; }

    [JsonIgnore]
    public SavedProfile? StartupEntry => Profiles.FirstOrDefault(p => p.Id == StartupProfile);
    public Backend? Backend { get; init; }
    public IReadOnlyDictionary<string, DateTimeOffset> RefreshedAt { get; init; } = new Dictionary<string, DateTimeOffset>();

    [JsonIgnore]
    public string[] Sources => Profiles.Select(p => p.Source).OfType<string>()
        .Where(source => !string.IsNullOrWhiteSpace(source)).Distinct(StringComparer.Ordinal).ToArray();

    public string[] SourcesDue(DateTimeOffset now) => Sources.Where(source =>
        !RefreshedAt.TryGetValue(source, out var last) || last > now || now - last >= TimeSpan.FromHours(6)).ToArray();

    public Guid? Fastest(Guid selected, IReadOnlyDictionary<Guid, int?> times)
    {
        string? source = Profiles.FirstOrDefault(p => p.Id == selected)?.Source;
        if (string.IsNullOrWhiteSpace(source)) return null;
        return Profiles.Where(p => p.Source == source && times.GetValueOrDefault(p.Id) is >= 0)
            .MinBy(p => times[p.Id])?.Id;
    }

    // Parse the entire response before replacing a subscription. A provider
    // cannot remove profiles from another source that happens to use the same link.
    public Catalog Import(string text, string? source = null, DateTimeOffset? refreshed = null)
    {
        var incoming = ProxyProfile.Import(text);
        var previous = Profiles.Where(p => p.Source == source)
            .ToDictionary(p => ProxyProfile.Parse(p.Link).Connection);
        var result = Profiles.ToList();
        int position = result.Count;
        if (source != null && previous.Count > 0)
        {
            position = result.FindIndex(p => p.Source == source);
            result.RemoveAll(p => p.Source == source);
        }
        var additions = new List<SavedProfile>();
        foreach (var profile in incoming.DistinctBy(p => p.Connection))
        {
            if (previous.TryGetValue(profile.Connection, out var saved))
            {
                if (source != null) additions.Add(saved with { Link = profile.Link });
            }
            else additions.Add(new SavedProfile(Guid.NewGuid(), profile.Link, source));
        }
        result.InsertRange(position, additions);
        var next = Replace(result.ToArray());
        if (string.IsNullOrWhiteSpace(source) || refreshed == null) return next;
        return next with
        {
            RefreshedAt = new Dictionary<string, DateTimeOffset>(RefreshedAt) { [source] = refreshed.Value }
        };
    }

    public Catalog Rename(Guid id, string name) => this with
    {
        Profiles = Profiles.Select(p => p.Id == id ? p with { Alias = name.Trim() } : p).ToArray()
    };

    public Catalog Remove(Guid id, bool entireSource)
    {
        string? group = entireSource ? Profiles.Single(p => p.Id == id).Source : null;
        var next = Replace(Profiles.Where(p => group == null ? p.Id != id : p.Source != group).ToArray());
        var remaining = next.Sources.ToHashSet(StringComparer.Ordinal);
        return next with
        {
            RefreshedAt = RefreshedAt.Where(pair => remaining.Contains(pair.Key)).ToDictionary()
        };
    }

    private Catalog Replace(SavedProfile[] profiles) => this with
    {
        Profiles = profiles,
        Selected = profiles.Any(p => p.Id == Selected) ? Selected : profiles.FirstOrDefault()?.Id
    };
}
