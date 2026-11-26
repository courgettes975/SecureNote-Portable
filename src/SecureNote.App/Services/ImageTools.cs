using SkiaSharp;

namespace SecureNote.App.Services;

/// <summary>
/// Image decoding / re-encoding with Skia (already shipped with Avalonia, no extra native dependency).
/// Re-encoding rewrites the pixels only, which removes EXIF, GPS, XMP and thumbnail metadata.
/// </summary>
public static class ImageTools
{
    /// <summary>Decodes any format Skia supports (PNG, JPEG, GIF, BMP, WebP, some TIFF) and returns PNG bytes, or null.</summary>
    public static byte[]? ToPng(byte[] source) => Reencode(source, SKEncodedImageFormat.Png, 100, null);

    /// <summary>
    /// Strips metadata and optionally shrinks / recompresses. JPEG stays JPEG (with <paramref name="jpegQuality"/>),
    /// everything else becomes PNG. Returns null when the image cannot be decoded.
    /// </summary>
    public static (byte[] Bytes, string Extension)? Clean(byte[] source, bool isJpeg, int jpegQuality = 90, int? maxDimension = null)
    {
        var format = isJpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
        var bytes = Reencode(source, format, jpegQuality, maxDimension);
        return bytes is null ? null : (bytes, isJpeg ? ".jpg" : ".png");
    }

    public static (int Width, int Height)? Size(byte[] source)
    {
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(source, writable: false));
            return codec is null ? null : (codec.Info.Width, codec.Info.Height);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? Reencode(byte[] source, SKEncodedImageFormat format, int quality, int? maxDimension)
    {
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(source, writable: false));
            if (codec is null) return null;
            using var decoded = SKBitmap.Decode(codec);
            if (decoded is null) return null;

            // The EXIF orientation tag disappears with the metadata: apply it to the pixels first.
            using var oriented = ApplyOrientation(decoded, codec.EncodedOrigin);
            var bitmap = oriented ?? decoded;

            SKBitmap? resized = null;
            try
            {
                int longest = Math.Max(bitmap.Width, bitmap.Height);
                if (maxDimension is { } max && longest > max)
                {
                    double scale = (double)max / longest;
                    var info = new SKImageInfo(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale)));
                    resized = bitmap.Resize(info, SKFilterQuality.High);
                }
                using var image = SKImage.FromBitmap(resized ?? bitmap);
                using var data = image.Encode(format, Math.Clamp(quality, 1, 100));
                return data?.ToArray();
            }
            finally
            {
                resized?.Dispose();
            }
        }
        catch (Exception)
        {
            return null; // undecodable or unsupported image: the caller reports it
        }
    }

    private static SKBitmap? ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        int degrees = origin switch
        {
            SKEncodedOrigin.RightTop => 90,
            SKEncodedOrigin.BottomRight => 180,
            SKEncodedOrigin.LeftBottom => 270,
            _ => 0,
        };
        if (degrees == 0) return null;
        bool swap = degrees != 180;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
        using var canvas = new SKCanvas(result);
        canvas.Translate(result.Width / 2f, result.Height / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}
