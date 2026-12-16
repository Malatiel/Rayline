using System.Text;
using static Rayline.Program;

namespace Rayline;

internal static class ProfileTests
{
    public static async Task Run()
    {
        const string a = "trojan://demo@one.example:443#First";
        const string b = "trojan://sample@two.example:443#Second";
        const string first = "https://provider.example/source-a";
        const string second = "https://provider.example/source-b";
        var catalog = new Catalog().Import(a).Import(a).Import(a + "\n" + b, first).Import(a, second);
        Require(catalog.Profiles.Length == 4, "Deduplicate within a source only");
        var chosen = catalog.Profiles[1];
        catalog = catalog.Rename(chosen.Id, "Personal") with { Selected = chosen.Id };
        Reject<FormatException>(() => catalog.Import("invalid", first));
        Require(catalog.Profiles.Length == 4, "Retain previous snapshot after invalid refresh");
        var updated = catalog.Import(a, first);
        Require(updated.Profiles.Length == 3 && updated.Profiles[1].Alias == "Personal"
                && updated.Selected == chosen.Id, "Preserve identity on refresh");
        var renamed = catalog.Import(a.Replace("#First", "#Changed"), first);
        Require(renamed.Selected == chosen.Id && renamed.Profiles[1].Alias == "Personal"
                && renamed.Profiles[1].Link.EndsWith("#Changed"), "Provider rename changed the active profile");
        var removed = catalog.Remove(chosen.Id, entireSource: true);
        Require(removed.Profiles.Length == 2 && removed.Profiles[0].Source is null
                && removed.Profiles[1].Source == second && removed.Selected != chosen.Id, "Source ownership");
        Require(!chosen.ToString().Contains("://"), "Redact profile display");

        var times = await Latency.MeasureAll(catalog.Profiles, default,
            (profile, _) => Task.FromResult<int?>(profile.Server == "one.example" ? 7 : null));
        Require(times[chosen.Id] == 7 && times.Values.Count(v => v == null) == 1, "Latency and timeout by profile");
        try
        {
            await Latency.MeasureAll(catalog.Profiles, new CancellationToken(true),
                (_, _) => throw new InvalidOperationException("Cancelled probe"));
            throw new InvalidOperationException("Missing cancellation");
        }
        catch (OperationCanceledException) { }

        foreach (string value in new[]
        {
            "http://provider.example", "file:///example", "https://demo@provider.example",
            first + "\n" + a.Split('#')[0], first + " " + second, first + "\\ambiguous"
        })
            Reject<FormatException>(() => Subscription.Address(value));
        Require(Subscription.Address(first).Host == "provider.example", "HTTPS provider");
        using var partial = new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent);
        Reject<HttpRequestException>(() => Subscription.Validate(partial));
        partial.StatusCode = System.Net.HttpStatusCode.OK;
        partial.Content.Headers.ContentRange = new(0, 9, 100);
        Reject<InvalidDataException>(() => Subscription.Validate(partial));
        partial.Content.Headers.ContentRange = null;
        Subscription.Validate(partial);
        await using var exact = new MemoryStream(Encoding.UTF8.GetBytes("аб"));
        Require(await Subscription.Read(exact, 4, default) == "аб", "UTF-8 byte limit");
        exact.Position = 0;
        try { await Subscription.Read(exact, 3, default); throw new InvalidOperationException("Oversized response"); }
        catch (InvalidDataException) { }
    }
}
