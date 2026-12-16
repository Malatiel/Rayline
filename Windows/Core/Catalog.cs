using System.Text.Json.Serialization;

namespace Rayline;

internal sealed record SavedProfile(Guid Id, string Link, string? Source, string? Alias = null,
                                    int? LatencyMs = null, DateTimeOffset? MeasuredAt = null)
{
    public override string ToString() => nameof(SavedProfile);
}

internal sealed record ProfileChanges(int Added, int Duplicates, int Updated, int Removed);
internal enum RefreshFailure { Network, Timeout, InvalidResponse, InvalidProfiles }
internal sealed record SourceHistory(string? Name = null, ProfileChanges? Changes = null,
                                     DateTimeOffset? FailedAt = null, RefreshFailure? Failure = null)
{
    public override string ToString() => nameof(SourceHistory);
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
    public IReadOnlyDictionary<string, SourceHistory> History { get; init; } = new Dictionary<string, SourceHistory>();

    [JsonIgnore]
    public string[] Sources => Profiles.Select(p => p.Source).OfType<string>()
        .Where(source => !string.IsNullOrWhiteSpace(source)).Union(History.Keys, StringComparer.Ordinal).ToArray();

    public string SourceName(string url) => History.GetValueOrDefault(url)?.Name ?? Subscription.Address(url).IdnHost;

    private Catalog SetHistory(string url, SourceHistory value) => this with
    {
        History = new Dictionary<string, SourceHistory>(History) { [url] = value }
    };

    public Catalog AddSource(string url, string? name)
    {
        string key = Subscription.Address(url).AbsoluteUri;
        if (Sources.Contains(key)) throw new InvalidOperationException("Duplicate source.");
        return SetHistory(key, new SourceHistory(string.IsNullOrWhiteSpace(name) ? null : name.Trim()));
    }

    public Catalog RefreshFailed(string url, DateTimeOffset now, Exception error)
    {
        if (!Sources.Contains(url)) return this;
        var history = History.GetValueOrDefault(url) ?? new();
        var failure = error switch
        {
            OperationCanceledException => RefreshFailure.Timeout,
            FormatException => RefreshFailure.InvalidProfiles,
            InvalidDataException or System.Text.DecoderFallbackException => RefreshFailure.InvalidResponse,
            _ => RefreshFailure.Network
        };
        return SetHistory(url, history with { FailedAt = now, Failure = failure });
    }

    public Catalog WithMeasurements(IReadOnlyDictionary<Guid, int?> times, DateTimeOffset now) => this with
    {
        Profiles = Profiles.Select(p => times.TryGetValue(p.Id, out int? ms)
            ? p with { LatencyMs = ms, MeasuredAt = now } : p).ToArray()
    };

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
        var incoming = ProxyProfile.Import(text, out int count);
        var next = Merge(incoming, count, source, out var changes);
        if (string.IsNullOrWhiteSpace(source) || refreshed == null) return next;
        var history = History.GetValueOrDefault(source) ?? new();
        return next.SetHistory(source, history with { Changes = changes, FailedAt = null, Failure = null }) with
        {
            RefreshedAt = new Dictionary<string, DateTimeOffset>(RefreshedAt) { [source] = refreshed.Value }
        };
    }

    internal Catalog Merge(IReadOnlyList<ProxyProfile> incoming, int count, string? source, out ProfileChanges changes)
    {
        var previous = new Dictionary<ProxyProfile, SavedProfile>();
        foreach (var p in Profiles.Where(p => p.Source == source))
            previous.TryAdd(ProxyProfile.Parse(p.Link).Connection, p);
        var result = Profiles.ToList();
        int position = result.Count;
        if (source != null && previous.Count > 0)
        {
            position = result.FindIndex(p => p.Source == source);
            result.RemoveAll(p => p.Source == source);
        }
        var additions = new List<SavedProfile>();
        int added = 0, updated = 0;
        foreach (var profile in incoming.DistinctBy(p => p.Connection))
        {
            if (previous.Remove(profile.Connection, out var saved))
            {
                if (source == null) continue;
                if (saved.Link != profile.Link) updated++;
                additions.Add(saved with { Link = profile.Link });
            }
            else
            {
                added++;
                additions.Add(new SavedProfile(Guid.NewGuid(), profile.Link, source));
            }
        }
        result.InsertRange(position, additions);
        changes = new(added, count - additions.Count, updated, source == null ? 0 : previous.Count);
        return Replace(result.ToArray());
    }

    public Catalog Rename(Guid id, string name) => this with
    {
        Profiles = Profiles.Select(p => p.Id == id ? p with { Alias = name.Trim() } : p).ToArray()
    };

    public Catalog Remove(Guid id, bool entireSource)
    {
        string? group = Profiles.Single(p => p.Id == id).Source;
        if (group != null && (entireSource || !Profiles.Any(p => p.Source == group && p.Id != id)))
            return RemoveSource(group);
        return Replace(Profiles.Where(p => p.Id != id).ToArray());
    }

    public Catalog RemoveSource(string url) => Replace(Profiles.Where(p => p.Source != url).ToArray()) with
    {
        RefreshedAt = RefreshedAt.Where(pair => pair.Key != url).ToDictionary(),
        History = History.Where(pair => pair.Key != url).ToDictionary()
    };

    private Catalog Replace(SavedProfile[] profiles) => this with
    {
        Profiles = profiles,
        Selected = profiles.Any(p => p.Id == Selected) ? Selected : profiles.FirstOrDefault()?.Id
    };
}
