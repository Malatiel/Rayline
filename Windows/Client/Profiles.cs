using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow
{
    private Dictionary<Guid, int?> latencies = [];
    private CancellationTokenSource? scheduled;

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

    private void Measure(bool selectFastest)
    {
        var current = Selected;
        if (selectFastest && current?.Source == null) return;
        var entries = selectFastest ? catalog.Profiles.Where(p => p.Source == current!.Source).ToArray()
            : list.Items.Cast<ListViewItem>().Select(row => (SavedProfile)row.Tag!).ToArray();
        string scope = selectFastest ? T("все серверы подписки", "all servers in this source")
                                     : T("видимые серверы", "visible servers");
        if (!Confirm(T($"Проверить {scope} ({entries.Length}) прямым TCP-соединением? Они увидят ваш IP.",
                       $"Probe {scope} ({entries.Length}) over direct TCP? They will see your IP."))) return;
        RunAsync(T("Проверка TCP…", "Testing TCP…"), async token =>
        {
            latencies = await Latency.MeasureAll(entries, token, Latency.Measure);
            token.ThrowIfCancellationRequested();
            log.Add(LogEvent.LatencyChecked);
            Guid? winner = selectFastest ? catalog.Fastest(current!.Id, latencies)
                : entries.Where(p => latencies[p.Id].HasValue).MinBy(p => latencies[p.Id])?.Id;
            if (selectFastest && winner != null)
            {
                filter.Clear();
                Save(catalog with { Selected = winner });
            }
            else Populate();
            if (winner is Guid id)
            {
                var best = entries.First(entry => entry.Id == id);
                status.Text = T("Минимальная задержка TCP", "Lowest TCP latency") +
                              $"  ·  {DisplayName(best, ProxyProfile.Parse(best.Link))}  ·  {latencies[id]} ms";
            }
            else status.Text = T("Нет ответа", "No reply");
        });
    }

    private void RefreshAll()
    {
        var sources = catalog.Sources;
        if (!Confirm(T($"Запросить все сохранённые подписки ({sources.Length})?",
                       $"Fetch all saved subscriptions ({sources.Length})?"))) return;
        RunAsync(T("Обновление подписок…", "Refreshing subscriptions…"), token => Refresh(sources, false, token));
    }

    private async void RefreshDue()
    {
        if (!preferences.AutoRefresh || closing || scheduled != null || active != null) return;
        using var request = new CancellationTokenSource();
        scheduled = request;
        try { await Refresh(catalog.SourcesDue(DateTimeOffset.UtcNow), true, request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (IsClientError(ex)) { log.Add(LogEvent.RefreshFailed); }
        finally { scheduled = null; }
    }

    private async Task Refresh(string[] sources, bool background, CancellationToken token)
    {
        int updated = 0;
        foreach (string url in sources)
        {
            token.ThrowIfCancellationRequested();
            var before = catalog;
            if (background && (!before.Sources.Contains(url) || active != null || !Enabled)) return;
            try
            {
                string body = await Subscription.Fetch(Subscription.Address(url), token);
                token.ThrowIfCancellationRequested();
                // Discard a stale response if the user edited or removed the source.
                if (background && (!ReferenceEquals(before, catalog) || active != null || !Enabled)) return;
                bool exists = before.Sources.Contains(url);
                var next = before.Import(body, url, DateTimeOffset.UtcNow);
                if (!background) filter.Clear();
                Save(next);
                updated++;
                log.Add(exists ? LogEvent.SubscriptionRefreshed : LogEvent.SubscriptionAdded);
            }
            catch (Exception ex) when (IsClientError(ex) && !token.IsCancellationRequested)
            {
                log.Add(LogEvent.RefreshFailed);
                if (!background && sources.Length == 1) throw;
            }
        }
        if (!background) status.Text = T($"Обновлено подписок — {updated}/{sources.Length}",
                                         $"Subscriptions updated — {updated}/{sources.Length}");
    }
}
