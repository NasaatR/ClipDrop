using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public static class IconAssets
{
    internal const string DownloadsFolder = "DownloadsFolder";
    internal const string SaveBookmark = "SaveBookmark";
    private static string _root = "";
    private static readonly Dictionary<string, BitmapSource?> Cache = new();
    private static readonly Dictionary<string, BitmapSource?> NeutralCache = new();
    private static readonly Dictionary<string, BitmapSource?> BuiltInGlass = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, BitmapSource?> BuiltInLine = new(StringComparer.Ordinal);
    internal static long Revision { get; private set; }

    public static void Initialize(string dataRoot)
    {
        var root = Path.Combine(dataRoot, "icons");
        if (_root == root) return;
        _root = root; Refresh();
    }
    public static string Import(string file)
    {
        if (_root.Length == 0) throw new InvalidOperationException("Open a library before importing icons.");
        var stored = Install(_root, PrepareFile(file));
        Adopt(stored.Hash, stored.Preview);
        return stored.Hash;
    }

    internal static BitmapSource PrepareFile(string file)
    {
        if (!LocalPathGuard.TryCheckSafeLocalEntry(TransferService.ShellPath(file), allowDirectory: false, out var safe, out _))
            throw new InvalidDataException("Choose an available local image file.");
        return ImageFiles.LoadFile(safe, 512);
    }

    internal static BitmapSource PrepareBytes(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > ImageFiles.MaximumBytes)
            throw new InvalidDataException("Choose an image smaller than 64 MB.");
        using var input = new MemoryStream(bytes, false);
        using var codec = SkiaSharp.SKCodec.Create(input);
        if (codec is null) throw new InvalidDataException("Choose a supported image.");
        if ((long)codec.Info.Width * codec.Info.Height > 64_000_000)
            throw new InvalidDataException("Choose an image up to 64 megapixels.");
        return ImageFiles.Load(bytes, 512);
    }

    internal static (string Hash, BitmapSource Preview) Install(string folder, BitmapSource image)
    {
        var scale = Math.Min(1d, 512d / Math.Max(image.PixelWidth, image.PixelHeight));
        var scaled = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
        var bytes = ImageFiles.Encode(scaled);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        Directory.CreateDirectory(folder);
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The icon folder was redirected.");
        var path = Path.Combine(folder, hash + ".png");
        if (!File.Exists(path))
        {
            try { SettingsBundle.WriteAtomic(path, bytes, false); }
            catch (IOException) when (File.Exists(path)) { }
        }
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The icon file was redirected.");
        using var input = File.OpenRead(path);
        if (input.Length != bytes.Length || !SHA256.HashData(input).AsSpan().SequenceEqual(Convert.FromHexString(hash)))
            throw new InvalidDataException("The cached icon has changed.");
        input.Position = 0;
        return (hash, Decode(input) ?? throw new InvalidDataException("The PNG icon could not be decoded."));
    }

    internal static void Adopt(string hash, BitmapSource preview)
    {
        if (Cache.TryGetValue(hash, out var cached) && cached is null) Revision++;
        NeutralCache.Remove(hash);
        CacheIcon(hash, preview);
    }

    internal static BitmapSource? Default(string role, bool monochrome = false) =>
        monochrome ? DefaultLine(role) : DefaultGlass(role) ?? DefaultLine(role);

    private static BitmapSource? DefaultGlass(string role)
    {
        if (BuiltInGlass.TryGetValue(role, out var image)) return image;
        var resource = Application.GetResourceStream(new Uri(
            "/ClipDrop;component/Assets/Glass/" + role + ".png", UriKind.Relative));
        using var stream = resource?.Stream;
        if (stream is not null)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 128;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        BuiltInGlass[role] = image;
        return image;
    }

    private static BitmapSource? DefaultLine(string role)
    {
        if (BuiltInLine.TryGetValue(role, out var image)) return image;
        // Original vector paths ship in Icons.xaml, including both icon variants.
        // A contrasting keyline keeps one frozen image legible on mixed palettes.
        if (Application.Current.TryFindResource(role + "Icon") is Geometry geometry)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.PushTransform(new ScaleTransform(128d / 24, 128d / 24));
                foreach (var pen in new[] { new Pen(Brushes.Black, 3.2), new Pen(Brushes.White, 1.8) })
                {
                    pen.LineJoin = PenLineJoin.Round;
                    pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
                    context.DrawGeometry(null, pen, geometry);
                }
                context.Pop();
            }
            var bitmap = new RenderTargetBitmap(128, 128, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual); bitmap.Freeze();
            image = bitmap;
        }
        BuiltInLine[role] = image;
        return image;
    }

    public static void ValidatePng(byte[] bytes)
    {
        if (bytes.Length > 5 * 1024 * 1024) throw new InvalidDataException("PNG icon exceeds 5 MB.");
        using var input = new MemoryStream(bytes, false);
        if (Decode(input) is null) throw new InvalidDataException("Choose a valid PNG up to 2048 × 2048 pixels.");
    }
    public static void Refresh() { Cache.Clear(); NeutralCache.Clear(); Revision++; }
    private static BitmapSource? Decode(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (decoder is not PngBitmapDecoder || decoder.Frames.Count == 0) return null;
        var frame = decoder.Frames[0];
        if (frame.PixelWidth is < 1 or > 2048 || frame.PixelHeight is < 1 or > 2048) return null;
        stream.Position = 0;
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        if (frame.PixelWidth >= frame.PixelHeight) image.DecodePixelWidth = Math.Min(128, frame.PixelWidth);
        else image.DecodePixelHeight = Math.Min(128, frame.PixelHeight);
        image.EndInit(); image.Freeze();
        return image;
    }
    internal static BitmapSource NeutralIcon(BitmapSource source)
    {
        // Preserve the managed PNG and its alpha. Only the monochrome UI copy is neutral.
        var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var stride = checked(bitmap.PixelWidth * 4);
        var pixels = new byte[checked(stride * bitmap.PixelHeight)];
        bitmap.CopyPixels(pixels, stride, 0);
        for (var i = 0; i < pixels.Length; i += 4)
            pixels[i] = pixels[i + 1] = pixels[i + 2] = ThemeColors.Gray(pixels[i + 2], pixels[i + 1], pixels[i]);
        var result = BitmapSource.Create(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }
    public static BitmapSource? Get(string? hash, bool monochrome = false)
    {
        if (hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit) || _root.Length == 0) return null;
        if (!Cache.TryGetValue(hash, out var image))
        {
            image = null;
            try
            {
                var path = Path.Combine(_root, hash + ".png");
                if ((File.GetAttributes(_root) & FileAttributes.ReparsePoint) == 0 &&
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                {
                    using var file = File.OpenRead(path);
                    if (file.Length <= 5 * 1024 * 1024 && Convert.ToHexString(SHA256.HashData(file)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    {
                        file.Position = 0;
                        image = Decode(file);
                    }
                }
            }
            catch (Exception ex) when (ex is FileFormatException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException) { }
            CacheIcon(hash, image);
        }
        if (!monochrome || image is null) return image;
        if (NeutralCache.TryGetValue(hash, out var neutral)) return neutral;
        neutral = NeutralIcon(image);
        if (NeutralCache.Count >= 64) NeutralCache.Remove(NeutralCache.Keys.First());
        NeutralCache[hash] = neutral;
        return neutral;
    }
    private static void CacheIcon(string hash, BitmapSource? image)
    {
        if (Cache.Count >= 64 && !Cache.ContainsKey(hash)) Cache.Remove(Cache.Keys.First());
        Cache[hash] = image;
    }
}
