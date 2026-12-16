using Microsoft.Win32;

namespace Rayline;

internal sealed class LoginItem(string command, Func<string?> read, Action<string?> write)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Rayline";

    public bool Enabled
    {
        get => IsOwned(read(), command);
        set
        {
            if (Enabled == value) return;
            write(value ? command : null);
            if (Enabled != value) throw new IOException("Windows did not apply the startup setting.");
        }
    }

    public static LoginItem ForCurrentUser()
    {
        string path = Environment.ProcessPath ?? throw new InvalidOperationException();
        string expected = Command(path);
        if (new DriveInfo(path).DriveType != DriveType.Fixed) throw new IOException();
        for (string? part = path; part != null; part = Path.GetDirectoryName(part))
            if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();

        return new(expected, () =>
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return Read(key);
        }, next =>
        {
            using var key = next == null
                ? Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                : Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (key == null) throw new IOException();
            // Recheck with the writable handle before changing any value.
            if (IsOwned(Read(key), expected) == (next != null)) return;
            if (next == null) key.DeleteValue(ValueName);
            else key.SetValue(ValueName, next, RegistryValueKind.String);
        });
    }

    internal static string Command(string executable)
    {
        if (!Path.IsPathFullyQualified(executable) || executable.StartsWith('\\') || executable.StartsWith('/') ||
            executable.Contains('"') || executable.Any(char.IsControl) || executable.Length + 2 > 260 ||
            !Path.GetFileName(executable).Equals("Rayline.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected a local Rayline executable.");
        return $"\"{executable}\"";
    }

    private static bool IsOwned(string? current, string expected)
    {
        if (current == null) return false;
        if (current != expected) throw new InvalidOperationException("The startup entry belongs to another installation.");
        return true;
    }

    private static string? Read(RegistryKey? key)
    {
        if (key == null) return null;
        object absent = new();
        var current = key.GetValue(ValueName, absent, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (ReferenceEquals(current, absent)) return null;
        if (current is not string command || key.GetValueKind(ValueName) != RegistryValueKind.String)
            throw new InvalidOperationException("Unrecognized startup entry.");
        return command;
    }
}
