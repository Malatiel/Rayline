using System.Text.Json;
using static Rayline.Program;

namespace Rayline;

internal static class RefreshTests
{
    public static void Run()
    {
        const string first = "https://provider.example/source-a";
        const string second = "https://provider.example/source-b";
        const string one = "trojan://demo@one.example:443";
        const string both = one + "\ntrojan://sample@two.example:443";
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        var manual = new Catalog().Import(one, refreshed: now);
        Require(manual.Sources.Length == 0 && manual.SourcesDue(now).Length == 0, "Manual import has no schedule");
        var catalog = manual.Import(both, first, now).Import(one, second);
        Require(catalog.Sources.SequenceEqual([first, second]), "One refresh per source in provider order");
        Require(catalog.SourcesDue(now.AddHours(6).AddTicks(-1)).SequenceEqual([second]), "Only missing timestamp due");
        Require(catalog.SourcesDue(now.AddHours(6)).SequenceEqual([first, second]), "Six-hour boundary");
        Require(catalog.SourcesDue(now.AddTicks(-1)).SequenceEqual([first, second]), "Clock moved backwards");
        Require(catalog.SourcesDue(now.ToOffset(TimeSpan.FromHours(-1))).SequenceEqual([second]), "Absolute time");

        var refreshed = catalog.Import(one, second, now).Import(both, first);
        Require(refreshed.SourcesDue(now).Length == 0 && catalog.SourcesDue(now).Length == 1, "Immutable refresh times");
        Reject<FormatException>(() => refreshed.Import("invalid", first, now.AddHours(7)));
        Require(refreshed.SourcesDue(now.AddHours(7)).Length == 2, "Failed refresh does not postpone the schedule");
        var json = JsonSerializer.SerializeToElement(refreshed);
        Require(!json.TryGetProperty("Sources", out _) && json.Deserialize<Catalog>()!.SourcesDue(now).Length == 0,
                "Only refresh times persist alongside profiles");

        var entries = refreshed.Profiles;
        var startup = refreshed with { StartupProfile = entries[1].Id };
        Require(startup.Import(one + "#new", first).StartupEntry?.Id == entries[1].Id,
                "A provider rename keeps the startup profile");
        Require(startup.Remove(entries[1].Id, false).StartupEntry == null &&
                startup.Import("trojan://demo@other.example:443", first).StartupEntry == null,
                "A replacement or deletion never authorizes an unrelated startup profile");
        var partial = refreshed.Remove(entries[1].Id, false);
        Require(partial.SourcesDue(now).Length == 0, "A remaining sibling keeps the timestamp");
        var removed = partial.Remove(entries[2].Id, false).Remove(entries[3].Id, true);
        Require(!JsonSerializer.Serialize(removed).Contains("provider.example"), "Delete all traces of removed sources");
        Require(removed.Import(one, first).SourcesDue(now).SequenceEqual([first]), "Re-added source starts fresh");

        var times = new Dictionary<Guid, int?>
        {
            [entries[0].Id] = 0,
            [entries[1].Id] = 25,
            [entries[2].Id] = 15,
            [entries[3].Id] = 1
        };
        Require(refreshed.Fastest(entries[1].Id, times) == entries[2].Id
                && refreshed.Selected == entries[0].Id, "Rank only siblings without changing the selection");
        Require(refreshed.Fastest(entries[0].Id, times) == null && refreshed.Fastest(Guid.Empty, times) == null,
                "Manual and missing profiles have no subscription");
        times[entries[1].Id] = times[entries[2].Id] = 0;
        Require(refreshed.Fastest(entries[2].Id, times) == entries[1].Id, "Break ties in provider order");
        times[entries[1].Id] = null;
        times.Remove(entries[2].Id);
        Require(refreshed.Fastest(entries[1].Id, times) == null, "Unavailable probes have no winner");
    }
}
