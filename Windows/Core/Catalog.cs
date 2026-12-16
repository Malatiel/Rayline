namespace Rayline;

internal sealed record SavedProfile(Guid Id, string Link, string? Source, string? Alias = null)
{
    public override string ToString() => nameof(SavedProfile);
}

internal sealed record Catalog
{
    public SavedProfile[] Profiles { get; init; } = [];
    public Guid? Selected { get; init; }
    public Backend? Backend { get; init; }

    // Parse the entire response before replacing a subscription. A provider
    // cannot remove profiles from another source that happens to use the same link.
    public Catalog Import(string text, string? source = null)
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
        return Replace(result.ToArray());
    }

    public Catalog Rename(Guid id, string name) => this with
    {
        Profiles = Profiles.Select(p => p.Id == id ? p with { Alias = name.Trim() } : p).ToArray()
    };

    public Catalog Remove(Guid id, bool entireSource)
    {
        string? group = entireSource ? Profiles.Single(p => p.Id == id).Source : null;
        return Replace(Profiles.Where(p => group == null ? p.Id != id : p.Source != group).ToArray());
    }

    private Catalog Replace(SavedProfile[] profiles) => this with
    {
        Profiles = profiles,
        Selected = profiles.Any(p => p.Id == Selected) ? Selected : profiles.FirstOrDefault()?.Id
    };
}
