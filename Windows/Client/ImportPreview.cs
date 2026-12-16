using static Rayline.Program;

namespace Rayline;

internal sealed class ImportPreview : Form
{
    private readonly TextBox alias = new() { Dock = DockStyle.Top, MaxLength = 100 };
    public string Alias => alias.Text.Trim();
    public bool ConnectOnce => DialogResult == DialogResult.Yes;

    public ImportPreview(ProfileDraft draft, AppTheme theme)
    {
        Text = T("Проверка импорта", "Review import");
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(680, 390);
        MinimumSize = new(560, 340);
        Padding = new(12);
        ShowInTaskbar = false;
        bool single = draft.Profiles.Length == 1;
        var summary = new Label
        {
            Dock = DockStyle.Top,
            Height = 32,
            Text = T($"Профилей {draft.Profiles.Length} · дубликатов {draft.Duplicates} · ошибок {draft.Invalid}",
                     $"Profiles {draft.Profiles.Length} · duplicates {draft.Duplicates} · invalid {draft.Invalid}")
        };
        var entries = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        entries.Columns.Add(T("Протокол", "Protocol"), 110);
        entries.Columns.Add(T("Сервер", "Server"), 210);
        entries.Columns.Add(T("Защита", "Security"), 150);
        entries.Columns.Add("SNI", 170);
        foreach (var p in draft.Profiles)
        {
            string tls = p.AllowInsecure ? T("Без проверки TLS", "TLS unchecked") : p.Security;
            entries.Items.Add(new ListViewItem([p.Protocol, p.Endpoint, tls, p.Sni]));
        }
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = single ? 126 : 94, Padding = new(0, 8, 0, 0) };
        var note = new Label
        {
            Dock = DockStyle.Fill,
            Padding = new(0, 6, 0, 0),
            Text = single ? T("Можно подключиться один раз без сохранения профиля.",
                              "You can connect once without saving this profile.")
                          : T("Сохранятся только новые профили из списка.", "Only new profiles from this list will be saved.")
        };
        if (draft.Invalid != 0)
            note.Text = T("Ошибочные ссылки будут пропущены. Проверьте список перед сохранением.",
                          "Invalid links will be skipped. Review the list before saving.");
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { AutoSize = true, Text = T("Отмена", "Cancel"), DialogResult = DialogResult.Cancel };
        var save = new Button { AutoSize = true, Text = T("Сохранить", "Save"), DialogResult = DialogResult.OK };
        var once = new Button
        {
            AutoSize = true,
            Visible = single,
            Text = T("Подключиться один раз", "Connect once"),
            DialogResult = DialogResult.Yes
        };
        actions.Controls.AddRange([cancel, save, once]);
        bottom.Controls.Add(note);
        if (single)
        {
            alias.PlaceholderText = T("Имя профиля (необязательно)", "Profile name (optional)");
            bottom.Controls.Add(alias);
        }
        bottom.Controls.Add(actions);
        Controls.Add(entries);
        Controls.Add(bottom);
        Controls.Add(summary);
        CancelButton = cancel;
        ThemeManager.Apply(this, theme);
    }
}
