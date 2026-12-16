using System.ComponentModel;
using System.Security;
using Microsoft.Win32;
using static Rayline.Program;

namespace Rayline;

internal sealed class PreferencesWindow : Form
{
    private Action? updateLogin;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Preferences Value { get; private set; }

    // Called after the new preferences have been saved successfully.
    public void ApplyLoginItem()
    {
        var update = updateLogin;
        updateLogin = null;
        try { update?.Invoke(); }
        catch (Exception ex) when (IsClientError(ex) || ex is SecurityException)
        {
            MessageBox.Show(T("Настройки сохранены. Не удалось изменить запись автозапуска Windows.",
                              "Settings saved. Could not update the Windows startup entry."),
                            "Rayline", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public PreferencesWindow(Preferences settings, bool inSession)
    {
        Value = settings;
        Text = T("Настройки Rayline", "Rayline settings");
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(680, 630);
        MinimumSize = new(500, 400);
        MinimizeBox = false;
        ShowInTaskbar = false;

        var body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new(16, 10, 16, 10)
        };
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new(10)
        };
        Controls.Add(body);
        Controls.Add(buttons);

        ComboBox Choice(string label, string[] items, int selected)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            row.Controls.Add(new Label { Text = label, Width = 140, Margin = new(0, 5, 6, 0) });
            var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, AccessibleName = label };
            list.Items.AddRange(items);
            list.SelectedIndex = selected >= 0 && selected < items.Length ? selected : 0;
            row.Controls.Add(list);
            body.Controls.Add(row);
            return list;
        }

        CheckBox Option(string label, bool enabled)
        {
            var box = new CheckBox { Text = label, Checked = enabled, AutoSize = true, Margin = new(3, 10, 3, 1) };
            body.Controls.Add(box);
            return box;
        }

