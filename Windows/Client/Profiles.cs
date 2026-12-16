using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow
{
    private Dictionary<Guid, int?> latencies = [];

    private static string DisplayName(SavedProfile entry, ProxyProfile profile)
    {
        string name = entry.Alias ?? profile.Name;
        return name.Length <= 60 ? name : name[..59] + "…";
    }

    private void Populate()
    {
        string query = filter.Text.Trim();
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var entry in catalog.Profiles)
            {
                var profile = ProxyProfile.Parse(entry.Link);
                string source = entry.Source == null ? T("Вручную", "Manual") : Subscription.Address(entry.Source).IdnHost;
                string time = !latencies.TryGetValue(entry.Id, out int? ms) ? "—"
                    : ms == null ? T("Нет ответа", "No reply") : $"{ms} ms";
                string endpoint = profile.Server.Contains(':') ? $"[{profile.Server}]:{profile.Port}" : $"{profile.Server}:{profile.Port}";
                string[] cells = [DisplayName(entry, profile), profile.Protocol, endpoint, source, time];
                if (!cells.Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase))) continue;
                var row = new ListViewItem(cells) { Tag = entry };
                list.Items.Add(row);
                if (entry.Id == catalog.Selected) row.Selected = true;
            }
        }
        finally { list.EndUpdate(); }
        if (list.SelectedItems.Count == 0 && list.Items.Count != 0) list.Items[0].Selected = true;
        if (list.SelectedItems.Count != 0) list.SelectedItems[0].EnsureVisible();
        UpdateActions();
    }

    private void Measure()
    {
        var entries = list.Items.Cast<ListViewItem>().Select(row => (SavedProfile)row.Tag!).ToArray();
        if (!Confirm(T($"Проверить видимые серверы ({entries.Length}) прямым TCP-соединением? Они увидят ваш IP.",
                       $"Probe visible servers ({entries.Length}) over direct TCP? They will see your IP."))) return;
        RunAsync(T("Проверка TCP…", "Testing TCP…"), async token =>
        {
            latencies = await Latency.MeasureAll(entries, token, Latency.Measure);
            Populate();
            if (latencies.Where(p => p.Value.HasValue).OrderBy(p => p.Value).FirstOrDefault() is { Value: int ms } fastest)
            {
                var best = entries.First(entry => entry.Id == fastest.Key);
                status.Text = T("Минимальная задержка TCP", "Lowest TCP latency") +
                              $"  ·  {DisplayName(best, ProxyProfile.Parse(best.Link))}  ·  {ms} ms";
            }
            else status.Text = T("Нет ответа", "No reply");
        });
    }
}
