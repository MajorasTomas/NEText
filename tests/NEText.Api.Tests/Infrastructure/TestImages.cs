using System.Text;
using SkiaSharp;

namespace NEText.Api.Tests.Infrastructure;

public static class TestImages
{
    public static byte[] Create(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.SteelBlue);
            using var paint = new SKPaint { Color = SKColors.Orange };
            canvas.DrawRect(0, 0, width / 2f, height / 2f, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    public static byte[] JpegWithExif(int width, int height, ushort orientation, string description)
    {
        var jpeg = Create(width, height, SKEncodedImageFormat.Jpeg);
        var text = Encoding.ASCII.GetBytes(description + "\0");

        var tiff = new List<byte>();
        tiff.AddRange("II"u8.ToArray());
        tiff.AddRange(LittleEndian(42, 2));
        tiff.AddRange(LittleEndian(8, 4));
        tiff.AddRange(LittleEndian(2, 2));
        tiff.AddRange(LittleEndian(0x010E, 2));
        tiff.AddRange(LittleEndian(2, 2));
        tiff.AddRange(LittleEndian((uint)text.Length, 4));
        tiff.AddRange(LittleEndian(8 + 2 + 2 * 12 + 4, 4));
        tiff.AddRange(LittleEndian(0x0112, 2));
        tiff.AddRange(LittleEndian(3, 2));
        tiff.AddRange(LittleEndian(1, 4));
        tiff.AddRange(LittleEndian(orientation, 4));
        tiff.AddRange(LittleEndian(0, 4));
        tiff.AddRange(text);

        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var segmentLength = payload.Length + 2;
        var app1 = new byte[] { 0xFF, 0xE1, (byte)(segmentLength >> 8), (byte)segmentLength }.Concat(payload);

        return jpeg.Take(2).Concat(app1).Concat(jpeg.Skip(2)).ToArray();
    }

    public static (int Width, int Height) SizeOf(byte[] bytes)
    {
        using var codec = SKCodec.Create(SKData.CreateCopy(bytes));
        return (codec.Info.Width, codec.Info.Height);
    }

    private static byte[] LittleEndian(uint value, int size) =>
        Enumerable.Range(0, size).Select(i => (byte)(value >> (8 * i))).ToArray();
}
