using System.Buffers.Binary;
using ZXing;
using FormatException = System.FormatException;
using ZXing.QrCode;
using static Rayline.Program;

namespace Rayline;

internal static class QrTests
{
    public static void Run()
    {
        CheckImageHeaders();
        const int size = 320;
        var image = new byte[size * size * 4];
        var pair = new byte[image.Length * 2];
        int column = 0;
        Reject<FormatException>(() => QrImport.Read(image, size, size));
        Reject<FormatException>(() => QrImport.Read(image, size + 1, size));
        Reject<FormatException>(() => QrImport.Read([], int.MaxValue, size));
        foreach (var link in new[] { "trojan://synthetic@node.example:443#Sample", "https://provider.example/source" })
        {
            var qr = new QRCodeWriter().encode(link, BarcodeFormat.QR_CODE, size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int offset = (y * size + x) * 4;
                    image.AsSpan(offset, 3).Fill(qr[x, y] ? (byte)0 : (byte)255);
                    image[offset + 3] = 255;
                }
            Require(QrImport.Read(image, size, size) == link, "Local QR round trip");
            for (int y = 0; y < size; y++)
                Array.Copy(image, y * size * 4, pair, (2 * y + column) * size * 4, size * 4);
            column++;
        }
        Reject<FormatException>(() => QrImport.Read(pair, size * 2, size));
    }

    private static void CheckImageHeaders()
    {
        // Synthetic headers exercise the preflight without invoking a graphics codec.
        byte[] png = [
            137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82,
            0, 0, 1, 64, 0, 0, 0, 240, 8, 6, 0, 0, 0, 0, 0, 0, 0
        ];
        Require(QrImport.ImageSize(png, ".PNG") == (320, 240), "PNG header dimensions");
        Reject<FormatException>(() => QrImport.ImageSize([], ".png"));
        png[0] = 0;
        Reject<FormatException>(() => QrImport.ImageSize(png, ".png"));
        png[0] = 137;
        Reject<FormatException>(() => QrImport.ImageSize(png, ".jpg"));
        Reject<FormatException>(() => QrImport.ImageSize(png[..23], ".png"));
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), 8193);
        Reject<FormatException>(() => QrImport.ImageSize(png, ".png"));
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), 4000);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), 3000);
        Require(QrImport.ImageSize(png, ".png") == (4000, 3000), "Exact pixel limit");
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), 3001);
        Reject<FormatException>(() => QrImport.ImageSize(png, ".png"));

        byte[] jpeg = [
            0xff, 0xd8, 0xff, 0xe0, 0, 6, 0xff, 0xc0, 0, 0,
            0xff, 0xc0, 0, 11, 8, 0, 240, 1, 64, 1, 1, 0x11, 0
        ];
        Require(QrImport.ImageSize(jpeg, ".jpg") == (320, 240), "Ignore marker-like bytes inside APP segments");
        jpeg[11] = 0xc2;
        Require(QrImport.ImageSize(jpeg, ".jpeg") == (320, 240), "Progressive JPEG dimensions");
        Reject<FormatException>(() => QrImport.ImageSize(jpeg, ".gif"));
        Reject<FormatException>(() => QrImport.ImageSize(jpeg[..18], ".jpg"));
        jpeg[17] = 0xff;
        Reject<FormatException>(() => QrImport.ImageSize(jpeg, ".jpg"));
        jpeg[17] = 1;
        jpeg[5] = 0;
        Reject<FormatException>(() => QrImport.ImageSize(jpeg, ".jpg"));
    }
}
