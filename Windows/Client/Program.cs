using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Rayline;

internal static class Program
{
    internal static AppLanguage Language { get; set; }
    internal static string T(string ru, string en) => Language switch
    {
        AppLanguage.Russian => ru,
        AppLanguage.English => en,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? ru : en
    };

    // Never pass exception messages to a log or dialog. They can contain a
    // provider URL, credentials, the proxy server or a local path.
    internal static bool IsClientError(Exception ex) => ex is IOException or InvalidDataException
        or UnauthorizedAccessException or CryptographicException or JsonException or Win32Exception
        or ArgumentException or FormatException or InvalidOperationException or OperationCanceledException
        or HttpRequestException or ExternalException or AggregateException or NotSupportedException
        or System.Security.SecurityException;

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rayline");
        try
        {
            Directory.CreateDirectory(folder);
            if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            using var instance = File.Open(Path.Combine(folder, "session.lock"), FileMode.OpenOrCreate,
                                           FileAccess.ReadWrite, FileShare.None);
            var store = new ProtectedStore(folder);
            var proxy = new SystemProxy(store);
            try
            {
                proxy.Restore();
                using var window = new MainWindow(store, proxy, folder);
                Application.Run(window);
            }
            finally { proxy.Restore(); }
        }
        catch (Exception ex) when (IsClientError(ex))
        {
            MessageBox.Show(T("Проверьте, не запущен ли Rayline, доступны ли локальные данные и восстановлен ли прокси Windows. Файлы восстановления удалять не нужно.",
                              "Check for another Rayline instance, access to local data and Windows proxy recovery. Keep the recovery file."),
                            "Rayline", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
