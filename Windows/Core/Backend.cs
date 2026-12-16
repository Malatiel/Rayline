using System.Diagnostics;
using System.Security.Cryptography;

namespace Rayline;

internal sealed record Backend(string FileName, string Sha256)
{
    public override string ToString() => nameof(Backend);

    public static Backend Select(string path)
    {
        using var file = OpenLocal(path);
        return new Backend(path, Convert.ToHexString(SHA256.HashData(file)));
    }

    private static FileStream OpenLocal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || path.StartsWith('/')
            || !string.Equals(Path.GetFileName(path), "sing-box.exe", StringComparison.OrdinalIgnoreCase)
            || new DriveInfo(path).DriveType != DriveType.Fixed)
            throw new ArgumentException("Select a local sing-box.exe.");

        for (string? part = path; part != null; part = Path.GetDirectoryName(part))
            if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Unexpected link.");
        return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    public FileStream Verify()
    {
        var file = OpenLocal(FileName);
        try
        {
            if (Convert.ToHexString(SHA256.HashData(file)) != Sha256)
                throw new CryptographicException("The selected executable changed.");
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public ProcessStartInfo StartInfo() => new(FileName)
    {
        WorkingDirectory = Path.GetDirectoryName(FileName)!,
        UseShellExecute = false,
        CreateNoWindow = true,
        ArgumentList = { "run", "-c", "stdin" },
        RedirectStandardInput = true,
        StandardInputEncoding = new System.Text.UTF8Encoding(false),
        RedirectStandardError = true,
        RedirectStandardOutput = true
    };
}
