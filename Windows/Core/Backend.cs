using System.Diagnostics;
using System.Security.Cryptography;

namespace Rayline;

internal sealed record Backend(string FileName, string Sha256, string? CronetSha256 = null)
{
    public override string ToString() => nameof(Backend);

    public static Backend Select(string path)
    {
        using var files = Open(path);
        return files.Identity;
    }

    private static FileStream OpenLocal(string path, string name)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || path.StartsWith('/')
            || !string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase)
            || new DriveInfo(path).DriveType != DriveType.Fixed)
            throw new ArgumentException("Select a local sing-box.exe.");

        for (string? part = path; part != null; part = Path.GetDirectoryName(part))
            if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Unexpected link.");
        return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private sealed class Files(Backend identity, FileStream exe, FileStream? dll) : IDisposable
    {
        public Backend Identity => identity;
        public void Dispose()
        {
            dll?.Dispose();
            exe.Dispose();
        }
    }

    private static Files Open(string path)
    {
        var exe = OpenLocal(path, "sing-box.exe");
        FileStream? dll = null;
        try
        {
            string dependency = Path.Combine(Path.GetDirectoryName(path)!, "libcronet.dll");
            try { dll = OpenLocal(dependency, "libcronet.dll"); }
            catch (FileNotFoundException) { } // Older builds are standalone.
            var identity = new Backend(path, Convert.ToHexString(SHA256.HashData(exe)),
                dll == null ? null : Convert.ToHexString(SHA256.HashData(dll)));
            return new Files(identity, exe, dll);
        }
        catch
        {
            dll?.Dispose();
            exe.Dispose();
            throw;
        }
    }

    public IDisposable Verify()
    {
        var files = Open(FileName);
        if (files.Identity == this) return files;
        files.Dispose();
        throw new CryptographicException("The selected backend changed.");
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
