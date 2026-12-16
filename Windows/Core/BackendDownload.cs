using System.IO.Compression;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Rayline;

internal static class BackendDownload
{
    public const string Version = "1.14.9";
    internal const string Folder = $"sing-box-{Version}-windows-amd64";
    private const string Url = $"https://github.com/SagerNet/sing-box/releases/download/v{Version}/{Folder}.zip";

    internal sealed record Asset(int Size, string Sha256);
    internal sealed record Release(Asset Archive, Asset Exe, Asset Dll, Asset License);

    private static readonly Release Pinned = new(
        new(33_253_213, "51FE912F6B357ACA1863A747E9E521603C922FDC1557EECBEF5F1271186C76F1"),
        new(82_610_688, "3B05BED4DCBFCAF2CEA3DE786486D8BCC0354582B104A31DB67C3A7C27FF9B2C"),
        new(9_901_056, "605AF9EFEB8DAEAB3926F6C3F34E0F075EDF31645E2952BE2E2A5DCA13A97FC2"),
        new(808, "BB3805862B583AEE73AD6F7805EC634747A37257A637A3069857843F05EA589C"));

    public static Task<Backend> Install(string directory, CancellationToken cancellation) =>
        Install(directory, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, Pinned, cancellation);

    internal static async Task<Backend> Install(
        string directory, HttpMessageHandler handler, Release release, CancellationToken cancellation)
    {
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        token.ThrowIfCancellationRequested();
        CheckDirectory(directory);

        using var first = await client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        Uri? redirect = null;
        if (first.StatusCode == HttpStatusCode.Found)
        {
            redirect = first.Headers.Location;
            if (redirect is not
                {
                    IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo: "",
                    Host: "release-assets.githubusercontent.com", Fragment: ""
                })
                throw new HttpRequestException("Unexpected release redirect.");
        }
        using var second = redirect == null ? null : await client.GetAsync(redirect, HttpCompletionOption.ResponseHeadersRead, token);
        var response = second ?? first;
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("Release unavailable.");
        var headers = response.Content.Headers;
        if (headers.Contains("Content-Range") || headers.ContentLength is long length && length != release.Archive.Size)
            throw new InvalidDataException();

        using var buffer = new MemoryStream(release.Archive.Size);
        await using var body = await response.Content.ReadAsStreamAsync(token);
        await CopyVerified(body, buffer, release.Archive, token);
        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        var files = new Dictionary<string, Asset>
        {
            ["LICENSE"] = release.License,
            ["libcronet.dll"] = release.Dll,
            ["sing-box.exe"] = release.Exe
        };
        // The pinned ZIP contains exactly these regular files, all with zero
        // external attributes. No archive path is used as a filesystem path.
        if (zip.Entries.Count != files.Count) throw new InvalidDataException();
        foreach (var (name, asset) in files)
        {
            var entry = zip.GetEntry($"{Folder}/{name}");
            if (entry is not { ExternalAttributes: 0 } || entry.Length != asset.Size)
                throw new InvalidDataException();
        }

        token.ThrowIfCancellationRequested();
        string folder = CreatePrivateDirectory(directory);
        var created = new List<string>();
        try
        {
            foreach (var (name, asset) in files)
            {
                string path = Path.Combine(folder, name);
                using var input = zip.GetEntry($"{Folder}/{name}")!.Open();
                await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                                        81920, FileOptions.Asynchronous);
                created.Add(path);
                await CopyVerified(input, output, asset, token);
                output.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            return new Backend(Path.Combine(folder, "sing-box.exe"), release.Exe.Sha256, release.Dll.Sha256);
        }
        catch
        {
            CheckDirectory(folder);
            foreach (string file in created) File.Delete(file);
            Directory.Delete(folder);
            throw;
        }
    }

    private static async Task CopyVerified(Stream input, Stream output, Asset asset, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        int remaining = asset.Size;
        int read;
        while ((read = await input.ReadAsync(buffer, token)) != 0)
        {
            if (read > remaining) throw new InvalidDataException();
            remaining -= read;
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token);
        }
        if (remaining != 0) throw new InvalidDataException();
        if (Convert.ToHexString(hash.GetHashAndReset()) != asset.Sha256)
            throw new CryptographicException("Release checksum mismatch.");
    }

    private static string CreatePrivateDirectory(string directory)
    {
        CheckDirectory(directory);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException();
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        string path = Path.Combine(directory, $"{Folder}-{Guid.NewGuid():N}");
        if (Path.Exists(path)) throw new IOException("Installation directory already exists.");
        var folder = security.CreateDirectory(path);
        CheckDirectory(path);
        var actual = folder.GetAccessControl();
        if (!actual.AreAccessRulesProtected || !user.Equals(actual.GetOwner(typeof(SecurityIdentifier))))
            throw new UnauthorizedAccessException();
        foreach (FileSystemAccessRule rule in actual.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (!user.Equals(rule.IdentityReference)) throw new UnauthorizedAccessException();
        return path;
    }

    private static void CheckDirectory(string directory)
    {
        if (!Path.IsPathFullyQualified(directory) || directory.StartsWith('\\') || directory.StartsWith('/')
            || new DriveInfo(directory).DriveType != DriveType.Fixed)
            throw new ArgumentException("Expected a local installation directory.");
        for (DirectoryInfo? folder = new(directory); folder != null; folder = folder.Parent)
            if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked installation directory.");
    }
}
