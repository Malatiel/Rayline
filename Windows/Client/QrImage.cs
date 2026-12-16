using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using static Rayline.Program;

namespace Rayline;

internal static class QrImage
{
    public static string ClipboardImage()
    {
        try
        {
            using var image = Clipboard.GetImage();
            return image is Bitmap bitmap ? Decode(bitmap) : throw new FormatException();
        }
        catch (Exception ex) when (ImageError(ex)) { throw new FormatException("Invalid clipboard QR image."); }
    }

    public static string FromFile(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || path.StartsWith('/') ||
                Path.GetFileName(path).Contains(':') || new DriveInfo(path).DriveType is not (DriveType.Fixed or DriveType.Removable))
                throw new FormatException();
            for (string? part = path; part != null; part = Path.GetDirectoryName(part))
                if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) throw new FormatException();

            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            long length = file.Length;
            if (length is < 2 or > QrImport.MaxFileBytes) throw new FormatException();
            var bytes = new byte[(int)length];
            try
            {
                file.ReadExactly(bytes);
                var size = QrImport.ImageSize(bytes, Path.GetExtension(path));
                using var stream = new MemoryStream(bytes, writable: false);
                using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
                if (image is not Bitmap bitmap || size != (bitmap.Width, bitmap.Height)) throw new FormatException();
                return Decode(bitmap);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception ex) when (ImageError(ex)) { throw new FormatException("Invalid QR image file."); }
    }

    private static string Decode(Bitmap image)
    {
        int width = image.Width, height = image.Height;
        QrImport.CheckSize(width, height);
        var pixels = new byte[width * height * 4];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            // GDI+ stores 32-bit ARGB as BGRA bytes on Windows. Flatten transparent pixels onto white.
            using (var buffer = new Bitmap(width, height, width * 4, PixelFormat.Format32bppArgb, pin.AddrOfPinnedObject()))
            using (var graphics = Graphics.FromImage(buffer))
            {
                graphics.Clear(Color.White);
                graphics.DrawImage(image, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
            }
            return QrImport.Read(pixels, width, height);
        }
        finally
        {
            pin.Free();
            CryptographicOperations.ZeroMemory(pixels);
        }
    }

    // GDI+ also reports malformed images as OutOfMemoryException.
    private static bool ImageError(Exception ex) => IsClientError(ex) ||
        ex is OutOfMemoryException or SecurityException or OverflowException or ThreadStateException;
}
