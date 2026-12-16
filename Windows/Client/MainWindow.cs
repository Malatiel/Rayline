using static Rayline.Program;

namespace Rayline;

internal sealed partial class MainWindow : Form
{
    private const string DataFile = "profiles.dat";
    private readonly ProtectedStore store;
    private readonly SystemProxy proxy;
    private readonly NotifyIcon tray = new() { Text = "Rayline", Icon = SystemIcons.Application };
    private readonly ToolStripMenuItem trayToggle = new();
    private readonly System.Windows.Forms.Timer monitor = new() { Interval = 500 };
    private readonly Label status = new() { AutoSize = true, UseMnemonic = false, Margin = new(0, 6, 8, 6) };
    private readonly CheckBox useProxy = new() { AutoSize = true, Text = T("Прокси Windows для HTTP и HTTPS", "Windows HTTP and HTTPS proxy") };
    private readonly TextBox filter = new()
    {
        Dock = DockStyle.Fill,
        PlaceholderText = T("Поиск по названию, серверу или источнику   Ctrl+F", "Find a profile, server or source   Ctrl+F")
    };
    private readonly ListView list = new()
    {
        Dock = DockStyle.Fill,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = false,
        View = View.Details,
        HeaderStyle = ColumnHeaderStyle.Nonclickable
    };
    private readonly FlowLayoutPanel commands = Row();
    private readonly FlowLayoutPanel settings = Row();
    private readonly Button toggle, backend, refresh, removeSource, rename, delete, copy, measure;
    private Catalog catalog;
    private ProxySession? session;
    private CancellationTokenSource? active;
    private bool closing;
    private SavedProfile? Selected => list.SelectedItems.Count == 1 ? (SavedProfile?)list.SelectedItems[0].Tag : null;

    public MainWindow(ProtectedStore store, SystemProxy proxy)
    {
        this.store = store;
        this.proxy = proxy;
        catalog = store.Read<Catalog>(DataFile) ?? new();
        Text = "Rayline";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(900, 520);
        MinimumSize = new(740, 430);
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new(16),
            ColumnCount = 1,
            RowCount = 6
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < layout.RowCount; i++)
            layout.RowStyles.Add(i == 2 ? new(SizeType.Percent, 100) : new(SizeType.AutoSize));
        Controls.Add(layout);

        var top = Row();
        toggle = ActionButton(top, "", Toggle);
        top.Controls.Add(status);
        layout.Controls.Add(top);
        layout.Controls.Add(filter);
        list.Columns.Add(T("Профиль", "Profile"), 235);
        list.Columns.Add(T("Протокол", "Protocol"), 110);
        list.Columns.Add(T("Сервер", "Server"), 210);
        list.Columns.Add(T("Источник", "Source"), 185);
        list.Columns.Add("TCP", 90);
        layout.Controls.Add(list);

        ActionButton(commands, T("Импорт   Ctrl+V", "Import   Ctrl+V"), () => Import(false));
        rename = ActionButton(commands, T("Имя   F2", "Rename   F2"), Rename);
        copy = ActionButton(commands, T("Копировать ссылку", "Copy link"), CopyLink);
        delete = ActionButton(commands, T("Удалить", "Delete"), () => Remove(false));
        refresh = ActionButton(commands, T("Обновить подписку", "Refresh source"), RefreshSource);
        removeSource = ActionButton(commands, T("Удалить подписку", "Delete source"), () => Remove(true));
        measure = ActionButton(commands, T("Замер TCP", "Test TCP"), Measure);
        layout.Controls.Add(commands);
        backend = ActionButton(settings, "", SelectBackend);
        settings.Controls.Add(useProxy);
        layout.Controls.Add(settings);
        layout.Controls.Add(new Label
        {
            Text = T("Локальный HTTP/SOCKS5 · 127.0.0.1:10808   Только приложения с настроенным прокси.",
                     "Local HTTP/SOCKS5 · 127.0.0.1:10808   Only proxy-aware applications are covered."),
            AutoSize = true,
            ForeColor = SystemColors.GrayText
        });

        var menu = new ContextMenuStrip();
        menu.Items.Add(T("Показать Rayline", "Show Rayline"), null, (_, _) => Reveal());
        menu.Items.Add(trayToggle);
        trayToggle.Click += (_, _) => Run(Toggle);
        menu.Items.Add(T("Выйти", "Quit"), null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Reveal();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        filter.TextChanged += (_, _) => Populate();
        list.SelectedIndexChanged += (_, _) => UpdateActions();
        list.DoubleClick += (_, _) => { if (session == null && Selected != null) Run(Toggle); };
        monitor.Tick += (_, _) =>
        {
            if (session?.HasExited == true)
                Run(() =>
                {
                    Disconnect();
                    Reveal();
                    status.Text = T("Процесс sing-box завершился", "sing-box exited");
                });
        };
        Shown += (_, _) => { Populate(); list.Focus(); };
        tray.Visible = true;
        status.Text = T("Отключено", "Disconnected");
    }

    private static FlowLayoutPanel Row() => new()
    {
        AutoSize = true,
        Dock = DockStyle.Fill,
        Padding = Padding.Empty,
        Margin = Padding.Empty
    };

    private Button ActionButton(Control row, string label, Action action)
    {
        var button = new Button { AutoSize = true, Text = label, Padding = new(5, 2, 5, 2), UseVisualStyleBackColor = true };
        button.Click += (_, _) => Run(action);
        row.Controls.Add(button);
        return button;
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
        commands.Enabled = settings.Enabled = idle;
        filter.Enabled = list.Enabled = active == null;
        copy.Enabled = delete.Enabled = rename.Enabled = Selected != null;
        removeSource.Enabled = refresh.Enabled = Selected?.Source != null;
        measure.Enabled = list.Items.Count != 0;
        toggle.Enabled = trayToggle.Enabled = !idle || Selected != null;
        toggle.Text = trayToggle.Text = active != null ? T("Отменить", "Cancel")
            : session != null ? T("Отключить", "Disconnect") : T("Подключить", "Connect");
        backend.Text = catalog.Backend == null ? T("Выбрать sing-box.exe…", "Select sing-box.exe…")
                                              : T("Заменить sing-box.exe…", "Change sing-box.exe…");
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == (Keys.Control | Keys.F)) { filter.Focus(); filter.SelectAll(); return true; }
        if (key == Keys.Escape && active != null) { active.Cancel(); return true; }
        if (filter.Focused || !commands.Enabled) return base.ProcessCmdKey(ref msg, key);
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
        if (active != null && e.CloseReason == CloseReason.UserClosing)
        {
            closing = true;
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
            monitor.Dispose();
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            session?.Dispose();
        }
        base.Dispose(disposing);
    }
}
