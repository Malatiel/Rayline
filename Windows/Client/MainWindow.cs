using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow : Form
{
    private const string DataFile = "profiles.dat";
    private const string SettingsFile = "settings.dat";
    private readonly ProtectedStore store;
    private readonly SystemProxy proxy;
    private readonly string folder;
    private readonly EventLog log = new();
    private readonly List<Action> translate = [];
    private Preferences preferences;
    private readonly NotifyIcon tray = new() { Text = "Rayline" };
    private readonly Icon? windowIcon;
    private readonly Icon? trayIcon;
    private readonly ToolStripMenuItem trayToggle = new();
    private readonly System.Windows.Forms.Timer monitor = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer proxyMonitor = new() { Interval = 5000 };
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 30 * 60 * 1000 };
    private readonly Label latency = new() { AutoSize = true, Margin = new(8, 6, 8, 6) };
    private readonly Label tunnel = new() { AutoSize = true, Margin = new(8, 6, 8, 6) };
    private readonly Label status = new() { AutoSize = true, UseMnemonic = false, Margin = new(0, 6, 8, 6) };
    private readonly CheckBox useProxy = new() { AutoSize = true, Margin = new(6, 8, 8, 6) };
    private readonly TextBox filter = new()
    {
        Dock = DockStyle.Fill
    };
    private readonly ListView list = new()
    {
        Dock = DockStyle.Fill,
        FullRowSelect = true,
        HideSelection = false,
        ShowItemToolTips = true,
        MultiSelect = false,
        View = View.Details,
        HeaderStyle = ColumnHeaderStyle.Nonclickable
    };
    private readonly FlowLayoutPanel commands = Row();
    private readonly FlowLayoutPanel settings = Row();
    private readonly Button toggle, verify, probe, configure, refresh, removeSource, rename, delete, copy, measure, fastest, refreshAll;
    private readonly Label setup = new() { AutoSize = true, UseMnemonic = false, Margin = new(0, 3, 0, 6) };
    private readonly ToolStripMenuItem backend = new(), forget = new();
    private Catalog catalog;
    private Connection? session;
    private CancellationTokenSource? active;
    private bool closing;
    private SavedProfile? Selected => list.SelectedItems.Count == 1 ? (SavedProfile?)list.SelectedItems[0].Tag : null;

    public MainWindow(ProtectedStore store, SystemProxy proxy, string folder)
    {
        this.store = store;
        this.proxy = proxy;
        this.folder = folder;
        preferences = store.Read<Preferences>(SettingsFile) ?? new();
        Language = preferences.Language;
        catalog = store.Read<Catalog>(DataFile) ?? new();
        Text = "Rayline";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(1020, 640);
        MinimumSize = new(780, 560);
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new(16),
            ColumnCount = 1,
            RowCount = 9
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < layout.RowCount; i++)
            layout.RowStyles.Add(i == 5 ? new(SizeType.Percent, 100) : new(SizeType.AutoSize));
        Controls.Add(layout);

        var top = Row();
        toggle = ActionButton(top, "", "", Toggle);
        verify = ActionButton(top, "Проверить туннель", "Verify tunnel", VerifyTunnel);
        probe = ActionButton(top, "TCP профиля", "Profile TCP", ProbePrimary);
        configure = ActionButton(top, "Настройки…", "Settings…", EditPreferences);
        ActionButton(top, "Журнал…", "Log…", ShowLog);
        top.Controls.Add(status);
        layout.Controls.Add(top);
        layout.Controls.Add(setup);
        var stats = Row();
        stats.Controls.AddRange([latency, tunnel]);
        layout.Controls.Add(stats);
        var search = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        search.ColumnStyles.Add(new(SizeType.AutoSize));
        search.ColumnStyles.Add(new(SizeType.Percent, 100));
        search.Controls.Add(sourceFilter);
        search.Controls.Add(filter);
        layout.Controls.Add(search);
        layout.Controls.Add(sourceDetail);
        list.Columns.Add("", 235);
        list.Columns.Add("", 110);
        list.Columns.Add("", 210);
        list.Columns.Add("", 185);
        list.Columns.Add("TCP", 90);
        layout.Controls.Add(list);

        ActionButton(commands, "Импорт…", "Import…", () => Import(false));
        ActionButton(commands, "Вставить   Ctrl+V", "Paste   Ctrl+V", () => Import(true));
        ActionButton(commands, "QR из файла…", "QR from file…", ImportQr);
        ActionButton(commands, "QR из буфера", "Paste QR", () => ImportText(QrImage.ClipboardImage()));
        rename = ActionButton(commands, "Имя   F2", "Rename   F2", Rename);
        copy = ActionButton(commands, "Копировать ссылку", "Copy link", CopyLink);
        delete = ActionButton(commands, "Удалить", "Delete", () => Remove(false));
        measure = ActionButton(commands, "Замер TCP", "Test TCP", () => Measure(false));
        commands.SetFlowBreak(measure, true);
        refresh = ActionButton(commands, "Обновить подписку", "Refresh source", RefreshSource);
        refreshAll = ActionButton(commands, "Обновить все", "Refresh all", RefreshAll);
        fastest = ActionButton(commands, "Выбрать быстрый", "Select fastest", () => Measure(true));
        removeSource = ActionButton(commands, "Удалить подписку", "Delete source", () => Remove(true));
        layout.Controls.Add(commands);

        var binaries = new ContextMenuStrip();
        backend.Click += (_, _) => Run(SelectBackend);
        var install = new ToolStripMenuItem();
        install.Click += (_, _) => Run(InstallBackend);
        forget.Click += (_, _) => Run(ForgetBackend);
        binaries.Items.AddRange([backend, install, forget]);
        var select = ActionButton(settings, "sing-box ▾", "sing-box ▾", () => binaries.Show(Cursor.Position));
        select.ContextMenuStrip = binaries;
        Disposed += (_, _) => binaries.Dispose();
        ActionButton(settings, "Восстановить прокси", "Recover proxy", RecoverProxy);
        settings.Controls.Add(useProxy);
        layout.Controls.Add(settings);
        var footer = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
        layout.Controls.Add(footer);

        var menu = new ContextMenuStrip();
        var show = menu.Items.Add("", null, (_, _) => Reveal());
        menu.Items.Add(trayToggle);
        trayToggle.Click += (_, _) => { if (Enabled) Run(Toggle); };
        var quit = menu.Items.Add("", null, (_, _) => Close());
        translate.Add(() =>
        {
            filter.PlaceholderText = T("Поиск по названию, серверу или источнику   Ctrl+F", "Find a profile, server or source   Ctrl+F");
            list.Columns[0].Text = T("Профиль", "Profile");
            list.Columns[1].Text = T("Протокол", "Protocol");
            list.Columns[2].Text = T("Сервер", "Server");
            list.Columns[3].Text = T("Источник", "Source");
            show.Text = T("Показать Rayline", "Show Rayline");
            quit.Text = T("Выйти", "Quit");
            useProxy.Text = T("Прокси Windows для HTTP и HTTPS", "Windows HTTP and HTTPS proxy");
            install.Text = T("Загрузить с GitHub…", "Download from GitHub…") + "  " + BackendDownload.Version;
            forget.Text = T("Забыть выбор", "Clear selection");
            footer.Text = T("Локальный HTTP/SOCKS5 · 127.0.0.1:10808   Только приложения с настроенным прокси.",
                            "Local HTTP/SOCKS5 · 127.0.0.1:10808   Only proxy-aware applications are covered.");
        });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Reveal();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        filter.TextChanged += (_, _) => Populate(rebuildSources: false);
        sourceFilter.SelectedIndexChanged += (_, _) => Populate(rebuildSources: false);
        list.SelectedIndexChanged += (_, _) =>
        {
            if (populating) return;
            DescribeSource();
            UpdateActions();
        };
        layout.SizeChanged += (_, _) =>
        {
            int width = Math.Max(280, layout.ClientSize.Width - layout.Padding.Horizontal - 24);
            sourceDetail.MaximumSize = status.MaximumSize = setup.MaximumSize = new(width, 0);
        };
        list.DoubleClick += (_, _) => { if (session == null && Selected != null) Run(Toggle); };
        monitor.Tick += (_, _) => CheckConnection();
        proxyMonitor.Tick += (_, _) => Run(CheckProxy);
        refreshTimer.Tick += (_, _) => RefreshDue();
        Shown += (_, _) => Run(Startup);
        windowIcon = Icon.ExtractIcon(Application.ExecutablePath, 0, SystemInformation.IconSize.Width);
        trayIcon = Icon.ExtractIcon(Application.ExecutablePath, 0, SystemInformation.SmallIconSize.Width);
        Icon = windowIcon ?? SystemIcons.Application;
        tray.Icon = trayIcon ?? Icon;
        tray.Visible = true;
        ApplyAppearance();
    }

    private static FlowLayoutPanel Row() => new()
    {
        AutoSize = true,
        Dock = DockStyle.Fill,
        Padding = Padding.Empty,
        Margin = Padding.Empty
    };

    private Button ActionButton(Control row, string ru, string en, Action action)
    {
        var button = new Button { AutoSize = true, Padding = new(5, 2, 5, 2), UseVisualStyleBackColor = true };
        translate.Add(() => button.Text = T(ru, en));
        button.Click += (_, _) => Run(action);
        row.Controls.Add(button);
        return button;
    }

    private void ApplyAppearance()
    {
        Language = preferences.Language;
        foreach (var update in translate) update();
        ThemeManager.Apply(this, preferences.Theme);
        if (active == null)
            status.Text = session?.GuardActive == true ? GuardMessage : monitor.Enabled ? ConnectedText
                : T("Отключено", "Disconnected");
    }

    private void Startup()
    {
        log.Add(LogEvent.Started);
        Populate();
        list.Focus();
        refreshTimer.Start();
        if (!TryRestore(automatic: true)) return;
        if (preferences.AutoConnect && catalog.Backend != null && catalog.StartupEntry is { } entry)
            Connect(entry, automatic: true);
        else if (catalog.Backend == null)
            status.Text = T("Выберите или загрузите sing-box", "Select or download sing-box");
        else if (preferences.AutoConnect)
            status.Text = T("Для автоподключения выберите профиль вручную", "Choose a profile for auto-connect");
        RefreshDue();
    }

    private void Reveal()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void UpdateActions()
    {
        bool idle = active == null && session == null;
        settings.Enabled = idle;
        configure.Enabled = active == null;
        foreach (Control command in commands.Controls) command.Enabled = idle;
        filter.Enabled = list.Enabled = sourceFilter.Enabled = active == null;
        copy.Enabled = active == null && Selected != null;
        delete.Enabled = rename.Enabled = idle && Selected != null;
        string? source = CurrentSource;
        removeSource.Enabled = refresh.Enabled = idle && !string.IsNullOrEmpty(source);
        fastest.Enabled = refresh.Enabled && catalog.Profiles.Any(p => p.Source == source);
        refreshAll.Enabled = idle && (catalog.History.Count > 0 || catalog.Profiles.Any(p => p.Source != null));
        forget.Enabled = catalog.Backend != null;
        verify.Enabled = active == null && monitor.Enabled && !checkingTunnel;
        probe.Enabled = active == null && monitor.Enabled && !preferences.AutoLatency && !checkingLatency;
        measure.Enabled = idle && list.Items.Count != 0;
        toggle.Enabled = trayToggle.Enabled = !idle || Selected != null && !recoveryFailed;
        toggle.Text = trayToggle.Text = active != null ? T("Отменить", "Cancel")
            : session != null ? T("Отключить", "Disconnect") : T("Подключить", "Connect");
        backend.Text = catalog.Backend == null ? T("Выбрать sing-box.exe…", "Select sing-box.exe…")
                                              : T("Заменить sing-box.exe…", "Change sing-box.exe…");
        bool needBackend = catalog.Backend == null;
        bool needProfile = catalog.Profiles.Length == 0;
        setup.Visible = recoveryFailed || needBackend || needProfile;
        setup.Text = recoveryFailed
            ? T("Не удалось восстановить прокси Windows. Нажмите «Восстановить прокси». Снимок сохранён.",
                "Windows proxy recovery failed. Choose Recover proxy to retry. The snapshot is retained.")
            : (needBackend ? T("1. Выберите или загрузите sing-box", "1. Select or download sing-box") : "✓ sing-box")
              + "      " + (needProfile ? T("2. Импортируйте ссылку, QR или подписку", "2. Import a link, QR or subscription")
                                       : T("✓ Профиль", "✓ Profile"));
        tray.Text = "Rayline · " + (recoveryFailed ? T("Нужно восстановление", "Recovery needed")
            : session?.GuardActive == true ? "Proxy Guard" : monitor.Enabled ? T("Подключено", "Connected")
            : active != null ? T("Выполняется операция", "Working") : T("Отключено", "Disconnected"));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == (Keys.Control | Keys.F)) { filter.Focus(); filter.SelectAll(); return true; }
        if (key == Keys.Escape && active != null) { active.Cancel(); return true; }
        if (filter.Focused || session != null || active != null) return base.ProcessCmdKey(ref msg, key);
        switch (key)
        {
            case Keys.Control | Keys.V: Run(() => Import(true)); return true;
            case Keys.F2 when rename.Enabled: rename.PerformClick(); return true;
            case Keys.Delete when delete.Enabled: delete.PerformClick(); return true;
            case Keys.Enter when list.Focused && toggle.Enabled: toggle.PerformClick(); return true;
            default: return base.ProcessCmdKey(ref msg, key);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        closing = true;
        refreshTimer.Stop();
        scheduled?.Cancel();
        if (active != null && e.CloseReason == CloseReason.UserClosing)
        {
            active.Cancel();
            e.Cancel = true;
            return;
        }
        active?.Cancel();
        Run(Disconnect);
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refreshTimer.Dispose();
            proxyMonitor.Dispose();
            StopProbes();
            monitor.Dispose();
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            trayIcon?.Dispose();
            windowIcon?.Dispose();
            session?.Dispose();
        }
        base.Dispose(disposing);
    }
}
