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
                && !defaults.AutoRefresh && !defaults.VerifyTunnel && !defaults.AutoLatency, "Network opt-in defaults");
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
        log.Add(LogEvent.TunnelFailed);
        var all = log.Entries();
        Require(all.Length == 300 && all[0].Event == LogEvent.Connected, "Keep the last 300 events");
        Require(log.Entries(LogLevel.Warning).Single().Event == LogEvent.Reconnecting, "Warning filter");
        Require(log.Entries(LogLevel.Error).Single().Event == LogEvent.TunnelFailed, "Error filter");
        string report = log.Diagnostics(preferences, LogLevel.Error);
        Require(report.Contains("TunnelFailed") && !report.Contains("Reconnecting") && !report.Contains("Connected"),
            "Only export displayed severity");
        Require(!report.Contains("://") && !report.Contains('\\') && !report.Contains('@'), "No paths or endpoints");
        log.Clear();
        Require(log.Entries().Length == 0 && !log.Diagnostics(preferences).Contains("TunnelFailed"),
            "Clear memory and diagnostics");
    }
}
