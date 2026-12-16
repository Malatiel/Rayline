using System.Security;
using System.Text;
using static Rayline.Program;

namespace Rayline;

internal sealed class LogsWindow : Form
{
    public LogsWindow(EventLog log, Preferences preferences)
    {
        Text = T("Журнал Rayline", "Rayline log");
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(760, 440);
        MinimumSize = new(520, 320);
        Padding = new(12);
        ShowInTaskbar = false;
        MinimizeBox = false;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var level = new ComboBox
        {
            AccessibleName = T("Уровень", "Severity"),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 165
        };
        level.Items.AddRange([T("Все события", "All events"), Severity(LogLevel.Info),
                              Severity(LogLevel.Warning), Severity(LogLevel.Error)]);
        level.SelectedIndex = 0;
        top.Controls.Add(level);
        var search = new TextBox
        {
            PlaceholderText = T("Поиск по событиям", "Search events"),
            Width = 175
        };
        top.Controls.Add(search);
        top.Controls.Add(new Label
        {
            AutoSize = true,
            Margin = new(8, 6, 0, 6),
            ForeColor = SystemColors.GrayText,
            Text = T("В памяти хранятся последние 300 событий.", "The latest 300 events are held in memory.")
        });
        var view = new TextBox
        {
            ReadOnly = true,
            Multiline = true,
            Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Vertical,
            AccessibleName = Text,
            BorderStyle = BorderStyle.FixedSingle
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new(0, 6, 0, 0)
        };
        var copy = new Button { AutoSize = true, Text = T("Копировать", "Copy") };
        var export = new Button { AutoSize = true, Text = T("Экспорт диагностики…", "Export diagnostics…") };
        var clear = new Button { AutoSize = true, Text = T("Очистить", "Clear") };
        var refresh = new Button { AutoSize = true, Text = T("Обновить", "Refresh") };
        var close = new Button { AutoSize = true, Text = T("Закрыть", "Close"), DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([refresh, copy, export, clear, close]);
        CancelButton = close;
        Controls.Add(view);
        Controls.Add(top);
        Controls.Add(buttons);

        LogLevel? SelectedLevel() => level.SelectedIndex <= 0 ? null : (LogLevel)(level.SelectedIndex - 1);
        void Reload()
        {
            view.Lines = log.Entries(SelectedLevel()).Select(e =>
                $"{e.Time.ToLocalTime():HH:mm:ss}   {Severity(e.Level)}   {Message(e.Event)}")
                .Where(line => line.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
            view.SelectionStart = view.TextLength;
            view.ScrollToCaret();
            copy.Enabled = view.TextLength > 0;
        }
        level.SelectedIndexChanged += (_, _) => Reload();
        search.TextChanged += (_, _) => Reload();
        refresh.Click += (_, _) => Reload();
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, T("Удалить все события из памяти?", "Clear all events from memory?"), Text,
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return;
            log.Clear();
            Reload();
        };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(view.Text); }
            catch (Exception ex) when (IsClientError(ex))
            {
                MessageBox.Show(this, T("Буфер обмена недоступен.", "Clipboard unavailable."), Text);
            }
        };
        export.Click += (_, _) =>
        {
            using var picker = new SaveFileDialog
            {
                Title = T("Сохранить параметры подключения и события выбранного уровня",
                          "Save connection options and events for the selected severity"),
                Filter = T("Текст (*.txt)|*.txt", "Text (*.txt)|*.txt"),
                FileName = $"Rayline-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
                RestoreDirectory = true,
                DereferenceLinks = false,
                DefaultExt = "txt",
                OverwritePrompt = false
            };
            try
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                string path = picker.FileName;
                if (!Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(path).Contains(':') || path.StartsWith('\\') || path.StartsWith('/')
                    || new DriveInfo(path).DriveType != DriveType.Fixed) throw new IOException();
                for (string? part = Path.GetDirectoryName(path); part != null; part = Path.GetDirectoryName(part))
                    if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var output = new StreamWriter(file, new UTF8Encoding(true));
                output.Write(log.Diagnostics(preferences, SelectedLevel()));
            }
            catch (Exception ex) when (IsClientError(ex) || ex is SecurityException)
            {
                MessageBox.Show(this, T("Не удалось сохранить отчёт. Выберите новое имя .txt на локальном диске.",
                                        "Could not save the report. Choose a new .txt name on a local drive."),
                                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        ThemeManager.Apply(this, preferences.Theme);
        Shown += (_, _) => Reload();
    }

    private static string Severity(LogLevel level) => level switch
    {
        LogLevel.Info => T("Сведения", "Info"),
        LogLevel.Warning => T("Предупреждение", "Warning"),
        LogLevel.Error => T("Ошибка", "Error"),
        _ => throw new ArgumentOutOfRangeException(nameof(level))
    };

    private static string Message(LogEvent value) => value switch
    {
        LogEvent.Started => T("Rayline запущен", "Rayline started"),
        LogEvent.SettingsSaved => T("Настройки сохранены", "Settings saved"),
        LogEvent.ProfilesImported => T("Профили импортированы", "Profiles imported"),
        LogEvent.ProfileDeleted => T("Профиль удалён", "Profile deleted"),
        LogEvent.SubscriptionAdded => T("Подписка добавлена", "Subscription added"),
        LogEvent.SubscriptionDeleted => T("Подписка удалена", "Subscription removed"),
        LogEvent.SubscriptionRefreshed => T("Подписка обновлена", "Subscription refreshed"),
        LogEvent.BackendSelected => T("Выбран sing-box", "sing-box selected"),
        LogEvent.Connecting => T("Подключение", "Connecting"),
        LogEvent.Connected => T("Подключено", "Connected"),
        LogEvent.Disconnected => T("Отключено", "Disconnected"),
        LogEvent.ConnectionFailed => T("Не удалось подключиться", "Connection failed"),
        LogEvent.ConnectionLost => T("Соединение прервано", "Connection lost"),
        LogEvent.Reconnecting => T("Повторное подключение", "Reconnecting"),
        LogEvent.ProxyEnabled => T("Прокси Windows включён", "Windows proxy enabled"),
        LogEvent.ProxyRestored => T("Настройки прокси восстановлены", "Proxy settings restored"),
        LogEvent.ProxyRecoveryFailed => T("Не удалось восстановить прокси", "Proxy recovery failed"),
        LogEvent.GuardActive => T("Proxy Guard активен", "Proxy Guard active"),
        LogEvent.TunnelVerified => T("Туннель проверен", "Tunnel verified"),
        LogEvent.TunnelFailed => T("Проверка туннеля не удалась", "Tunnel verification failed"),
        LogEvent.LatencyChecked => T("Проверена задержка TCP", "TCP latency checked"),
        LogEvent.RefreshFailed => T("Не удалось обновить подписку", "Subscription refresh failed"),
        LogEvent.OperationFailed => T("Операция не выполнена", "Operation failed"),
        LogEvent.Canceled => T("Операция отменена", "Operation cancelled"),
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}
