using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using static Rayline.BackendDownload;
using static Rayline.Program;

namespace Rayline;

internal static class BackendDownloadTests
{
    private static readonly byte[] Executable = "synthetic program text"u8.ToArray();
    private static readonly byte[] Library = "synthetic library text"u8.ToArray();
    private static readonly byte[] License = "synthetic license"u8.ToArray();

    public static async Task Run()
    {
        string directory = Directory.CreateTempSubdirectory("rayline-").FullName;
        string existing = Path.Combine(directory, "sing-box.exe");
        try
        {
            File.WriteAllText(existing, "unchanged");
            byte[] archive = Archive();
            var release = Metadata(archive);
            foreach (string redirect in new[]
            {
                "https://other.example/file", "http://release-assets.githubusercontent.com/file",
                "https://release-assets.githubusercontent.com:8443/file"
            })
                await RejectInstall<HttpRequestException>(directory, new Server(archive, redirect), release);
            await RejectInstall<InvalidDataException>(directory, new Server([.. archive, 0]), release);
            await RejectInstall<InvalidDataException>(directory, new Server(archive[..^1], streaming: true), release);
            await RejectInstall<InvalidDataException>(directory, new Server([.. archive, 0], streaming: true), release);
            await RejectInstall<OperationCanceledException>(directory, new Server(archive), release, new CancellationToken(true));
            byte[] damaged = new byte[archive.Length];
            await RejectInstall<CryptographicException>(directory, new Server(damaged), release);
            foreach (var invalid in new[]
            {
                Archive("../sing-box.exe"), Archive("libcronet.dll"),
                Archive(attributes: (int)FileAttributes.ReparsePoint), Archive(attributes: unchecked((int)0xa0000000))
            })
                await RejectInstall<InvalidDataException>(directory, new Server(invalid), Metadata(invalid));
            await RejectInstall<CryptographicException>(directory, new Server(archive),
                release with { Exe = release.Exe with { Sha256 = release.Dll.Sha256 } });
            Require(!Directory.EnumerateDirectories(directory).Any(), "No failed installations");

            var backend = await Install(directory, new Server(archive), release, default);
            string folder = Path.GetDirectoryName(backend.FileName)!;
            try
            {
                Require(File.ReadAllText(existing) == "unchanged" && Path.GetDirectoryName(folder) == directory,
                        "A fresh directory protects the user's executable");
                Require(Directory.GetFiles(folder).Length == 3 && new DirectoryInfo(folder).GetAccessControl().AreAccessRulesProtected,
                        "Complete installation in private directory");
                Require(backend.Sha256 == release.Exe.Sha256 && backend.CronetSha256 == release.Dll.Sha256,
                        "Pin both installed files");
                Require(File.ReadAllBytes(backend.FileName).SequenceEqual(Executable)
                        && File.ReadAllBytes(Path.Combine(folder, "libcronet.dll")).SequenceEqual(Library)
                        && File.ReadAllBytes(Path.Combine(folder, "LICENSE")).SequenceEqual(License), "Exact file contents");
            }
            finally
            {
                foreach (string name in new[] { "sing-box.exe", "libcronet.dll", "LICENSE" })
                    File.Delete(Path.Combine(folder, name));
                Directory.Delete(folder);
            }
        }
        finally
        {
            File.Delete(existing);
            Directory.Delete(directory);
        }
    }

    private static async Task RejectInstall<T>(string directory, Server server, Release release,
                                                CancellationToken token = default) where T : Exception
    {
        try { await Install(directory, server, release, token); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private static Release Metadata(byte[] archive)
    {
        static Asset Describe(byte[] bytes) => new(bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
        return new Release(Describe(archive), Describe(Executable), Describe(Library), Describe(License));
    }

    private static byte[] Archive(string executableName = "sing-box.exe", int attributes = 0)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] data, int flags)
            {
                var entry = zip.CreateEntry(Folder + "/" + name);
                entry.ExternalAttributes = flags;
                using var output = entry.Open();
                output.Write(data);
            }
            Add("LICENSE", License, 0);
            Add("libcronet.dll", Library, 0);
            Add(executableName, Executable, attributes);
        }
        return buffer.ToArray();
    }

    private sealed class Server(byte[] bytes, string redirect = "https://release-assets.githubusercontent.com/file",
                                bool streaming = false) : HttpMessageHandler
    {
        private int requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (++requests == 1)
            {
                var url = $"https://github.com/SagerNet/sing-box/releases/download/v{BackendDownload.Version}/{Folder}.zip";
                Require(request.RequestUri == new Uri(url), "Pinned release URL");
                var response = new HttpResponseMessage(HttpStatusCode.Found);
                response.Headers.Location = new Uri(redirect);
                return Task.FromResult(response);
            }
            Require(requests == 2 && request.RequestUri == new Uri(redirect), "Single CDN request");
            var content = new ByteArrayContent(bytes);
            if (streaming) content.Headers.ContentLength = null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
