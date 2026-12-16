using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rayline;

internal sealed class ProtectedStore(string directory)
{
    public T? Read<T>(string name) where T : class
    {
        byte[] ciphertext;
        try { ciphertext = File.ReadAllBytes(Location(name)); }
        catch (FileNotFoundException) { return null; }
        byte[] data = ProtectedData.Unprotect(ciphertext, Encoding.UTF8.GetBytes(name), DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<T>(data) ?? throw new InvalidDataException(); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    public void Write<T>(string name, T value) where T : class
    {
        string destination = Location(name);
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(value);
        byte[] ciphertext;
        try { ciphertext = ProtectedData.Protect(data, Encoding.UTF8.GetBytes(name), DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(data); }

        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                output.Write(ciphertext);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public void Delete(string name) => File.Delete(Location(name));

    private string Location(string name)
    {
        if (name is "" or "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Expected a file name.", nameof(name));
        return Path.Combine(directory, name);
    }
}
