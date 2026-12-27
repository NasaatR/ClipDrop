using System;
using System.IO;
using System.Buffers;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using SkiaSharp;

namespace ClipDrop.Windows.Services;

public static class ImageFiles
{
    public const int MaximumBytes = 64 * 1024 * 1024;

    public static BitmapSource Load(byte[] bytes, int maxSide = 0)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Image exceeds the 64 MB import limit.");
        if (bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            return LoadSkia(bytes, maxSide);
        try { return LoadWpf(bytes, maxSide); }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException)
        { return LoadSkia(bytes, maxSide); }
    }
    private static BitmapSource LoadWpf(byte[] bytes, int maxSide)
    {
        using var input = new MemoryStream(bytes, false);
        // WIC OnLoad otherwise allocates the decoded pixels before our size check.
        var metadata = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = metadata.Frames[0];
        if (frame.PixelWidth < 1 || frame.PixelHeight < 1 || (long)frame.PixelWidth * frame.PixelHeight > 64_000_000)
            throw new InvalidDataException("Image exceeds the 64 megapixel limit.");
        input.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (maxSide > 0 && Math.Max(frame.PixelWidth, frame.PixelHeight) > maxSide)
        {
            if (frame.PixelWidth >= frame.PixelHeight) image.DecodePixelWidth = maxSide;
            else image.DecodePixelHeight = maxSide;
        }
        image.StreamSource = input;
        image.EndInit();
        if ((long)image.PixelWidth * image.PixelHeight > 64_000_000)
            throw new InvalidDataException("Image exceeds the 64 megapixel limit.");
        return Detach(image);
    }

    private static BitmapSource Detach(BitmapSource source)
    {
        // BitmapImage retains a strong DependencyProperty reference to StreamSource
        // (and thus the full source byte[]) even after CacheOption.OnLoad and Freeze.
        // Copy decoded pixels into a standalone frozen BitmapSource with zero stream refs.
        var format = source.Format;
        BitmapSource normalized = source;
        if (format != PixelFormats.Bgra32 && format != PixelFormats.Pbgra32 &&
            format != PixelFormats.Bgr32 && format != PixelFormats.Bgr24)
        {
            normalized = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            format = PixelFormats.Bgra32;
        }
        var width = normalized.PixelWidth;
        var height = normalized.PixelHeight;
        var stride = checked((width * format.BitsPerPixel + 7) / 8);
        var pixels = GC.AllocateUninitializedArray<byte>(checked(stride * height));
        normalized.CopyPixels(pixels, stride, 0);
        var dpiX = double.IsFinite(normalized.DpiX) && normalized.DpiX > 0 ? normalized.DpiX : 96;
        var dpiY = double.IsFinite(normalized.DpiY) && normalized.DpiY > 0 ? normalized.DpiY : 96;
        var detached = BitmapSource.Create(width, height, dpiX, dpiY, format, null, pixels, stride);
        detached.Freeze();
        return detached;
    }

    private static BitmapSource LoadSkia(byte[] bytes, int maxSide)
    {
        using var input = new MemoryStream(bytes, false);
        using var codec = SKCodec.Create(input) ?? throw new InvalidDataException("Image format is unavailable or invalid.");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > 64_000_000)
            throw new InvalidDataException("Image exceeds the 64 megapixel limit.");
        var side = Math.Max(info.Width, info.Height);
        if (maxSide > 0 && side > maxSide)
        {
            var scaled = codec.GetScaledDimensions(maxSide / (float)side);
            info = info.WithSize(scaled.Width, scaled.Height);
        }
        info = info.WithColorType(SKColorType.Bgra8888).WithAlphaType(SKAlphaType.Premul);
        using var pixels = new SKBitmap(info);
        if (codec.GetPixels(info, pixels.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("Image decoding did not complete.");
        side = Math.Max(pixels.Width, pixels.Height);
        if (maxSide > 0 && side > maxSide)
        {
            var width = Math.Max(1, (int)Math.Round(pixels.Width * (double)maxSide / side));
            var height = Math.Max(1, (int)Math.Round(pixels.Height * (double)maxSide / side));
            using var small = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(small))
                canvas.DrawBitmap(pixels, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
            return Freeze(small);
        }
        return Freeze(pixels);
    }
    private static BitmapSource Freeze(SKBitmap pixels)
    {
        var result = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Pbgra32, null,
            pixels.GetPixels(), checked(pixels.RowBytes * pixels.Height), pixels.RowBytes);
        result.Freeze(); return result;
    }
    public static string Extension(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, false); using var codec = SKCodec.Create(input);
        return codec?.EncodedFormat.ToString().ToLowerInvariant() switch {
            "jpeg" => ".jpg", "webp" => ".webp", "gif" => ".gif", "bmp" => ".bmp", "ico" => ".ico", "avif" => ".avif", "heif" => ".heif", _ => ".png"
        };
    }

    public static byte[] Encode(BitmapSource bitmap)
    {
        if ((long)bitmap.PixelWidth * bitmap.PixelHeight > 64_000_000)
            throw new InvalidDataException("Image exceeds the 64 megapixel limit.");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        if (output.Length > MaximumBytes) throw new InvalidDataException("Image exceeds the 64 MB import limit.");
        return output.ToArray();
    }

    public static byte[] ReadStream(Stream stream, int maximum = MaximumBytes)
    {
        if (maximum < 0 || maximum > MaximumBytes) throw new ArgumentOutOfRangeException(nameof(maximum));
        if (stream.CanSeek)
        {
            var position = stream.Position;
            try
            {
                var length = stream.Length;
                if (length < 0 || length > maximum) throw new InvalidDataException("Stream exceeds the import limit.");
                stream.Position = 0;
                var bytes = GC.AllocateUninitializedArray<byte>((int)length);
                stream.ReadExactly(bytes);
                if (stream.ReadByte() != -1) throw new InvalidDataException("Stream changed during import.");
                return bytes;
            }
            finally { stream.Position = position; }
        }

        using var output = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(32768);
        try
        {
            int read;
            while ((read = stream.Read(buffer, 0, Math.Min(buffer.Length, maximum - (int)output.Length + 1))) != 0)
            {
                if (output.Length + read > maximum) throw new InvalidDataException("Stream exceeds the import limit.");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }
}
