using System.Security.Cryptography;
using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow
{
    private bool Confirm(string message) => MessageBox.Show(this, message, "Rayline",
        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void Report(Exception error)
    {
        log.Add(LogEvent.OperationFailed);
        if (closing || IsDisposed) return;
        Reveal();
        string message = error switch
        {
            FormatException => T("Проверьте ссылки и параметры профиля. Для импорта QR нужен один код в PNG или JPEG.",
                                 "Check profile links and options. QR import requires one code in a PNG or JPEG."),
            HttpRequestException or InvalidDataException => T("Не удалось получить или проверить данные. Проверьте источник и доступ к сети.",
                                                               "Could not fetch or validate data. Check the source and network."),
            OperationCanceledException => T("Истекло время ожидания.", "The operation timed out."),
            CryptographicException => T("Проверьте локальные данные и контрольную сумму sing-box.exe.",
                                        "Check local data and the sing-box.exe checksum."),
            _ => T("Проверьте sing-box.exe, порт 10808, доступ к данным и настройки прокси Windows. При активном PAC используйте локальный режим.",
                   "Check sing-box.exe, port 10808, data access and Windows proxy settings. Use local mode with PAC.")
        };
        status.Text = session?.GuardActive == true ? GuardMessage : T("Операция не выполнена", "Operation failed");
        MessageBox.Show(this, message, "Rayline", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void Run(Action operation)
    {
        try { operation(); }
        catch (Exception ex) when (IsClientError(ex)) { Report(ex); }
        finally { UpdateActions(); }
    }

    private async void RunAsync(string title, Func<CancellationToken, Task> operation, bool refreshAfter = false)
    {
        if (active != null) return;
        using var request = new CancellationTokenSource();
        active = request;
        status.Text = title;
        UpdateActions();
        try { await operation(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            log.Add(LogEvent.Canceled);
            status.Text = T("Отменено", "Cancelled");
        }
        catch (Exception ex) when (IsClientError(ex)) { Report(ex); }
        finally
        {
            active = null;
            UpdateActions();
            if (closing) Close();
            else if (refreshAfter) RefreshDue();
        }
    }

    private void EditPreferences()
    {
        scheduled?.Cancel();
        using var dialog = new PreferencesWindow(preferences);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var next = dialog.Value;
        Guid? startup = next.AutoConnect ? (preferences.AutoConnect ? catalog.StartupProfile : Selected?.Id) : null;
        if (startup != catalog.StartupProfile)
            Save(catalog with { StartupProfile = startup, Selected = startup ?? catalog.Selected });
        store.Write(SettingsFile, next);
        preferences = next;
        dialog.ApplyLoginItem();
        ApplyAppearance();
        Populate();
        log.Add(LogEvent.SettingsSaved);
        RefreshDue();
    }

    private void ShowLog()
    {
        using var dialog = new LogsWindow(log, preferences);
        dialog.ShowDialog(this);
    }

    private void RecoverProxy()
    {
        try { proxy.Restore(); }
        catch
        {
            log.Add(LogEvent.ProxyRecoveryFailed);
            throw;
        }
        status.Text = T("Восстановление завершено", "Recovery complete");
        log.Add(LogEvent.ProxyRestored);
    }

    private void Save(Catalog next)
    {
        store.Write(DataFile, next);
        catalog = next;
        Populate();
    }

    private void SelectBackend()
    {
        using var picker = new OpenFileDialog
        {
            Filter = "sing-box.exe|sing-box.exe",
            CheckFileExists = true,
            RestoreDirectory = true,
            DereferenceLinks = false,
            Title = T("Выберите проверенный sing-box.exe", "Choose a verified sing-box.exe")
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        var binary = Backend.Select(picker.FileName);
        if (Confirm(T("Этот файл получит данные подключения. Вы проверили его источник и разрешаете запуск при подключении?",
                      "This file will receive connection credentials. Have you verified its source and approved use on connect?")
                    + "\n\nSHA-256\n" + binary.Sha256
                    + (binary.CronetSha256 == null ? "" : "\nlibcronet.dll\n" + binary.CronetSha256)))
        {
            Save(catalog with { Backend = binary });
            log.Add(LogEvent.BackendSelected);
            status.Text = T("Выбран sing-box", "sing-box selected");
        }
    }

    private void InstallBackend()
    {
        string version = BackendDownload.Version;
        if (!Confirm(T($"Загрузить sing-box {version} с GitHub (SagerNet), проверить SHA-256 и использовать для следующих подключений? Процесс получит данные профилей.",
                       $"Download sing-box {version} from GitHub (SagerNet), verify SHA-256 and use it for future connections? It will receive profile credentials."))) return;
        RunAsync(T("Загрузка sing-box…", "Downloading sing-box…"), async token =>
        {
            var binary = await BackendDownload.Install(folder, token);
            token.ThrowIfCancellationRequested();
            Save(catalog with { Backend = binary });
            log.Add(LogEvent.BackendSelected);
            status.Text = T("Проверен и выбран sing-box ", "Verified and selected sing-box ") + version;
        });
    }

    private void ForgetBackend()
    {
        Save(catalog with { Backend = null });
        status.Text = T("Выбор сброшен. Файлы оставлены на диске.", "Selection cleared. Files remain on disk.");
    }

    private void ImportQr()
    {
        using var picker = new OpenFileDialog
        {
            Filter = "PNG, JPEG|*.png;*.jpg;*.jpeg",
            CheckFileExists = true,
            RestoreDirectory = true,
            DereferenceLinks = false,
            AddToRecent = false
        };
        if (picker.ShowDialog(this) == DialogResult.OK) ImportText(QrImage.FromFile(picker.FileName));
    }

    private void Import(bool clipboard)
    {
        string? text = clipboard ? Clipboard.GetText() : Prompt(
            T("Ссылки, Base64 или HTTPS-подписка", "Links, Base64 or HTTPS subscription"), "", true);
        if (text != null) ImportText(clipboard && text.Length == 0 ? QrImage.ClipboardImage() : text);
    }

    private void ImportText(string text)
    {
        text = text.Trim();
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Download(Subscription.Address(text));
            return;
        }
        var next = catalog.Import(text);
        int added = next.Profiles.Length - catalog.Profiles.Length;
        if (added > 0)
        {
            filter.Clear();
            Save(next with { Selected = next.Profiles[^added].Id });
            log.Add(LogEvent.ProfilesImported);
        }
        status.Text = T($"Добавлено профилей — {added}", $"Profiles added — {added}");
    }

    private void RefreshSource()
    {
        if (Selected?.Source is string url) Download(Subscription.Address(url));
    }

    private void Download(Uri source)
    {
        if (!Confirm(T($"Запросить и обновить профили с {source.IdnHost}? Адрес подписки будет сохранён.",
                       $"Fetch and update profiles from {source.IdnHost}? The subscription URL will be saved."))) return;
        RunAsync(T("Обновление подписки…", "Refreshing subscription…"), token => Refresh([source.AbsoluteUri], false, token));
    }

    private void CopyLink()
    {
        if (Selected is { } entry && Confirm(T("Ссылка содержит секретные данные. Скопировать её в буфер обмена?",
                                               "This link contains credentials. Copy it to the clipboard?")))
            Clipboard.SetText(entry.Link);
    }

    private void Rename()
    {
        if (Selected is not { } entry) return;
        string? name = Prompt(T("Имя профиля", "Profile name"), entry.Alias ?? ProxyProfile.Parse(entry.Link).Name, false);
        if (!string.IsNullOrWhiteSpace(name)) Save(catalog.Rename(entry.Id, name) with { Selected = entry.Id });
    }

    private void Remove(bool entireSource)
    {
        if (Selected is not { } entry) return;
        if (Confirm(entireSource ? T("Удалить подписку со всеми профилями?", "Remove this subscription and all its profiles?")
                                 : T("Удалить выбранный профиль?", "Delete the selected profile?")))
        {
            Save(catalog.Remove(entry.Id, entireSource));
            log.Add(entireSource ? LogEvent.SubscriptionDeleted : LogEvent.ProfileDeleted);
        }
    }

    private string? Prompt(string title, string initial, bool multiline)
    {
        using var dialog = new Form
        {
            Text = title,
            ClientSize = new(530, multiline ? 220 : 90),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            Padding = new(12)
        };
        var input = new TextBox
        {
            Text = initial,
            Multiline = multiline,
            Dock = DockStyle.Fill,
            MaxLength = multiline ? ProxyProfile.MaxInputBytes : 100,
            ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None
        };
        var buttons = Row();
        buttons.Dock = DockStyle.Bottom;
        buttons.FlowDirection = FlowDirection.RightToLeft;
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = T("Отмена", "Cancel"), DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([ok, cancel]);
        dialog.Controls.Add(input);
        dialog.Controls.Add(buttons);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        ThemeManager.Apply(dialog, preferences.Theme);
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }
}
