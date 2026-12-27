using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

internal static class FigmaPngCapture
{
    private const int WaitSeconds = 45;
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    public static PasteTarget? ForegroundTarget()
    {
        var handle = GetForegroundWindow();
        var thread = GetWindowThreadProcessId(handle, out var pid);
        return thread != 0 && IsFigma(pid) ? new PasteTarget(handle, pid, thread) : null;
    }

    private static bool IsFigma(uint pid)
    {
        if (pid == 0) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.Equals("Figma", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    public static async Task<(byte[] Bytes, uint Sequence)?> Copy(
        PasteTarget target, NativeClipboard clipboard, CancellationToken cancellation)
    {
        clipboard.StartImageWatch();
        try
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (GetForegroundWindow() != target.Window || !NativePastePlatform.IsFigmaInputBlocked()) break;
                await Task.Delay(20, cancellation);
            }
            var before = clipboard.ImageStamp();
            if (before.Sequence == 0 || !NativePastePlatform.RequestFigmaPng(target))
                throw new InvalidOperationException("Figma did not receive Copy as PNG. Release modifier keys and click Save again.");

            var watch = Stopwatch.StartNew();
            var lastOwner = new IntPtr(-1);
            var ownerIsFigma = false;
            bool Attributed(IntPtr owner)
            {
                if (owner == IntPtr.Zero) return GetForegroundWindow() == target.Window;
                if (owner != lastOwner)
                {
                    lastOwner = owner;
                    GetWindowThreadProcessId(owner, out var pid);
                    ownerIsFigma = pid == target.Process || IsFigma(pid);
                }
                return ownerIsFigma;
            }

            while (watch.Elapsed.TotalSeconds < WaitSeconds)
            {
                var delay = watch.Elapsed.TotalSeconds < 2 ? 60 : 180;
                await Task.Delay(delay, cancellation);
                var stamp = clipboard.ImageStamp();
                if (!stamp.MayRead(before, Attributed(stamp.Owner))) continue;

                // For delayed PNG, the sequence may advance when the bytes are rendered.
                if (NativeClipboard.HasEncodedPng)
                {
                    var result = await Task.Run(() => NativeClipboard.ReadEncodedPng(stamp, before), cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    var after = clipboard.ImageStamp();
                    if (result.Bytes is not null && after.Sequence == result.Sequence &&
                        after.Accepts(before, stamp, Attributed(after.Owner)))
                        return (result.Bytes, result.Sequence);
                }

                stamp = clipboard.ImageStamp();
                var encoded = NativeClipboard.HasEncodedPng;
                if (!stamp.MayRead(before, Attributed(stamp.Owner)) || (!encoded && !NativeClipboard.HasBitmap)) continue;
                try
                {
                    var data = Clipboard.GetDataObject();
                    if (data is null) continue;
                    if (encoded)
                    {
                        foreach (var format in new[] { "PNG", "image/png" })
                        {
                            if (!data.GetDataPresent(format, false)) continue;
                            var value = data.GetData(format, false);
                            using (value as IDisposable)
                            {
                                var after = clipboard.ImageStamp();
                                if (!after.Accepts(before, stamp, Attributed(after.Owner))) break;
                                var bytes = value switch { byte[] array => array, Stream stream => ImageFiles.ReadStream(stream), _ => null };
                                var final = clipboard.ImageStamp();
                                if (bytes is not null && final.Sequence == after.Sequence && final.Owner == after.Owner)
                                    return (bytes, after.Sequence);
                            }
                        }
                        continue;
                    }
                    if (data.GetData(DataFormats.Bitmap) is not BitmapSource bitmap) continue;
                    var rendered = clipboard.ImageStamp();
                    if (!rendered.Accepts(before, stamp, Attributed(rendered.Owner))) continue;
                    var image = bitmap.IsFrozen ? bitmap : (BitmapSource)bitmap.GetAsFrozen();
                    var bitmapBytes = await Task.Run(() => ImageFiles.Encode(image), cancellation);
                    return (bitmapBytes, rendered.Sequence);
                }
                catch (ExternalException)
                {
                    // The clipboard can be temporarily locked while the export is published.
                }
            }
            return null;
        }
        finally { clipboard.StopImageWatch(); }
    }
}
