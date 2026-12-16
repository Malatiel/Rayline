using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow
{
    private CancellationTokenSource? scheduled;
    private readonly HashSet<string> refreshing = [];
    private readonly ComboBox sourceFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 235 };
    private readonly Label sourceDetail = new() { AutoSize = true, UseMnemonic = false, Margin = new(8, 6, 8, 6) };
    private bool populating;
    private sealed record SourceChoice(string? Url, string Label)
    {
        public override string ToString() => Label;
    }

    private string? CurrentSource => (sourceFilter.SelectedItem as SourceChoice)?.Url ?? Selected?.Source;

    private void UpdateSources()
    {
        string? scope = (sourceFilter.SelectedItem as SourceChoice)?.Url;
        sourceFilter.AccessibleName = T("Источник профилей", "Profile source");
        sourceFilter.Items.Clear();
        sourceFilter.Items.Add(new SourceChoice(null, T("Все профили", "All profiles")));
        sourceFilter.Items.Add(new SourceChoice("", T("Вручную", "Manual")));
        int number = 0;
        foreach (var url in catalog.Sources)
            sourceFilter.Items.Add(new SourceChoice(url, $"{++number}. {catalog.SourceName(url)}"));
        ChooseSource(scope);
    }

    private void ChooseSource(string? scope)
    {
        sourceFilter.SelectedItem = sourceFilter.Items.Cast<SourceChoice>().FirstOrDefault(c => c.Url == scope)
            ?? sourceFilter.Items[0];
    }

    private void DescribeSource()
    {
        if (CurrentSource is not { Length: > 0 } url)
        {
            sourceDetail.Text = T($"Профилей в списке — {list.Items.Count}", $"Showing {list.Items.Count} profiles");
            return;
        }
        var history = catalog.History.GetValueOrDefault(url);
        var entries = catalog.Profiles.Where(p => p.Source == url).ToArray();
        var best = entries.Where(p => p.LatencyMs.HasValue).MinBy(p => p.LatencyMs);
        string description = Subscription.Address(url).IdnHost + " · " + T($"профилей {entries.Length}", $"{entries.Length} profiles");
        if (history?.FailedAt is DateTimeOffset failed)
        {
            var message = history.Failure switch
            {
                RefreshFailure.Timeout => T("истекло время ожидания", "timed out"),
                RefreshFailure.InvalidResponse => T("ошибка формата или размера", "invalid response format or size"),
                RefreshFailure.InvalidProfiles => T("ошибка разбора профилей", "invalid profiles"),
                _ => T("ошибка сети или сервера", "network or server error")
            };
            description += $" · {message} {failed.LocalDateTime:g}";
        }
        if (catalog.RefreshedAt.TryGetValue(url, out var updated))
            description += T($" · обновлено {updated.LocalDateTime:g}", $" · updated {updated.LocalDateTime:g}");
        else description += T(" · ещё не обновлялась", " · never refreshed");
        if (history?.Changes is { } c)
            description += T($" · добавлено {c.Added}, изменено {c.Updated}, удалено {c.Removed}, дубликатов {c.Duplicates}",
                             $" · added {c.Added}, changed {c.Updated}, removed {c.Removed}, duplicates {c.Duplicates}");
        if (best != null)
        {
            string name = DisplayName(best, ProxyProfile.Parse(best.Link));
            description += T($" · лучший TCP {best.LatencyMs} мс · {name}", $" · best TCP {best.LatencyMs} ms · {name}");
        }
        sourceDetail.Text = description;
    }

    private static string DisplayName(SavedProfile entry, ProxyProfile profile)
    {
        string name = entry.Alias ?? profile.Name;
        return name.Length <= 60 ? name : name[..59] + "…";
    }

    private void Populate(Guid? selection = null, bool rebuildSources = true)
    {
        if (populating) return;
        selection ??= Selected?.Id ?? catalog.Selected;
        string query = filter.Text.Trim();
        populating = true;
        list.BeginUpdate();
        try
        {
            if (rebuildSources) UpdateSources();
            string? scope = (sourceFilter.SelectedItem as SourceChoice)?.Url;
            list.Items.Clear();
            foreach (var entry in catalog.Profiles)
            {
                if (scope != null && (entry.Source ?? "") != scope) continue;
                var profile = ProxyProfile.Parse(entry.Link);
                string source = entry.Source == null ? T("Вручную", "Manual") : catalog.SourceName(entry.Source);
                string time = entry.MeasuredAt == null ? "—" : entry.LatencyMs is int ms ? $"{ms} ms" : T("Нет ответа", "No reply");
                string name = (entry.Id == connectedProfile ? "▶ " : "") + DisplayName(entry, profile);
                string[] cells = [name, profile.Protocol, profile.Endpoint, source, time];
                if (!cells.Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase))) continue;
                string details = ProfileDetails(profile);
                if (entry.MeasuredAt is { } date) details += $" · TCP {date.LocalDateTime:g}";
                var row = new ListViewItem(cells) { Tag = entry, ToolTipText = details };
                list.Items.Add(row);
                if (entry.Id == selection) row.Selected = true;
            }
        }
        finally { list.EndUpdate(); populating = false; }
        if (list.SelectedItems.Count == 0 && list.Items.Count != 0) list.Items[0].Selected = true;
        if (list.SelectedItems.Count != 0) list.SelectedItems[0].EnsureVisible();
        DescribeSource();
        UpdateActions();
    }

    private static string ProfileDetails(ProxyProfile p)
    {
        string info = $"{p.Protocol} · {p.Endpoint} · {p.Network.ToUpperInvariant()} · {p.Security.ToUpperInvariant()}";
        if (p.AllowInsecure) info += T(" · проверка TLS выключена", " · TLS verification off");
        if (p.Sni != "") info += " · SNI " + (p.Sni.Length > 255 ? p.Sni[..255] + "…" : p.Sni);
        return info;
    }

    private void Measure(bool selectFastest)
    {
        var current = Selected?.Id;
        var source = CurrentSource;
        if (selectFastest && string.IsNullOrEmpty(source)) return;
        var entries = selectFastest ? catalog.Profiles.Where(p => p.Source == source).ToArray()
            : list.Items.Cast<ListViewItem>().Select(row => (SavedProfile)row.Tag!).ToArray();
        if (entries.Length == 0) return;
        string scope = selectFastest ? T("все серверы подписки", "all servers in this source")
                                     : T("видимые серверы", "visible servers");
        if (!Confirm(T($"Проверить {scope} ({entries.Length}) прямым TCP-соединением? Они увидят ваш IP.",
                       $"Probe {scope} ({entries.Length}) over direct TCP? They will see your IP."))) return;
        RunAsync(T("Проверка TCP…", "Testing TCP…"), async token =>
        {
            var latencies = await Latency.MeasureAll(entries, token, Latency.Measure);
            token.ThrowIfCancellationRequested();
            log.Add(LogEvent.LatencyChecked);
            var next = catalog.WithMeasurements(latencies, DateTimeOffset.UtcNow);
            Guid? winner = selectFastest ? catalog.Fastest(entries[0].Id, latencies)
                : entries.Where(p => latencies[p.Id].HasValue).MinBy(p => latencies[p.Id])?.Id;
            if (selectFastest && winner != null)
            {
                filter.Clear();
                Save(next with { Selected = winner }, winner);
            }
            else Save(next, current);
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
        if (!preferences.AutoRefresh || closing || scheduled != null || active != null || recoveryFailed) return;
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
        int busy = 0;
        foreach (string url in sources)
        {
            token.ThrowIfCancellationRequested();
            var before = catalog;
            bool Stale() => background && (!ReferenceEquals(before, catalog) || active != null || !Enabled);
            if (!before.Sources.Contains(url) || Stale()) return;
            if (!refreshing.Add(url)) { busy++; continue; }
            Catalog next;
            try
            {
                string body = await Subscription.Fetch(Subscription.Address(url), token);
                token.ThrowIfCancellationRequested();
                // Discard a stale response if the user edited or removed the source.
                if (Stale()) return;
                next = await Subscription.Update(before, url, body, DateTimeOffset.UtcNow, token,
                                                 preferences.ProbeOnRefresh ? Latency.Measure : null);
                token.ThrowIfCancellationRequested();
                if (Stale()) return;
                if (preferences.ProbeOnRefresh) log.Add(LogEvent.LatencyChecked);
            }
            catch (Exception ex) when (IsClientError(ex) && !token.IsCancellationRequested)
            {
                if (Stale()) return;
                Save(before.RefreshFailed(url, DateTimeOffset.UtcNow, ex));
                log.Add(LogEvent.RefreshFailed);
                if (!background && sources.Length == 1) throw;
                continue;
            }
            finally { refreshing.Remove(url); }
            Save(next);
            updated++;
            log.Add(LogEvent.SubscriptionRefreshed);
        }
        if (!background)
        {
            status.Text = T($"Обновлено подписок — {updated}/{sources.Length}", $"Subscriptions updated — {updated}/{sources.Length}");
            if (busy > 0) status.Text += T($" · уже обновляются {busy}", $" · already refreshing {busy}");
        }
    }
}