        void Note(string label) => body.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            MaximumSize = new(590, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new(23, 0, 5, 3),
            UseMnemonic = false
        });

        var language = Choice(T("Язык", "Language"), [T("Как в Windows", "Windows default"), "Русский", "English"],
            (int)settings.Language);
        var theme = Choice(T("Тема", "Theme"), [T("Как в Windows", "Windows default"), T("Светлая", "Light"),
            T("Тёмная", "Dark")], (int)settings.Theme);

        var login = Option(T("Запускать Rayline при входе в Windows", "Start Rayline when I sign in to Windows"), false);
        LoginItem? loginItem = null;
        bool registered = false;
        try
        {
            loginItem = LoginItem.ForCurrentUser();
            login.Checked = registered = loginItem.Enabled;
        }
        catch (Exception ex) when (IsClientError(ex) || ex is SecurityException)
        {
            login.Enabled = false;
            Note(T("Автозапуск недоступен или запись принадлежит другой установке.",
                   "Startup registration is unavailable or belongs to another installation."));
        }
        var connect = Option(T("При запуске подключаться к выбранному профилю", "Connect to the selected profile on startup"),
            settings.AutoConnect);
        Note(T("При включении запоминается выбранный профиль. Затем он меняется после успешного подключения вручную.",
               "Enabling this saves the selection. A successful manual connection updates the startup profile."));
        var proxy = Option(T("При автоподключении менять прокси Windows", "Set the Windows proxy on auto-connect"),
            settings.AutoConnect && settings.UseSystemProxy);
        proxy.Enabled = connect.Checked;
        connect.CheckedChanged += (_, _) =>
        {
            proxy.Enabled = connect.Checked;
            if (!connect.Checked) proxy.Checked = false;
        };
        var reconnect = Option(T("Переподключаться при обрыве", "Reconnect after a dropped connection"), settings.AutoReconnect);
        var guard = Option(T("Proxy Guard для прокси Windows", "Proxy Guard for the Windows proxy"), settings.ProxyGuard);
        Note(T("При обрыве оставляет локальный прокси включённым. Приложения с этим прокси могут потерять доступ к сети. Остальной трафик не блокируется.",
               "Keeps the local proxy set after a drop. Apps using it may lose network access. Other traffic is not blocked."));

        var failover = Option(T("Автовыбор сервера в подписке", "Automatic server failover within a subscription"), settings.Failover);
        Note(T("Каждые 3 минуты sing-box отправляет запрос к https://www.gstatic.com/generate_204 через каждый сервер группы.",
               "Every 3 minutes sing-box requests https://www.gstatic.com/generate_204 through each server in the group."));
        var verify = Option(T("Проверять доступ через туннель", "Verify the tunnel"), settings.VerifyTunnel);
        Note(T("Проверка отправляет HEAD-запрос к https://example.com/ через прокси.",
               "Verification sends an HTTP HEAD request to https://example.com/ through the proxy."));
        var updates = Option(T("Обновлять подписки автоматически", "Refresh subscriptions automatically"), settings.AutoRefresh);
        Note(T("Rayline будет обращаться к сохранённым HTTPS-адресам подписок в фоне.",
               "Rayline will contact saved HTTPS subscription URLs in the background."));
        var latency = Option(T("Автоматически измерять задержку TCP", "Measure TCP latency automatically"), settings.AutoLatency);
        Note(T("Замеры открывают прямые TCP-соединения с серверами профилей.",
               "Measurements open direct TCP connections to profile servers."));
        var probeOnRefresh = Option(T("Проверять TCP при обновлении подписки", "Test TCP on subscription refresh"),
                                    settings.ProbeOnRefresh);
        Note(T("Все серверы обновляемой подписки увидят ваш IP, в том числе при фоновом обновлении.",
               "Every server in the source will see your IP, including during background refresh."));
        var notifications = Option(T("Показывать уведомления Windows", "Show Windows notifications"), settings.Notifications);
        if (inSession)
        {
            connect.Enabled = proxy.Enabled = reconnect.Enabled = guard.Enabled = failover.Enabled = false;
            verify.Enabled = latency.Enabled = false;
            Note(T("Отключитесь для изменения параметров текущего подключения.",
                   "Disconnect to edit the current connection options."));
        }

        var cancel = new Button { AutoSize = true, Text = T("Отмена", "Cancel"), DialogResult = DialogResult.Cancel };
        var save = new Button { AutoSize = true, Text = T("Сохранить", "Save"), Padding = new(10, 0, 10, 0) };
        buttons.Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += (_, _) =>
        {
            if (proxy.Checked && !(settings.AutoConnect && settings.UseSystemProxy) &&
                MessageBox.Show(this, T(
                    "Разрешить при каждом автоподключении временно заменять HTTP/HTTPS-прокси Windows без нового запроса? Исключения и автообнаружение сохранятся. Другой трафик может обойти прежний прокси.",
                    "Allow automatic connections to replace the Windows HTTP/HTTPS proxy without asking again? Bypass and auto-detection stay active. Other traffic may bypass your previous proxy."),
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            if (login.Enabled && loginItem is { } item && login.Checked != registered)
            {
                bool enabled = login.Checked;
                updateLogin = () => item.Enabled = enabled;
            }
            Value = settings with
            {
                Language = (AppLanguage)language.SelectedIndex,
                Theme = (AppTheme)theme.SelectedIndex,
                AutoConnect = connect.Checked,
                UseSystemProxy = connect.Checked && proxy.Checked,
                AutoReconnect = reconnect.Checked,
                ProxyGuard = guard.Checked,
                Failover = failover.Checked,
                VerifyTunnel = verify.Checked,
                AutoRefresh = updates.Checked,
                AutoLatency = latency.Checked,
                ProbeOnRefresh = probeOnRefresh.Checked,
                Notifications = notifications.Checked
            };
            DialogResult = DialogResult.OK;
        };
        ThemeManager.Apply(this, settings.Theme);
    }
}

internal static class ThemeManager
{
    public static void Apply(Control root, AppTheme theme)
    {
        bool contrast = SystemInformation.HighContrast;
        bool dark = !contrast && (theme == AppTheme.Dark || theme == AppTheme.System && UsesDarkTheme());
        var background = contrast ? SystemColors.Window : dark ? Color.FromArgb(30, 32, 38) : Color.White;
        var field = contrast ? SystemColors.Window : dark ? Color.FromArgb(45, 48, 56) : Color.WhiteSmoke;
        var text = contrast ? SystemColors.WindowText : dark ? Color.WhiteSmoke : Color.FromArgb(28, 33, 40);
        var dim = Color.FromArgb(184, 193, 205);
        void ApplyTo(Control control)
        {
            bool muted = control.ForeColor == SystemColors.GrayText || control.ForeColor == dim;
            control.ForeColor = !muted ? text : dark ? dim : SystemColors.GrayText;
            control.BackColor = control is TextBoxBase or ListView or ComboBox or Button ? field : background;
            if (control is Button button)
            {
                button.FlatStyle = contrast ? FlatStyle.System : FlatStyle.Flat;
                button.FlatAppearance.BorderColor = dark ? Color.DimGray : Color.LightGray;
            }
            foreach (Control child in control.Controls) ApplyTo(child);
        }
        ApplyTo(root);
    }

    private static bool UsesDarkTheme()
    {
        try
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return Registry.GetValue(key, "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (IsClientError(ex) || ex is SecurityException)
        {
            return SystemColors.Window.GetBrightness() < 0.5f;
        }
    }
}
