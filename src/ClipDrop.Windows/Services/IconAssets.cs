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
    private static readonly Dictionary<string, BitmapSource?> BuiltIn = new(StringComparer.Ordinal);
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
        using var input = File.OpenRead(file);
        return PrepareBytes(ImageFiles.ReadStream(input));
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
        var scale = Math.Min(1d, 512d / Math.Max(codec.Info.Width, codec.Info.Height));
        return ImageFiles.Load(bytes, scale < 1 ? Math.Max(1, (int)(codec.Info.Width * scale)) : 0);
    }

    internal static (string Hash, BitmapSource Preview) Install(string folder, BitmapSource image)
    {
        var scale = Math.Min(1d, 512d / Math.Max(image.PixelWidth, image.PixelHeight));
        var scaled = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
        var bytes = ImageFiles.Encode(scaled);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, hash + ".png");
        if (!File.Exists(path))
        {
            try { SettingsBundle.WriteAtomic(path, bytes, false); }
            catch (IOException) when (File.Exists(path)) { }
        }
        using var input = new MemoryStream(bytes, false);
        return (hash, Decode(input) ?? throw new InvalidDataException("The PNG icon could not be decoded."));
    }

    internal static void Adopt(string hash, BitmapSource preview)
    {
        if (Cache.TryGetValue(hash, out var cached) && cached is null) Revision++;
        CacheIcon(hash, preview);
    }

    internal static BitmapSource? Default(string role)
    {
        if (BuiltIn.TryGetValue(role, out var image)) return image;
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
        BuiltIn[role] = image;
        return image;
    }

    public static void ValidatePng(byte[] bytes)
    {
        if (bytes.Length > 5 * 1024 * 1024) throw new InvalidDataException("PNG icon exceeds 5 MB.");
        using var input = new MemoryStream(bytes, false);
        if (Decode(input) is null) throw new InvalidDataException("Choose a valid PNG up to 2048 × 2048 pixels.");
    }
    public static void Refresh() { Cache.Clear(); Revision++; }
    private static BitmapSource? Decode(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnLoad);
        if (decoder is not PngBitmapDecoder || decoder.Frames.Count == 0) return null;
        var frame = decoder.Frames[0];
        if (frame.PixelWidth is < 1 or > 2048 || frame.PixelHeight is < 1 or > 2048) return null;
        stream.Position = 0;
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream; image.DecodePixelWidth = Math.Min(128, frame.PixelWidth); image.EndInit(); image.Freeze(); return image;
    }
    public static BitmapSource? Get(string? hash)
    {
        if (hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit) || _root.Length == 0) return null;
        if (Cache.TryGetValue(hash, out var cached)) return cached;
        BitmapSource? image = null;
        try
        {
            var path = Path.Combine(_root, hash + ".png");
            if (new FileInfo(path).Length <= 5 * 1024 * 1024) { using var file = File.OpenRead(path); image = Decode(file); }
        }
        catch (Exception ex) when (ex is FileFormatException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        CacheIcon(hash, image); return image;
    }
    private static void CacheIcon(string hash, BitmapSource? image)
    {
        if (Cache.Count >= 64 && !Cache.ContainsKey(hash)) Cache.Remove(Cache.Keys.First());
        Cache[hash] = image;
    }
}
