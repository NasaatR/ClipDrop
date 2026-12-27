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
        if (internalSource && items.Count > 1 && items.Any(i => i.Kind == ItemKind.Clipboard))
        {
            // Allow internal dock reorder/stack of mixed app-only clipboard selections
            // without exposing external formats that would silently omit those clips.
            var internalOnly = new DataObject();
            internalOnly.SetData("NasaatR.ClipDrop.Internal", "1");
            return internalOnly;
        }
        var data = Build(items, forDrag: true);
        if (internalSource) data.SetData("NasaatR.ClipDrop.Internal", "1"); return data;
    }

    // Shell paths may carry the extended-length prefix. Unwrap only an
    // unambiguous drive path. Callers must still validate the local file.
    internal static string ShellPath(string? path)
    {
        if (path is null) return "";
        if (!path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.Contains('/')) return path;
        var local = path[4..];
        return LocalPathGuard.IsUnambiguousDrivePath(local) ? local : path;
    }

    public List<ShelfItem> Import(IDataObject data, bool browserDrop = false, List<AssetLease>? createdOwnedAssets = null)
    {
        var result = new List<ShelfItem>();
        if (data.GetDataPresent("NasaatR.ClipDrop.TextCard", false) &&
            data.GetData(DataFormats.UnicodeText) is string ownText && !string.IsNullOrEmpty(ownText))
            return new List<ShelfItem> { ShelfItem.FromText(ownText) };
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            foreach (var path in paths) result.Add(ShelfItem.FromPath(ShellPath(path)));
            if (browserDrop && result.Count > 0 && result.All(IsShortcut) && BrowserImageData.Read(data) is { } imageSource)
                return new() { imageSource };
            return result;
        }
        if (ImportClipboardImage(data, createdOwnedAssets) is { } image) return new() { image };

        // A delayed OLE provider can render text only once. Reuse that same
        // STA read if the source has no image or virtual file representation.
        var sourceImage = BrowserImageData.Read(data, out var text);
        try
        {
            var virtualFiles = VirtualFileReader.Read(data, _assets.Root);
            if (virtualFiles.Count > 0)
            {
                if (createdOwnedAssets is not null)
                    foreach (var vf in virtualFiles)
                        if (vf.OwnedAsset && !string.IsNullOrEmpty(vf.FilePath)) createdOwnedAssets.Add(_assets.AcquireLease(vf.FilePath, created: true));
                if (browserDrop && virtualFiles.All(IsShortcut) && sourceImage is not null)
                {
                    if (createdOwnedAssets is null)
                        foreach (var vf in virtualFiles)
                            if (vf.OwnedAsset && !string.IsNullOrEmpty(vf.FilePath)) _assets.TryDeleteIfUnreferenced(vf.FilePath, _ => false);
                    return new() { sourceImage };
                }
                return virtualFiles;
            }
        }
        catch (Exception ex) when (browserDrop && sourceImage is not null && ex.HResult != NativeClipboard.CannotOpen &&
            ex is IOException or System.Runtime.InteropServices.COMException or NotSupportedException)
        { return new() { sourceImage }; }
        if (sourceImage is not null) return new() { sourceImage };

        if (!string.IsNullOrEmpty(text)) result.Add(ShelfItem.FromText(text));
        return result;
    }

    internal ShelfItem? ImportClipboardImage(IDataObject data, List<AssetLease>? createdOwnedAssets = null)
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
                    return CacheImage(bytes, createdOwnedAssets);
                }
            }
            catch (Exception ex) when (IsUnreadableImage(ex)) { }
        }
        if (data.GetDataPresent(DataFormats.Bitmap))
        {
            try { if (data.GetData(DataFormats.Bitmap) is BitmapSource bitmap) return CacheImage(ImageFiles.Encode(bitmap), createdOwnedAssets); }
            catch (Exception ex) when (IsUnreadableImage(ex)) { }
        }
        return null;
    }

    // Let the history monitor retry contention on the dispatcher. Falling back
    // to accompanying text would permanently mark this image sequence as saved.
    private static bool IsUnreadableImage(Exception ex) => ex.HResult != NativeClipboard.CannotOpen &&
        ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or FormatException
            or System.Runtime.InteropServices.ExternalException or OverflowException;

    internal ShelfItem CacheFigmaPng(byte[] bytes)
    {
        ValidateFigmaPng(bytes);
        return new ShelfItem
        {
            Kind = ItemKind.Image, Title = "Figma · " + DateTime.Now.ToString("HH-mm-ss"),
            FilePath = _assets.WriteFigmaPng(bytes), OwnedAsset = true, KeepAfterUse = true
        };
    }

    internal (ShelfItem Item, AssetLease Lease) CacheFigmaPngLeased(byte[] bytes)
    {
        ValidateFigmaPng(bytes);
        var lease = _assets.WriteFigmaPngLeased(bytes);
        var item = new ShelfItem
        {
            Kind = ItemKind.Image, Title = "Figma · " + DateTime.Now.ToString("HH-mm-ss"),
            FilePath = lease.Path, OwnedAsset = true, KeepAfterUse = true
        };
        return (item, lease);
    }

    private static void ValidateFigmaPng(byte[] bytes)
    {
        if (bytes.Length > ImageFiles.MaximumBytes)
            throw new InvalidDataException("The Figma image exceeds the 64 MB import limit.");
        using var input = new MemoryStream(bytes, false);
        using var codec = SkiaSharp.SKCodec.Create(input);
        if (codec?.EncodedFormat != SkiaSharp.SKEncodedImageFormat.Png)
            throw new InvalidDataException("Figma did not provide a valid PNG.");
        if ((long)codec.Info.Width * codec.Info.Height > 64_000_000)
            throw new InvalidDataException("The Figma image exceeds the 64 megapixel limit.");
    }

    private static bool IsShortcut(ShelfItem item) => item.Kind == ItemKind.File &&
        Path.GetExtension(item.FilePath)?.ToLowerInvariant() is ".url" or ".webloc";

    private ShelfItem CacheImage(byte[] bytes, List<AssetLease>? createdOwnedAssets = null)
    {
        string path;
        if (createdOwnedAssets is not null)
        {
            var lease = _assets.WriteImageLeased(bytes, ImageFiles.Extension(bytes));
            createdOwnedAssets.Add(lease);
            path = lease.Path;
        }
        else path = _assets.WriteImage(bytes, ImageFiles.Extension(bytes));
        return new() {
            Kind = ItemKind.Image, Title = "Image " + DateTime.Now.ToString("HH-mm-ss"),
            FilePath = path, OwnedAsset = true
        };
    }

    public DataObject Build(IReadOnlyList<ShelfItem> items) => Build(items, forDrag: false);

    private DataObject Build(IReadOnlyList<ShelfItem> items, bool forDrag)
    {
        if (items.Count == 0) throw new InvalidOperationException("Select an item first.");
        if (items.Count > 1 && items.Any(i => i.Kind == ItemKind.Clipboard))
            throw new InvalidOperationException("App-only clipboard items must be transferred one at a time.");
        var data = new DataObject();
        var files = new StringCollection();
        foreach (var item in items.Where(i => i.FilePath is not null && (!i.OwnedAsset || i.Kind != ItemKind.Image || items.Count > 1)))
        {
            var status = LocalPathGuard.CheckSafeLocalEntry(item.FilePath, allowDirectory: true, out var normalized, out _);
            if (status == LocalPathStatus.Missing) throw new FileNotFoundException("An original file is unavailable. Restore it or remove its card.");
            if (status == LocalPathStatus.Unsafe) throw new InvalidOperationException("Network or redirected file paths cannot be transferred.");
            files.Add(normalized);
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
                var status = LocalPathGuard.CheckSafeLocalEntry(item.FilePath, allowDirectory: false, out var safeImagePath, out _);
                if (status == LocalPathStatus.Missing) throw new FileNotFoundException("An original file is unavailable. Restore it or remove its card.");
                if (status == LocalPathStatus.Unsafe) throw new InvalidOperationException("Network or redirected file paths cannot be transferred.");
                var info = new FileInfo(safeImagePath);
                var rendered = false;
                // Large files still transfer by path without loading their full contents.
                if (info.Length <= ImageFiles.MaximumBytes)
                {
                    try
                    {
                        var bytes = SettingsBundle.ReadBounded(safeImagePath, ImageFiles.MaximumBytes);
                        var image = ImageFiles.Load(bytes);
                        var png = Path.GetExtension(safeImagePath).Equals(".png", StringComparison.OrdinalIgnoreCase)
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
                // A drag also offers the original file. Reuse this validated path
                // instead of walking every file's ancestors twice on the UI thread.
                if (forDrag || !rendered)
                {
                    var originals = new StringCollection { safeImagePath };
                    data.SetFileDropList(originals);
                    data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)), false);
                }
            }
        }
        else if (items.Any(i => i.Kind is ItemKind.Text or ItemKind.Link))
            data.SetText(string.Join(Environment.NewLine, items.Where(i => i.Kind is ItemKind.Text or ItemKind.Link).Select(i => i.Content)));
        if (items.Count == 1 && items[0].Clipboard is { } snapshot)
            foreach (var format in snapshot.Formats.Where(f => f.StandardId == 0))
            {
                if (!ClipboardFormats.IsValidStoredCustomName(format.Name))
                    throw new InvalidDataException("Invalid clipboard format.");
                if (!ClipboardFormats.IsReplayableFormat(format) || ClipboardFormats.IsPrivacyMarker(format.Name)) continue;
                data.SetData(format.Name, new MemoryStream(_assets.ReadBlob(format), false), false);
            }
        if (data.GetFormats(false).Length == 0) throw new InvalidOperationException("Select one clipboard item to preserve its source formats.");
        return data;
    }
}
