using System.Text.Json;
using static Rayline.Program;

namespace Rayline;

internal static class PreferencesTests
{
    public static void Run()
    {
        var defaults = new Preferences();
        Require(defaults.AutoReconnect && defaults.Notifications, "Local notifications and reconnection defaults");
        Require(!defaults.AutoConnect && !defaults.UseSystemProxy && !defaults.Failover && !defaults.ProxyGuard
                && !defaults.AutoRefresh && !defaults.VerifyTunnel && !defaults.AutoLatency && !defaults.ProbeOnRefresh,
                "Network opt-in defaults");
        Require(defaults.Theme == AppTheme.System && defaults.Language == AppLanguage.System, "System appearance");
        Require(JsonSerializer.Deserialize<Preferences>("{}") == defaults, "New preferences need safe defaults");
        var custom = defaults with
        {
            Theme = AppTheme.Dark,
            Language = AppLanguage.Russian,
            Notifications = false,
            AutoConnect = true,
            UseSystemProxy = true,
            VerifyTunnel = true
        };
        Require(JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(custom)) == custom,
            "Preference round trip");
        CheckLoginItem();
        CheckLog(custom);
        CheckDiagnosticSnapshot(custom);
    }

    private static void CheckLoginItem()
    {
        const string app = @"X:\Sample Apps\Rayline.exe";
        string command = LoginItem.Command(app);
        Require(command == $"\"{app}\"", "Quote the executable path without arguments");
        Reject<ArgumentException>(() => LoginItem.Command("Rayline.exe"));
        Reject<ArgumentException>(() => LoginItem.Command(@"X:\Sample\another.exe"));
        Reject<ArgumentException>(() => LoginItem.Command("X:\\foo\"\\Rayline.exe"));
        Reject<ArgumentException>(() => LoginItem.Command(@"X:\" + new string('a', 250) + @"\Rayline.exe"));
        Reject<ArgumentException>(() => LoginItem.Command(@"\\example.invalid\test\Rayline.exe"));
        string? value = null;
        int writes = 0;
        var item = new LoginItem(command, () => value, next => { writes++; value = next; });
        Require(!item.Enabled, "Absent login item");
        item.Enabled = true;
        item.Enabled = true;
        Require(item.Enabled && value == command && writes == 1, "Idempotent registration");
        item.Enabled = false;
        Require(value == null && writes == 2, "Remove only the owned entry");
        foreach (var other in new[] { command + " --unrelated", LoginItem.Command(@"X:\Other\Rayline.exe") })
        {
            value = other;
            Reject<InvalidOperationException>(() => item.Enabled = false);
            Reject<InvalidOperationException>(() => item.Enabled = true);
            Require(value == other && writes == 2, "Leave foreign entries untouched");
        }
        value = null;
        var denied = new LoginItem(command, () => value, _ => { });
        Reject<IOException>(() => denied.Enabled = true);
    }

    private static void CheckLog(Preferences preferences)
    {
        var log = new EventLog(() => DateTimeOffset.UnixEpoch);
        Reject<ArgumentOutOfRangeException>(() => log.Add((LogEvent)999));
        log.Add(LogEvent.Started);
        for (int i = 0; i < 298; i++) log.Add(LogEvent.Connected);
        log.Add(LogEvent.Reconnecting);
        long full = log.Revision;
        log.Add(LogEvent.TunnelFailed);
        Require(log.Revision != full, "A full log still signals new events");
        var all = log.Entries();
        Require(all.Length == 300 && all[0].Event == LogEvent.Connected, "Keep the last 300 events");
        Require(log.Entries(LogLevel.Warning).Single().Event == LogEvent.Reconnecting, "Warning filter");
        Require(log.Entries(LogLevel.Error).Single().Event == LogEvent.TunnelFailed, "Error filter");
        string report = log.Diagnostics(preferences, LogLevel.Error);
        Require(report.Contains("TunnelFailed") && !report.Contains("Reconnecting") && !report.Contains("Connected"),
            "Only export displayed severity");
        Require(!report.Contains("://") && !report.Contains('\\') && !report.Contains('@'), "No paths or endpoints");
        long beforeClear = log.Revision;
        log.Clear();
        Require(log.Revision != beforeClear, "An open log must observe clearing");
        Require(log.Entries().Length == 0 && !log.Diagnostics(preferences).Contains("TunnelFailed"),
            "Clear memory and diagnostics");
    }

    private static void CheckDiagnosticSnapshot(Preferences preferences)
    {
        var log = new EventLog(() => DateTimeOffset.UnixEpoch);
        log.Add(LogEvent.TunnelVerified);
        log.Add(LogEvent.TunnelFailed);
        log.Add(LogEvent.ConnectionFailed);
        static string Display(LogEntry entry) => entry.Event switch
        {
            LogEvent.TunnelVerified => "Туннель проверен",
            LogEvent.TunnelFailed => "Ошибка проверки туннеля",
            _ => "Ошибка подключения"
        };
        var visible = log.Entries(LogLevel.Error, "  ТУННЕЛ  ", Display);
        Require(visible.Single().Event == LogEvent.TunnelFailed, "Apply search and severity together");
        log.Add(LogEvent.TunnelFailed);

        var profile = ProxyProfile.Parse("trojan://synthetic@node.example:443?security=tls&type=ws&path=%2Fhidden#PrivateName");
        var context = new DiagnosticContext(true, true, false, profile);
        string report = log.Diagnostics(preferences, visible, context);
        Require(report.Contains("SystemMode=False") && report.Contains("StartupProxy=True"),
            "Separate current proxy mode from the saved startup setting");
        Require(report.Contains("GeneratedUtc=1970-01-01") && report.Contains("BackendSelected=True")
                && report.Contains("Connected=True") && report.Contains("GuardActive=False"),
            "Include safe runtime state and generation time");
        Require(report.Contains("PrimaryProtocol=trojan") && report.Contains("Security=tls") && report.Contains("Transport=ws"),
            "Only include allowlisted profile metadata");
        Require(report.Contains("Events=1") && report.Contains("TunnelFailed")
                && !report.Contains("ConnectionFailed") && !report.Contains("TunnelVerified"),
            "Export only the selected snapshot, even after newer events arrive");
        foreach (string value in new[] { "synthetic", "node.example", ":443", "hidden", "PrivateName", "ТУННЕЛ", "://" })
            Require(!report.Contains(value), "Private profile and search data must not enter diagnostics");

        var none = log.Entries(null, "unrelated search", Display);
        string empty = log.Diagnostics(preferences, none, new DiagnosticContext(false, false, true, null));
        Require(empty.Contains("Events=0") && !empty.Contains("PrimaryProtocol") && !empty.Contains("unrelated search"),
            "No matching events must not expose the unfiltered log or the search term");
    }
}
