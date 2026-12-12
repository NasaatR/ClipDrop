using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Interop;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

// Preserve opaque HGLOBAL clipboard bytes without deserializing source-app objects.
// Handle/process-bound formats are not persisted. Images use portable DIB/PNG alternatives.
public sealed class NativeClipboard : IDisposable
{
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr handle);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClipboardFormatName(uint format, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] internal static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr handle);
    private readonly AssetStore _assets;
    private readonly HwndSource _owner = new(new HwndSourceParameters("ClipDrop clipboard") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
    private static readonly uint Png = RegisterClipboardFormat("PNG");
    private static readonly uint MimePng = RegisterClipboardFormat("image/png");
    private long _imageUpdates;
    private bool _watchingImages;

    internal void StartImageWatch()
    {
        _owner.AddHook(WatchClipboard);
        _watchingImages = AddClipboardFormatListener(_owner.Handle);
        if (!_watchingImages) _owner.RemoveHook(WatchClipboard);
    }
    internal void StopImageWatch()
    {
        if (!_watchingImages) return;
        _watchingImages = false;
        RemoveClipboardFormatListener(_owner.Handle);
        _owner.RemoveHook(WatchClipboard);
    }
    private IntPtr WatchClipboard(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x031D) _imageUpdates++;
        return IntPtr.Zero;
    }
    internal ClipboardImageStamp ImageStamp() => new(GetClipboardSequenceNumber(), GetClipboardOwner(), _imageUpdates);
    internal static bool HasEncodedPng => IsClipboardFormatAvailable(Png) || IsClipboardFormatAvailable(MimePng);
    internal static bool HasBitmap => IsClipboardFormatAvailable(2) || IsClipboardFormatAvailable(8) || IsClipboardFormatAvailable(17);

    internal static (byte[]? Bytes, uint Sequence) ReadEncodedPng(ClipboardImageStamp expected, ClipboardImageStamp before)
    {
        // Read-only Win32 access can run on a worker. The UI thread owns OLE and WPF data objects.
        if (!OpenClipboard(IntPtr.Zero)) return default;
        try
        {
            if (GetClipboardOwner() != expected.Owner || GetClipboardSequenceNumber() != expected.Sequence) return default;
            foreach (var format in new[] { Png, MimePng })
            {
                if (!IsClipboardFormatAvailable(format)) continue;
                var handle = GetClipboardData(format);
                var sequence = GetClipboardSequenceNumber();
                if (sequence == 0 || sequence == before.Sequence || GetClipboardOwner() != expected.Owner) continue;
                var size = handle == IntPtr.Zero ? 0 : GlobalSize(handle).ToUInt64();
                if (size is 0 or > ImageFiles.MaximumBytes) continue;
                var pointer = GlobalLock(handle);
                if (pointer == IntPtr.Zero) continue;
                try
                {
                    var bytes = new byte[(int)size];
                    Marshal.Copy(pointer, bytes, 0, bytes.Length);
                    return (bytes, sequence);
                }
                finally { GlobalUnlock(handle); }
            }
            return default;
        }
        finally { CloseClipboard(); }
    }
    private const long Limit = 64L * 1024 * 1024;
    private static readonly HashSet<string> Infrastructure = new(StringComparer.OrdinalIgnoreCase) {
        "Ole Private Data", "DataObject", "Preferred DropEffect", "Performed DropEffect", "Logical Performed DropEffect", "Paste Succeeded", "InShellDragLoop", "DragWindow", "FileGroupDescriptorW", "FileGroupDescriptor", "FileContents"
    };
    public NativeClipboard(AssetStore assets) { _assets = assets; }
    private bool OpenWithRetry()
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            if (OpenClipboard(_owner.Handle)) return true;
            if (attempt < 5) System.Threading.Thread.Sleep(15);
        }
        return false;
    }
    // Query the registered IDs directly. A private marker must still win when
    // the owner advertises more formats than our bounded capture loop visits.
    private static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint Ignore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    private static readonly uint History = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static bool ExcludedWhileOpen()
    {
        if (Exclude == 0 || Ignore == 0 || History == 0 ||
            IsClipboardFormatAvailable(Exclude) || IsClipboardFormatAvailable(Ignore)) return true;
        if (!IsClipboardFormatAvailable(History)) return false;
        var handle = GetClipboardData(History);
        if (handle == IntPtr.Zero || GlobalSize(handle).ToUInt64() < sizeof(int)) return true;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return true;
        try { return Marshal.ReadInt32(pointer) != 1; }
        finally { GlobalUnlock(handle); }
    }

    public bool ExcludedFromHistory(uint? expected = null)
    {
        // Automatic collection already has a dispatcher retry timer.
        if (!(expected.HasValue ? OpenClipboard(_owner.Handle) : OpenWithRetry()))
            throw new ExternalException("Clipboard is busy.");
        try { return (expected.HasValue && expected != GetClipboardSequenceNumber()) || ExcludedWhileOpen(); }
        finally { CloseClipboard(); }
    }

    public ClipboardSnapshot? Capture(uint? expected = null, bool automatic = false)
    {
        var snapshot = new ClipboardSnapshot();
        var captured = new List<(ClipboardFormatBlob Format, byte[] Bytes)>();
        if (!(automatic ? OpenClipboard(_owner.Handle) : OpenWithRetry())) throw new ExternalException("Clipboard is busy.");
        try
        {
            if ((expected.HasValue && expected != GetClipboardSequenceNumber()) || (automatic && ExcludedWhileOpen())) return null;
            long total = 0; uint format = 0;
            for (var count = 0; count < 128 && (format = EnumClipboardFormats(format)) != 0; count++)
            {
                var registered = format >= 0xC000;
                var name = "";
                if (registered) { var buffer = new StringBuilder(256); GetClipboardFormatName(format, buffer, buffer.Capacity); name = buffer.ToString(); }
                if (Infrastructure.Contains(name) || name.StartsWith("NasaatR.ClipDrop.", StringComparison.OrdinalIgnoreCase)) continue;
                // Only documented memory formats and registered HGLOBAL payloads; never persist process handles.
                if (!registered && format is not (1 or 4 or 5 or 6 or 7 or 8 or 13 or 15 or 16 or 17 or 129))
                { if (format is not (2 or 9)) snapshot.Partial = true; continue; }
                if (registered && name.Length == 0) { snapshot.Partial = true; continue; }
                var handle = GetClipboardData(format);
                var length = handle == IntPtr.Zero ? 0 : GlobalSize(handle).ToUInt64();
                if (length == 0 || length > (ulong)Limit || total + (long)length > Limit) { snapshot.Partial = true; continue; }
                var pointer = GlobalLock(handle);
                if (pointer == IntPtr.Zero) { snapshot.Partial = true; continue; }
                byte[] bytes;
                try
                {
                    bytes = GC.AllocateUninitializedArray<byte>((int)length);
                    Marshal.Copy(pointer, bytes, 0, bytes.Length);
                }
                finally { GlobalUnlock(handle); }
                captured.Add((new ClipboardFormatBlob { StandardId = registered ? 0 : format, Name = name, Length = bytes.Length }, bytes));
                total += bytes.Length;
            }
            if (format != 0) snapshot.Partial = true;
        }
        finally { CloseClipboard(); }
        if (expected.HasValue && expected != GetClipboardSequenceNumber()) return null;
        foreach (var part in captured) { part.Format.Hash = _assets.WriteBlob(part.Bytes); snapshot.Formats.Add(part.Format); }
        if (snapshot.Formats.Count == 0) return null;
        snapshot.Identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", snapshot.Formats.Select(f => $"{f.StandardId}:{f.Name}:{f.Hash}")))));
        return snapshot;
    }
    public void Restore(ClipboardSnapshot snapshot)
    {
        if (snapshot.Formats.Count is < 1 or > 128 || snapshot.Formats.Sum(f => (long)f.Length) > Limit) throw new InvalidDataException("Invalid clipboard snapshot.");
        var prepared = new List<(uint Format, IntPtr Memory)>(snapshot.Formats.Count);
        var formats = new HashSet<uint>();
        try
        {
            // Fully read and allocate before emptying the live clipboard.
            foreach (var blob in snapshot.Formats)
            {
                if (blob.StandardId == 0 && (string.IsNullOrWhiteSpace(blob.Name) || blob.Name.Length > 255 ||
                    blob.Name.Contains('\0') || blob.Name.StartsWith("NasaatR.ClipDrop.", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Invalid clipboard format name.");
                var format = blob.StandardId != 0 ? blob.StandardId : RegisterClipboardFormat(blob.Name);
                if (format == 0 || !formats.Add(format) || (blob.StandardId != 0 && format is not (1 or 4 or 5 or 6 or 7 or 8 or 13 or 15 or 16 or 17 or 129)) || Infrastructure.Contains(blob.Name)) throw new InvalidDataException("Invalid clipboard format.");
                var bytes = _assets.ReadBlob(blob);
                // Zero any allocator padding exposed via GlobalSize to other readers.
                var memory = GlobalAlloc(0x0042, (UIntPtr)bytes.Length);
                if (memory == IntPtr.Zero) throw new OutOfMemoryException();
                prepared.Add((format, memory));
                var pointer = GlobalLock(memory);
                if (pointer == IntPtr.Zero) throw new ExternalException("Clipboard allocation failed.");
                try { Marshal.Copy(bytes, 0, pointer, bytes.Length); } finally { GlobalUnlock(memory); }
            }
            if (!OpenWithRetry()) throw new ExternalException("Clipboard is busy.");
            try
            {
                if (!EmptyClipboard()) throw new ExternalException("Could not open clipboard for copy.");
                for (var i = 0; i < prepared.Count; i++)
                {
                    var part = prepared[i];
                    if (SetClipboardData(part.Format, part.Memory) == IntPtr.Zero) throw new ExternalException("A clipboard format could not be restored.");
                    prepared[i] = (part.Format, IntPtr.Zero); // Windows owns accepted allocations.
                }
            }
            finally { CloseClipboard(); }
        }
        finally { foreach (var part in prepared) if (part.Memory != IntPtr.Zero) GlobalFree(part.Memory); }
    }
    public void Dispose() { StopImageWatch(); _owner.Dispose(); }
}
