using NEText.Api.Errors;
using SkiaSharp;

namespace NEText.Api.Storage;

public record ProcessedImage(byte[] Full, byte[] Thumbnail, string ContentType, string Extension, int Width, int Height);

public static class ImageProcessor
{
    private const int MaxSourcePixels = 40_000_000;
    private const int MaxFullSize = 2048;
    private const int MaxThumbnailSize = 480;
    private const int AvatarSize = 256;

    public static ProcessedImage Process(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = OpenCodec(data);

        switch (codec.EncodedFormat)
        {
            case SKEncodedImageFormat.Gif:
                return new ProcessedImage(bytes, bytes, "image/gif", ".gif", codec.Info.Width, codec.Info.Height);
            case SKEncodedImageFormat.Jpeg:
                return Reencode(codec, SKEncodedImageFormat.Jpeg, "image/jpeg", ".jpg");
            case SKEncodedImageFormat.Png:
                return Reencode(codec, SKEncodedImageFormat.Png, "image/png", ".png");
            case SKEncodedImageFormat.Webp:
                return Reencode(codec, SKEncodedImageFormat.Webp, "image/webp", ".webp");
            default:
                throw new BadRequestException("Only JPEG, PNG, GIF and WebP images are supported.");
        }
    }

    public static byte[] CreateAvatar(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = OpenCodec(data);
        if (codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png
            or SKEncodedImageFormat.Gif or SKEncodedImageFormat.Webp))
        {
            throw new BadRequestException("Only JPEG, PNG, GIF and WebP images are supported.");
        }

        using var decoded = SKBitmap.Decode(codec)
            ?? throw new BadRequestException("The image could not be read.");
        using var oriented = ApplyOrientation(decoded, codec.EncodedOrigin);
        using var image = SKImage.FromBitmap(oriented);

        var side = Math.Min(image.Width, image.Height);
        var square = SKRect.Create((image.Width - side) / 2f, (image.Height - side) / 2f, side, side);

        using var avatar = new SKBitmap(AvatarSize, AvatarSize);
        using (var canvas = new SKCanvas(avatar))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawImage(image, square, SKRect.Create(AvatarSize, AvatarSize),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        return Encode(avatar, SKEncodedImageFormat.Jpeg);
    }

    private static SKCodec OpenCodec(SKData data)
    {
        var codec = SKCodec.Create(data)
            ?? throw new BadRequestException("Only JPEG, PNG, GIF and WebP images are supported.");

        if ((long)codec.Info.Width * codec.Info.Height > MaxSourcePixels)
        {
            codec.Dispose();
            throw new BadRequestException("The image dimensions are too large.");
        }

        return codec;
    }

    private static ProcessedImage Reencode(SKCodec codec, SKEncodedImageFormat format, string contentType, string extension)
    {
        using var decoded = SKBitmap.Decode(codec)
            ?? throw new BadRequestException("The image could not be read.");
        using var oriented = ApplyOrientation(decoded, codec.EncodedOrigin);

        using var full = ResizeToFit(oriented, MaxFullSize);
        using var thumbnail = ResizeToFit(oriented, MaxThumbnailSize);

        return new ProcessedImage(Encode(full, format), Encode(thumbnail, format), contentType, extension, full.Width, full.Height);
    }

    private static SKBitmap ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        float w = source.Width, h = source.Height;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity
        };

        var swapsSides = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(
            new SKImageInfo(swapsSides ? source.Height : source.Width, swapsSides ? source.Width : source.Height,
                source.ColorType, source.AlphaType));

        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
        return result;
    }

    private static SKBitmap ResizeToFit(SKBitmap source, int maxSize)
    {
        var scale = Math.Min(1.0, (double)maxSize / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));

        return source.Resize(new SKImageInfo(width, height, source.ColorType, source.AlphaType),
                   new SKSamplingOptions(SKCubicResampler.Mitchell))
               ?? throw new BadRequestException("The image could not be resized.");
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 85);
        return encoded.ToArray();
    }
}
