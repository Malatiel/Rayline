using System.Buffers.Binary;
using ZXing;
using FormatException = System.FormatException;

namespace Rayline;

internal static class QrImport
{
    public const int MaxFileBytes = 16 * 1024 * 1024;

    // Bound decoded memory before handing a compressed image to GDI+.
    public static (int Width, int Height) ImageSize(ReadOnlySpan<byte> data, string extension)
    {
        if (data.Length is < 2 or > MaxFileBytes) throw new FormatException();
        int width, height;
        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            if (data.Length < 33 || data[0] != 137 || !data[1..8].SequenceEqual("PNG\r\n\u001a\n"u8) ||
                BinaryPrimitives.ReadInt32BigEndian(data[8..]) != 13 || !data[12..16].SequenceEqual("IHDR"u8))
                throw new FormatException();
            width = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
            height = BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        }
        else if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                 extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            (width, height) = JpegSize(data);
        }
        else throw new FormatException();
        CheckSize(width, height);
        return (width, height);
    }

    private static (int Width, int Height) JpegSize(ReadOnlySpan<byte> data)
    {
        if (data[0] != 0xff || data[1] != 0xd8) throw new FormatException();
        int offset = 2;
        while (offset < data.Length && data[offset] == 0xff)
        {
            while (offset < data.Length && data[offset] == 0xff) offset++;
            if (offset + 3 > data.Length) throw new FormatException();
            byte marker = data[offset++];
            int length = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
            if (length < 2 || offset + length > data.Length) throw new FormatException();
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                if (length < 11 || data[offset + 2] != 8 || length != 8 + data[offset + 7] * 3)
                    throw new FormatException();
                return (BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 5)..]),
                        BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 3)..]));
            }
            // Skip metadata, comments and tables by their declared segment length.
            if (marker is not (>= 0xe0 and <= 0xef or 0xfe or 0xdb or 0xc4 or 0xdd or 0xcc))
                throw new FormatException();
            offset += length;
        }
        throw new FormatException();
    }

    public static void CheckSize(int width, int height)
    {
        if (width is < 21 or > 8192 || height is < 21 or > 8192 || width * height > 12_000_000)
            throw new FormatException("Invalid QR image dimensions.");
    }

    public static string Read(byte[] bgra, int width, int height)
    {
        CheckSize(width, height);
        if (bgra.Length != width * height * 4) throw new FormatException();
        var reader = new BarcodeReaderGeneric
        {
            Options = new() { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true, TryInverted = true }
        };
        var results = reader.DecodeMultiple(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
        if (results is not [var result] || string.IsNullOrWhiteSpace(result.Text))
            throw new FormatException("Expected one QR code.");
        return result.Text.Trim();
    }
}
