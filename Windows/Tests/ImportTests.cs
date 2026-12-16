using System.Text;
using System.Text.Json;
using static Rayline.Program;

namespace Rayline;

internal static class ImportTests
{
    private const string A = "trojan://demo@one.example:443#First";
    private const string B = "trojan://sample@two.example:443#Second";
    private const string Source = "https://provider.example/source-a";

    public static async Task Run()
    {
        var empty = new Catalog();
        var draft = ProfileDraft.Parse($"Server <{A}>");
        Require(draft.Profiles.Single().Link == A && draft.Invalid == 0, "Extract a quoted link for review");
        Require(draft.Temporary(" My profile ").Alias == "My profile" && empty.Profiles.Length == 0,
            "One-time connection does not persist a profile");
        Require(!draft.ToString().Contains("demo"), "Draft text is private");
        var manual = draft.Save(empty, "Local", out var stats);
        Require(manual.Profiles.Single().Alias == "Local" && stats.Added == 1, "Save with an alias");
        var mixed = ProfileDraft.Parse($"{A}\n{B}\n{B}\ntrojan://@no.example:80");
        Require(mixed.Invalid == 1 && mixed.Profiles.Length == 2, "Report invalid candidates separately");
        Reject<InvalidOperationException>(() => mixed.Temporary(null));
        var saved = mixed.Save(manual, null, out var changes);
        Require(saved.Profiles.Length == 2 && changes.Added == 1 && changes.Duplicates == 2,
            "Report duplicates in the input and saved catalog");
        Require(saved.Selected == saved.Profiles[1].Id, "Select first new entry");
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{A}\n{B}"));
        Require(ProfileDraft.Parse(encoded).Profiles.Length == 2, "Base64 preview");
        Reject<FormatException>(() => ProfileDraft.Parse("nothing here"));
        Reject<FormatException>(() => ProfileDraft.Parse(new string('x', ProxyProfile.MaxInputBytes + 1) + A));
        Reject<FormatException>(() => ProfileDraft.Parse(Source + "\n" + A));
        Reject<FormatException>(() => manual.Import($"{A}\ntrojan://@no.example:80", Source));
        VerifySources();
        await VerifyRefreshProbes();
    }

    private static async Task VerifyRefreshProbes()
    {
        var catalog = new Catalog().Import(A).AddSource(Source, null);
        var now = DateTimeOffset.UnixEpoch;
        var saved = await Subscription.Update(catalog, Source, A, now, default, null);
        Require(saved.Profiles.All(p => p.MeasuredAt == null), "No refresh probes without opt-in");
        var measured = await Subscription.Update(saved, Source, B, now, default, (profile, _) =>
        {
            Require(profile.Server == "two.example", "Probe only current members of the refreshed source");
            return Task.FromResult<int?>(10);
        });
        Require(measured.Selected == saved.Selected && measured.Profiles[0].MeasuredAt == null &&
                measured.Profiles[1].LatencyMs == 10, "Refresh records latency without changing the selection");
        using var cancel = new CancellationTokenSource();
        try
        {
            await Subscription.Update(measured, Source, A, now, cancel.Token, (_, _) =>
            {
                cancel.Cancel();
                return Task.FromResult<int?>(null);
            });
            throw new InvalidOperationException("Cancelled refresh committed");
        }
        catch (OperationCanceledException) { }
        Require(measured.Profiles[1].Link == B, "Cancelled measurements leave the old catalog intact");
    }

    private static void VerifySources()
    {
        var now = DateTimeOffset.UnixEpoch;
        var pending = new Catalog().AddSource(Source, " Work ");
        Require(pending.Profiles.Length == 0 && pending.SourcesDue(now).Single() == Source,
            "Remember a confirmed source before the first download");
        Require(pending.SourceName(Source) == "Work", "Custom source name");
        Reject<InvalidOperationException>(() => pending.AddSource(Source, "Other"));
        Reject<FormatException>(() => pending.AddSource("http://provider.example", null));
        var failed = pending.RefreshFailed(Source, now, new HttpRequestException("private URL"));
        Require(failed.History[Source].FailedAt == now && failed.SourcesDue(now).Length == 1,
            "Failed first refresh can be retried");
        Require(failed.History[Source].Failure == RefreshFailure.Network &&
                !JsonSerializer.Serialize(failed).Contains("private URL"), "Never retain network errors verbatim");
        Require(failed.RemoveSource(Source).Sources.Length == 0, "Forget an empty source");
        var catalog = failed.Import($"{A}\n{A}\n{B}", Source, now);
        Require(catalog.History[Source].FailedAt == null &&
                catalog.History[Source].Changes == new ProfileChanges(2, 1, 0, 0), "Successful retry and counts");
        var first = catalog.Profiles[0].Id;
        var other = catalog.Profiles[1].Id;
        catalog = catalog with { Selected = other };
        var measured = catalog.WithMeasurements(new Dictionary<Guid, int?> { [first] = 15, [other] = null }, now);
        measured = measured.WithMeasurements(new Dictionary<Guid, int?> { [first] = 12 }, now.AddMinutes(1));
        var recovered = JsonSerializer.Deserialize<Catalog>(JsonSerializer.Serialize(measured))!;
        Require(recovered.Selected == other && recovered.Profiles[1].MeasuredAt == now &&
                recovered.Profiles[1].LatencyMs == null && recovered.Profiles[0].LatencyMs == 12,
            "Persist probes, preserve selection and measurements outside the filter");
        var sync = recovered.Import(A.Replace("First", "Renamed"), Source, now.AddHours(1));
        Require(sync.History[Source].Changes == new ProfileChanges(0, 0, 1, 1) &&
                sync.Profiles.Single().LatencyMs == 12, "Provider rename and removal preserve the matching latency");
        var retry = sync.RefreshFailed(Source, now.AddHours(2), new FormatException());
        Require(retry.History[Source].Failure == RefreshFailure.InvalidProfiles &&
                sync.History[Source].Failure == null, "Display safe failure categories only until the next success");
        Require(retry.RefreshedAt[Source] == now.AddHours(1) && retry.Profiles.Single().Id == first,
            "Failure preserves the last good data and timestamp");
        Require(!JsonSerializer.Serialize(retry.RemoveSource(Source)).Contains("provider.example"),
            "Deleting a source also removes history and saved URL");
        var legacy = new Catalog { Profiles = catalog.Profiles };
        Require(legacy.Sources.Single() == Source && legacy.SourceName(Source) == "provider.example",
            "Load existing profiles without metadata");
    }
}
