using System.Security.Cryptography;
using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow
{
    private bool Confirm(string message) => MessageBox.Show(this, message, "Rayline",
        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void Report(Exception error)
    {
        Reveal();
        string message = error switch
        {
            FormatException => T("Проверьте ссылки и параметры профиля. Пустой или некорректный список не сохранён.",
                                 "Check the profile links and options. Empty or malformed lists were not saved."),
            HttpRequestException or InvalidDataException => T("Проверьте доступность и формат HTTPS-подписки.",
                                                               "Check the HTTPS subscription and its format."),
            OperationCanceledException => T("Истекло время ожидания.", "The operation timed out."),
            CryptographicException => T("Проверьте локальные данные и контрольную сумму sing-box.exe.",
                                        "Check local data and the sing-box.exe checksum."),
            _ => T("Проверьте sing-box.exe, порт 10808, доступ к данным и настройки прокси Windows. При активном PAC используйте локальный режим.",
                   "Check sing-box.exe, port 10808, data access and Windows proxy settings. Use local mode with PAC.")
        };
        status.Text = T("Операция не выполнена", "Operation failed");
        MessageBox.Show(this, message, "Rayline", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void Run(Action operation)
    {
        try { operation(); }
        catch (Exception ex) when (IsClientError(ex)) { Report(ex); }
        finally { UpdateActions(); }
    }

    private async void RunAsync(string title, Func<CancellationToken, Task> operation)
    {
        if (active != null) return;
        using var request = new CancellationTokenSource();
        active = request;
        status.Text = title;
        UpdateActions();
        try { await operation(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            status.Text = T("Отменено", "Cancelled");
        }
        catch (Exception ex) when (IsClientError(ex)) { Report(ex); }
        finally
        {
            active = null;
            UpdateActions();
            if (closing) Close();
        }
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
                    + "\n\nSHA-256\n" + binary.Sha256))
            Save(catalog with { Backend = binary });
    }

    private void Toggle()
    {
        if (active != null) { active.Cancel(); return; }
        if (session != null) { Disconnect(); return; }
        if (Selected is not { } entry) return;
        Reveal();
        var profile = ProxyProfile.Parse(entry.Link);
        if (catalog.Backend == null) SelectBackend();
        if (catalog.Backend is not { } binary) return;
        if ((profile.AllowInsecure || (profile.Protocol is "vless" or "trojan" && profile.Security == "none"))
            && !Confirm(T("Профиль отключает TLS или проверку сертификата. Продолжить?",
                          "This profile disables TLS or certificate validation. Continue?"))) return;
        if (useProxy.Checked && !Confirm(T(
            "Временно заменить HTTP/HTTPS-прокси Windows? Автообнаружение и исключения останутся активными. Другие протоколы могут обойти общий прокси.",
            "Temporarily replace Windows HTTP/HTTPS settings? Auto-detection and bypass rules remain active. Other protocols may bypass a previous global proxy."))) return;
        Save(catalog with { Selected = entry.Id });
        RunAsync(T("Подключение…", "Connecting…"), async token =>
        {
            proxy.Restore();
            session = await ProxySession.Start(new SingBoxProcess(binary, profile), proxy, useProxy.Checked, token);
            monitor.Start();
            string mode = useProxy.Checked ? T("Прокси Windows", "Windows proxy") : T("Локальный прокси", "Local proxy");
            status.Text = mode + "  ·  " + DisplayName(entry, profile);
        });
    }

    private void Disconnect()
    {
        monitor.Stop();
        var previous = session;
        session = null;
        previous?.Dispose();
        status.Text = T("Отключено", "Disconnected");
    }

    private void Import(bool clipboard)
    {
        string? text = clipboard ? Clipboard.GetText() : Prompt(
            T("Ссылки, Base64 или HTTPS-подписка", "Links, Base64 or HTTPS subscription"), "", true);
        if (text == null) return;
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
        RunAsync(T("Обновление подписки…", "Refreshing subscription…"), async token =>
        {
            string body = await Subscription.Fetch(source, token);
            token.ThrowIfCancellationRequested();
            var next = catalog.Import(body, source.AbsoluteUri);
            filter.Clear();
            Save(next);
            status.Text = T("Подписка обновлена", "Subscription updated");
        });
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
            Save(catalog.Remove(entry.Id, entireSource));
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
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }
}
