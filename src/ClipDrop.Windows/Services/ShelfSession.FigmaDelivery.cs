using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using SkiaSharp;

namespace ClipDrop.Windows.Services;

public sealed partial class ShelfSession
{
    private CancellationTokenSource? _figmaDelivery;

    internal static bool CanSendToFigma(ShelfItem item) =>
        item.Kind is ItemKind.Image or ItemKind.File && MediaFiles.IsImage(item.FilePath);

    internal async void SendToFigma(IReadOnlyList<ShelfItem> selection)
    {
        if (_disposed) return;
        if (_figmaDelivery is not null) { Notify("A Figma transfer is already running."); return; }

        var images = selection.Where(CanSendToFigma).DistinctBy(item => item.Id)
            .Select(item => new FigmaDelivery.LocalImage(item.FilePath!, item.Title)).ToArray();
        if (images.Length is 0 or > FigmaDelivery.MaximumImages)
        { Notify("Select 1–20 local images to send to Figma."); return; }

        var helper = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SendToFigma", "app", "bin", "send-to-figma-bridge.exe");
        if (!File.Exists(helper))
        { Notify("Send to Figma is required · see Settings → Capture → Send to Figma."); return; }

        using var transfer = new CancellationTokenSource();
        _figmaDelivery = transfer;
        var progress = new Progress<int>(count =>
        {
            if (!_disposed && ReferenceEquals(_figmaDelivery, transfer))
                SetStatus($"Figma queue: {count} · waiting for confirmation…");
        });
        Notify("Preparing images for Figma…");
        try
        {
            var result = await Task.Run(() => Deliver(helper, images, progress, transfer.Token));
            if (_disposed) return;
            var messages = new List<string>();
            if (result.Inserted > 0) messages.Add($"{result.Inserted} inserted in {result.Destination}");
            if (result.Queued > 0) messages.Add($"{result.Queued} queued for {result.Destination}");
            if (result.Failed > 0) messages.Add($"{result.Failed} failed · check the helper queue");
            if (result.Skipped > 0) messages.Add($"{result.Skipped} unreadable or oversized");
            var other = selection.Count - images.Length;
            if (other > 0 && result.Problem is null) messages.Add($"{other} unsupported");
            if (result.Unconfirmed > 0) messages.Add($"{result.Unconfirmed} unconfirmed");
            if (result.NotSent > 0) messages.Add($"{result.NotSent} not sent");
            if (result.Problem is not null) messages.Add(result.Problem);
            Notify("Figma · " + string.Join(" · ", messages));
        }
        catch (OperationCanceledException) when (transfer.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_disposed)
            {
                Diagnostics.Record("Send to Figma", ex);
                Notify("Send to Figma helper unavailable · reopen the receiver and check its queue.");
            }
        }
        finally { _figmaDelivery = null; }
    }

    private static async Task<FigmaDelivery.Result> Deliver(string helper, FigmaDelivery.LocalImage[] files,
        IProgress<int> progress, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(helper)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        };
        // Use the installed helper's stdio producer protocol. Its detached local
        // server owns credentials, persistence, receiver connections and retries.
        start.Environment.Remove("STF_DATA_DIR");
        using var process = Process.Start(start) ?? throw new IOException("Could not start the Send to Figma helper.");
        void AbortHelper()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { }
        }
        using var stopKill = stop.Register(AbortHelper);
        try
        {
            async Task<JsonElement> Call(string type, object data, CancellationToken cancellation)
            {
                using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                request.CancelAfter(TimeSpan.FromSeconds(45));
                // Anonymous stdout pipes on Windows perform synchronous reads; killing a hung helper breaks ReadFile.
                using var requestKill = request.Token.Register(AbortHelper);
                return await FigmaDelivery.Call(process.StandardInput.BaseStream, process.StandardOutput.BaseStream,
                    type, data, request.Token);
            }

            return await FigmaDelivery.Send(files, PrepareFigmaImage, Call, progress.Report, TimeSpan.FromSeconds(8), stop);
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(350)) process.Kill();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception) { }
        }
    }

    internal static FigmaDelivery.Image PrepareFigmaImage(string path)
    {
        var status = LocalPathGuard.CheckSafeLocalEntry(path, allowDirectory: false, out var safePath, out _);
        if (status == LocalPathStatus.Unsafe) throw new InvalidOperationException("Network or redirected file paths cannot be sent to Figma.");
        if (status == LocalPathStatus.Missing) throw new FileNotFoundException("The image file is no longer available.", path);
        using var stream = File.OpenRead(safePath);
        if (stream.Length is < 1 or > ImageFiles.MaximumBytes) throw new InvalidDataException("Unsupported image size.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);

        using var source = new MemoryStream(bytes, false);
        using var codec = SKCodec.Create(source) ?? throw new InvalidDataException("Unreadable image.");
        var width = codec.Info.Width;
        var height = codec.Info.Height;
        if (width < 1 || height < 1 || (long)width * height > 64_000_000)
            throw new InvalidDataException("Image exceeds the supported pixel count.");

        var side = Math.Max(width, height);
        var mime = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Gif => "image/gif",
            _ => ""
        };
        if (side <= FigmaDelivery.MaximumSide && bytes.Length <= FigmaDelivery.MaximumImageBytes && mime.Length > 0)
            return new(bytes, mime, width, height, "original");
        if (codec.EncodedFormat == SKEncodedImageFormat.Gif && codec.FrameCount > 1)
            throw new InvalidDataException("Animated GIF exceeds the Figma limits.");

        var bitmap = ImageFiles.Load(bytes, FigmaDelivery.MaximumSide);
        if (Math.Max(bitmap.PixelWidth, bitmap.PixelHeight) > FigmaDelivery.MaximumSide)
            bitmap = Resize(bitmap, FigmaDelivery.MaximumSide);
        while (true)
        {
            var encoded = ImageFiles.Encode(bitmap);
            if (encoded.Length <= FigmaDelivery.MaximumImageBytes)
                return new(encoded, "image/png", bitmap.PixelWidth, bitmap.PixelHeight,
                    bitmap.PixelWidth == width && bitmap.PixelHeight == height ? "converted" : "resized");
            var currentSide = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            if (currentSide <= 1) throw new InvalidDataException("Image exceeds the Figma size limit.");
            bitmap = Resize(bitmap, Math.Max(1, currentSide * 3 / 4));
        }
    }

    private static BitmapSource Resize(BitmapSource bitmap, int maximumSide)
    {
        var ratio = maximumSide / (double)Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
        var width = Math.Max(1, (int)(bitmap.PixelWidth * ratio));
        var height = Math.Max(1, (int)(bitmap.PixelHeight * ratio));
        var scaled = new TransformedBitmap(bitmap, new ScaleTransform(width / (double)bitmap.PixelWidth, height / (double)bitmap.PixelHeight));
        scaled.Freeze();
        return scaled;
    }
}
