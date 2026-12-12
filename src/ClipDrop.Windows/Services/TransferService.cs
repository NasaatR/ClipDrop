using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public sealed class TransferService
{
    private readonly AssetStore _assets;
    public TransferService(AssetStore assets) { _assets = assets; }
    public static bool Supports(IDataObject data)
    {
        try
        {
            return !data.GetDataPresent("NasaatR.ClipDrop.Internal") &&
                data.GetFormats(false).Any(f => f is "FileDrop" or "PNG" or "image/png" or "Bitmap" or "UnicodeText" or "Text" or "FileGroupDescriptorW" or "HTML Format" or "UniformResourceLocatorW" or "UniformResourceLocator");
        }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }

    public DataObject BuildDrag(IReadOnlyList<ShelfItem> items, bool internalSource = true)
    {
        var data = Build(items);
        var paths = items.Where(i => i.FilePath is not null).Select(i => i.FilePath!).ToArray();
        foreach (var path in paths) if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("An original file is unavailable.");
        if (paths.Length > 0) { var files = new StringCollection(); files.AddRange(paths); data.SetFileDropList(files); }
        if (internalSource) data.SetData("NasaatR.ClipDrop.Internal", "1"); return data;
    }

    public List<ShelfItem> Import(IDataObject data, bool browserDrop = false)
    {
        var result = new List<ShelfItem>();
        if (data.GetDataPresent("NasaatR.ClipDrop.TextCard", false) &&
            data.GetData(DataFormats.UnicodeText) is string ownText && !string.IsNullOrEmpty(ownText))
            return new List<ShelfItem> { ShelfItem.FromText(ownText) };
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            foreach (var path in paths) result.Add(ShelfItem.FromPath(path));
            if (browserDrop && result.Count > 0 && result.All(IsShortcut) && BrowserImageData.Read(data) is { } imageSource)
                return new() { imageSource };
            return result;
        }
        if (ImportClipboardImage(data) is { } image) return new() { image };

        var sourceImage = BrowserImageData.Read(data);
        try
        {
            var virtualFiles = VirtualFileReader.Read(data, _assets.Root);
            if (virtualFiles.Count > 0)
                return browserDrop && virtualFiles.All(IsShortcut) && sourceImage is not null ? new() { sourceImage } : virtualFiles;
        }
        catch (Exception ex) when (browserDrop && sourceImage is not null && ex is IOException or System.Runtime.InteropServices.COMException or NotSupportedException)
        { return new() { sourceImage }; }
        if (sourceImage is not null) return new() { sourceImage };

        var text = BrowserImageData.Text(data);
        if (!string.IsNullOrEmpty(text)) result.Add(ShelfItem.FromText(text));
        return result;
    }

    internal ShelfItem? ImportClipboardImage(IDataObject data)
    {
        // Prefer original encoded PNG bytes; the Bitmap fallback can lose alpha in some source apps.
        foreach (var format in new[] { "PNG", "image/png" })
        {
            if (!data.GetDataPresent(format, false)) continue;
            try
            {
                var value = data.GetData(format, false);
                // IDataObject owns returned streams, and can return the same one again.
                var bytes = value switch { byte[] b => b, Stream s => ImageFiles.ReadStream(s), _ => null };
                if (bytes is not null)
                {
                    ImageFiles.Load(bytes, 160);
                    return CacheImage(bytes);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or FormatException or System.Runtime.InteropServices.ExternalException or OverflowException) { }
        }
        if (data.GetDataPresent(DataFormats.Bitmap))
        {
            try { if (data.GetData(DataFormats.Bitmap) is BitmapSource bitmap) return CacheImage(ImageFiles.Encode(bitmap)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or FormatException or System.Runtime.InteropServices.ExternalException or OverflowException) { }
        }
        return null;
    }

    internal ShelfItem CacheFigmaPng(byte[] bytes)
    {
        if (bytes.Length > ImageFiles.MaximumBytes)
            throw new InvalidDataException("The Figma image exceeds the 64 MB import limit.");
        using var input = new MemoryStream(bytes, false);
        using var codec = SkiaSharp.SKCodec.Create(input);
        if (codec?.EncodedFormat != SkiaSharp.SKEncodedImageFormat.Png)
            throw new InvalidDataException("Figma did not provide a valid PNG.");
        if ((long)codec.Info.Width * codec.Info.Height > 64_000_000)
            throw new InvalidDataException("The Figma image exceeds the 64 megapixel limit.");
        return new ShelfItem
        {
            Kind = ItemKind.Image, Title = "Figma · " + DateTime.Now.ToString("HH-mm-ss"),
            FilePath = _assets.WriteFigmaPng(bytes), OwnedAsset = true, KeepAfterUse = true
        };
    }

    private static bool IsShortcut(ShelfItem item) => item.Kind == ItemKind.File &&
        Path.GetExtension(item.FilePath)?.ToLowerInvariant() is ".url" or ".webloc";

    private ShelfItem CacheImage(byte[] bytes) => new() {
        Kind = ItemKind.Image, Title = "Image " + DateTime.Now.ToString("HH-mm-ss"),
        FilePath = _assets.WriteImage(bytes, ImageFiles.Extension(bytes)), OwnedAsset = true
    };

    public DataObject Build(IReadOnlyList<ShelfItem> items)
    {
        if (items.Count == 0) throw new InvalidOperationException("Select an item first.");
        var data = new DataObject();
        var files = new StringCollection();
        foreach (var item in items.Where(i => i.FilePath is not null && (!i.OwnedAsset || i.Kind != ItemKind.Image || items.Count > 1)))
        {
            var path = item.FilePath!;
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("An original file is unavailable. Restore it or remove its card.");
            files.Add(path);
        }
        if (files.Count > 0)
        {
            data.SetFileDropList(files);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)), false);
        }
        if (items.Count == 1)
        {
            var item = items[0];
            if (item.Kind is ItemKind.Text or ItemKind.Link)
            {
                data.SetText(item.Content, TextDataFormat.UnicodeText);

                if (item.Kind == ItemKind.Link)
                {
                    data.SetData("UniformResourceLocatorW", new MemoryStream(System.Text.Encoding.Unicode.GetBytes(item.Content.Trim() + "\0")), false);
                }
            }
            if (item.Kind == ItemKind.Image && item.OwnedAsset && item.FilePath is not null)
            {
                var info = new FileInfo(item.FilePath);
                var rendered = false;
                // Large files still transfer by path without loading their full contents.
                if (info.Length <= ImageFiles.MaximumBytes)
                {
                    try
                    {
                        var bytes = SettingsBundle.ReadBounded(item.FilePath, ImageFiles.MaximumBytes);
                        var image = ImageFiles.Load(bytes);
                        var png = Path.GetExtension(item.FilePath).Equals(".png", StringComparison.OrdinalIgnoreCase)
                            ? bytes : ImageFiles.Encode(image);
                        data.SetData("PNG", new MemoryStream(png, false), false);
                        data.SetImage(image);
                        rendered = true;
                    }
                    catch (Exception ex) when (ex is NotSupportedException or ArgumentException or FileFormatException or InvalidDataException)
                    {
                        // An undecodable/oversized image still transfers intact as its original file.
                    }
                }
                if (!rendered)
                {
                    var originals = new StringCollection { item.FilePath };
                    data.SetFileDropList(originals);
                    data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)), false);
                }
            }
        }
        else if (items.Any(i => i.Kind is ItemKind.Text or ItemKind.Link))
            data.SetText(string.Join(Environment.NewLine, items.Where(i => i.Kind is ItemKind.Text or ItemKind.Link).Select(i => i.Content)));
        if (items.Count == 1 && items[0].Clipboard is { } snapshot)
            foreach (var format in snapshot.Formats.Where(f => f.StandardId == 0))
                data.SetData(format.Name, new MemoryStream(_assets.ReadBlob(format), false), false);
        if (data.GetFormats(false).Length == 0) throw new InvalidOperationException("Select one clipboard item to preserve its source formats.");
        return data;
    }
}
