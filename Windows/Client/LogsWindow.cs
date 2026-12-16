using System.Security;
using System.Text;
using static Rayline.Program;

namespace Rayline;

internal sealed class LogsWindow : Form
{
    private readonly System.Windows.Forms.Timer updates = new() { Interval = 500 };

    public LogsWindow(EventLog log, Preferences preferences, Func<DiagnosticContext>? context = null)
    {
        Text = T("Журнал Rayline", "Rayline log");
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(760, 440);
        MinimumSize = new(520, 320);
        Padding = new(12);
        ShowInTaskbar = false;
        MinimizeBox = false;
        KeyPreview = true;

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
            AccessibleName = T("Поиск по событиям", "Search events"),
            PlaceholderText = T("Поиск   Ctrl+F", "Search   Ctrl+F"),
            Width = 200
        };
        top.Controls.Add(search);
        var summary = new Label
        {
            AutoSize = true,
            Margin = new(8, 6, 0, 6),
            ForeColor = SystemColors.GrayText
        };
        top.Controls.Add(summary);
        var view = new RichTextBox
        {
            ReadOnly = true,
            DetectUrls = false,
            WordWrap = false,
            HideSelection = false,
            Dock = DockStyle.Fill,
            ScrollBars = RichTextBoxScrollBars.Both,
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

        LogEntry[] visible = [];
        long revision = -1;
        long feedbackUntil = 0;
        void Feedback(string message)
        {
            summary.Text = message;
            feedbackUntil = Environment.TickCount64 + 3000;
        }
        void ShowCount()
        {
            feedbackUntil = 0;
            int total = log.Count;
            summary.Text = total == 0 ? T("Журнал пуст", "No events yet")
                : visible.Length == 0 ? T("Совпадений нет", "No matching events")
                : visible.Length == total ? T($"В памяти — {total} из {EventLog.Capacity}", $"{total} of {EventLog.Capacity} events in memory")
                : T($"Показано событий — {visible.Length} из {total}", $"Showing {visible.Length} of {total} events");
        }
        void Reload(bool automatic = false)
        {
            // Avoid disturbing a text selection when a new event arrives.
            if (automatic && (revision == log.Revision || view.SelectionLength != 0)) return;
            revision = log.Revision;
            LogLevel? selected = level.SelectedIndex <= 0 ? null : (LogLevel)(level.SelectedIndex - 1);
            var next = log.Entries(selected, search.Text, Display);
            clear.Enabled = log.Count != 0;
            copy.Enabled = next.Length > 0;
            bool redraw = !automatic || !visible.SequenceEqual(next);
            visible = next;
            if (!automatic || feedbackUntil == 0) ShowCount();
            if (!redraw) return;

            bool follow = selected == null && string.IsNullOrWhiteSpace(search.Text);
            ShowEntries(view, visible, follow, automatic ? view.SelectionStart : 0);
        }
        updates.Tick += (_, _) =>
        {
            Reload(automatic: true);
            if (feedbackUntil != 0 && Environment.TickCount64 >= feedbackUntil) ShowCount();
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyData != (Keys.Control | Keys.F)) return;
            search.Focus();
            search.SelectAll();
            e.SuppressKeyPress = true;
        };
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
            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, visible.Select(Display)));
                Feedback(T("Журнал скопирован", "Log copied"));
            }
            catch (Exception ex) when (IsClientError(ex))
            {
                MessageBox.Show(this, T("Буфер обмена недоступен.", "Clipboard unavailable."), Text);
            }
        };
        export.Click += (_, _) =>
        {
            using var picker = new SaveFileDialog
            {
                Title = T("Сохранить параметры подключения и видимые события",
                          "Save connection options and visible events"),
                Filter = T("Текст (*.txt)|*.txt", "Text (*.txt)|*.txt"),
                FileName = $"Rayline-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
                RestoreDirectory = true,
                DereferenceLinks = false,
                AddToRecent = false,
                DefaultExt = "txt",
                OverwritePrompt = false
            };
            try
            {
                // Freeze the displayed entries before the save dialog starts its own message loop.
                string report = log.Diagnostics(preferences, visible, context?.Invoke());
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                string path = picker.FileName;
                if (!Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(path).Contains(':') || path.StartsWith('\\') || path.StartsWith('/')
                    || new DriveInfo(path).DriveType != DriveType.Fixed) throw new IOException();
                for (string? part = Path.GetDirectoryName(path); part != null; part = Path.GetDirectoryName(part))
                    if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var output = new StreamWriter(file, new UTF8Encoding(true)))
                    output.Write(report);
                Feedback(T("Диагностика экспортирована", "Diagnostics exported"));
            }
            catch (Exception ex) when (IsClientError(ex) || ex is SecurityException)
            {
                MessageBox.Show(this, T("Не удалось сохранить отчёт. Выберите новое имя .txt на локальном диске.",
                                        "Could not save the report. Choose a new .txt name on a local drive."),
                                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        ThemeManager.Apply(this, preferences.Theme);
        Shown += (_, _) => { Reload(); updates.Start(); };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) updates.Dispose();
        base.Dispose(disposing);
    }

    private static string Display(LogEntry entry) =>
        $"{entry.Time.ToLocalTime():HH:mm:ss}   {Severity(entry.Level)}   {Message(entry.Event)}";

    private static void ShowEntries(RichTextBox view, LogEntry[] entries, bool follow, int caret)
    {
        var lines = entries.Select(Display).ToArray();
        view.Lines = lines;
        if (!SystemInformation.HighContrast)
        {
            bool dark = view.BackColor.GetBrightness() < 0.5f;
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                Color color = entry.Level switch
                {
                    LogLevel.Error => dark ? Color.Salmon : Color.Firebrick,
                    LogLevel.Warning => dark ? Color.Orange : Color.SaddleBrown,
                    _ when entry.Event is LogEvent.Connected or LogEvent.TunnelVerified =>
                        dark ? Color.LightGreen : Color.DarkGreen,
                    _ => view.ForeColor
                };
                view.Select(view.GetFirstCharIndexFromLine(i), lines[i].Length);
                view.SelectionColor = color;
            }
        }
        view.Select(follow ? view.TextLength : Math.Min(caret, view.TextLength), 0);
        view.ScrollToCaret();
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
