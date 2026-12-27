using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Interop;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

// Preserve opaque HGLOBAL clipboard bytes without deserializing source-app objects.
// Handle/process-bound formats are not persisted. Images use portable DIB/PNG alternatives.
public sealed class NativeClipboard : IDisposable
{
    internal const int CannotOpen = unchecked((int)0x800401D0); // CLIPBRD_E_CANT_OPEN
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
    public NativeClipboard(AssetStore assets) { _assets = assets; }

    // Retry only transient contention while preparing a settings export. Each
    // attempt resumes on the dispatcher and must still own the user's intent.
    internal static async Task<bool> CopyTextIfCurrent(uint sequence, Func<bool> active, Action<string> copy, string text)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (!active() || GetClipboardSequenceNumber() != sequence) return false;
            try { copy(text); return true; }
            catch (ExternalException ex) when (ex.HResult == CannotOpen && attempt < 3)
            {
                await Task.Delay(35 << attempt);
            }
        }
    }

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
    private static readonly uint Cloud = RegisterClipboardFormat("CanUploadToCloudClipboard");
    private static readonly (uint Format, string Name)[] PrivacyFormatEntries =
    {
        (Exclude, "ExcludeClipboardContentFromMonitorProcessing"),
        (Ignore, "Clipboard Viewer Ignore"),
        (History, "CanIncludeInClipboardHistory"),
        (Cloud, "CanUploadToCloudClipboard"),
    };
    private static bool IsDisabledDwordWhileOpen(uint format)
    {
        if (!IsClipboardFormatAvailable(format)) return false;
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero || GlobalSize(handle).ToUInt64() < sizeof(int)) return true;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return true;
        try { return Marshal.ReadInt32(pointer) != 1; }
        finally { GlobalUnlock(handle); }
    }
    private static bool ExcludedWhileOpen()
    {
        if (Exclude == 0 || Ignore == 0 || History == 0 || Cloud == 0 ||
            IsClipboardFormatAvailable(Exclude) || IsClipboardFormatAvailable(Ignore)) return true;
        return IsDisabledDwordWhileOpen(History) || IsDisabledDwordWhileOpen(Cloud);
    }

    public bool HasPrivacyRestriction(uint? expected = null)
    {
        if (!OpenWithRetry()) throw new ExternalException("Clipboard is busy.", CannotOpen);
        try
        {
            if (expected.HasValue && expected != GetClipboardSequenceNumber()) return false;
            return ExcludedWhileOpen();
        }
        finally { CloseClipboard(); }
    }

    public static bool SnapshotHasPrivacyRestriction(ClipboardSnapshot? snapshot, AssetStore assets)
    {
        if (snapshot is null) return false;
        if (snapshot.PrivacyRestricted) return true;
        foreach (var format in snapshot.Formats)
        {
            if (format.StandardId != 0 || !ClipboardFormats.IsPrivacyMarker(format.Name)) continue;
            if (format.Name.Equals("ExcludeClipboardContentFromMonitorProcessing", StringComparison.OrdinalIgnoreCase) ||
                format.Name.Equals("Clipboard Viewer Ignore", StringComparison.OrdinalIgnoreCase))
                return true;
            try
            {
                var bytes = assets.ReadBlob(format);
                if (bytes.Length < sizeof(int) || BitConverter.ToInt32(bytes, 0) != 1) return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { return true; }
        }
        return false;
    }

    public static void ApplyPrivacyRestrictions(System.Windows.DataObject data)
    {
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }, false), false);
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[] { 0, 0, 0, 0 }, false), false);
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[] { 0, 0, 0, 0 }, false), false);
    }

    public bool ExcludedFromHistory(uint? expected = null)
    {
        // Automatic collection already has a dispatcher retry timer.
        if (!(expected.HasValue ? OpenClipboard(_owner.Handle) : OpenWithRetry()))
            throw new ExternalException("Clipboard is busy.", CannotOpen);
        try { return (expected.HasValue && expected != GetClipboardSequenceNumber()) || ExcludedWhileOpen(); }
        finally { CloseClipboard(); }
    }

    public ClipboardSnapshot? Capture(uint? expected = null, bool automatic = false, List<AssetLease>? createdAssets = null)
    {
        var snapshot = new ClipboardSnapshot();
        var captured = new List<(ClipboardFormatBlob Format, byte[] Bytes)>();
        if (!(automatic ? OpenClipboard(_owner.Handle) : OpenWithRetry())) throw new ExternalException("Clipboard is busy.", CannotOpen);
        try
        {
            if (expected.HasValue && expected != GetClipboardSequenceNumber()) return null;
            // Record Windows privacy/history restrictions before payload size limits can truncate marker blobs.
            snapshot.PrivacyRestricted = ExcludedWhileOpen();
            if (automatic && snapshot.PrivacyRestricted) return null;
            long total = 0; uint format = 0;
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var count = 0; count < 128 && (format = EnumClipboardFormats(format)) != 0; count++)
            {
                var registered = format >= 0xC000;
                var name = "";
                if (registered) { var buffer = new StringBuilder(256); GetClipboardFormatName(format, buffer, buffer.Capacity); name = buffer.ToString(); }
                if (ClipboardFormats.IsBlockedName(name) || ClipboardFormats.IsOmittedOnReplay(name)) continue;
                // Only documented memory formats and registered HGLOBAL payloads; never persist process handles.
                if (!registered && !ClipboardFormats.IsAllowedStandardId(format))
                { if (format is not (2 or 9)) snapshot.Partial = true; continue; }
                if (registered && !ClipboardFormats.IsValidCustomName(name)) { snapshot.Partial = true; continue; }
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
                if (registered) seenNames.Add(name);
                total += bytes.Length;
            }
            if (format != 0) snapshot.Partial = true;
            // Always capture Windows privacy policy markers even when a source advertises >128 formats.
            foreach (var (privacyFormat, privacyName) in PrivacyFormatEntries)
            {
                if (privacyFormat == 0 || seenNames.Contains(privacyName) || !IsClipboardFormatAvailable(privacyFormat)) continue;
                var handle = GetClipboardData(privacyFormat);
                var length = handle == IntPtr.Zero ? 0 : GlobalSize(handle).ToUInt64();
                if (length == 0 || length > 64 || total + (long)length > Limit) continue;
                var pointer = GlobalLock(handle);
                if (pointer == IntPtr.Zero) continue;
                byte[] bytes;
                try
                {
                    bytes = GC.AllocateUninitializedArray<byte>((int)length);
                    Marshal.Copy(pointer, bytes, 0, bytes.Length);
                }
                finally { GlobalUnlock(handle); }
                if (captured.Count >= 128)
                {
                    var dropIndex = captured.FindLastIndex(p => !ClipboardFormats.IsPrivacyMarker(p.Format.Name));
                    if (dropIndex >= 0) { total -= captured[dropIndex].Bytes.Length; captured.RemoveAt(dropIndex); snapshot.Partial = true; }
                    else continue;
                }
                captured.Add((new ClipboardFormatBlob { StandardId = 0, Name = privacyName, Length = bytes.Length }, bytes));
                seenNames.Add(privacyName);
                total += bytes.Length;
            }
        }
        finally { CloseClipboard(); }
        if (expected.HasValue && expected != GetClipboardSequenceNumber()) return null;
        foreach (var part in captured)
        {
            if (createdAssets is not null)
            {
                var lease = _assets.WriteBlobLeased(part.Bytes, out var hash);
                part.Format.Hash = hash;
                createdAssets.Add(lease);
            }
            else part.Format.Hash = _assets.WriteBlob(part.Bytes);
            snapshot.Formats.Add(part.Format);
        }
        if (snapshot.Formats.Count == 0) return null;
        snapshot.Identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", snapshot.Formats.Select(f => $"{f.StandardId}:{f.Name}:{f.Hash}")))));
        return snapshot;
    }
    public void Restore(ClipboardSnapshot snapshot, bool forcePrivacyRestrictions = false)
    {
        if (snapshot.Formats.Count is < 1 or > 128 || snapshot.Formats.Sum(f => (long)f.Length) > Limit) throw new InvalidDataException("Invalid clipboard snapshot.");
        var prepared = new List<(uint Format, IntPtr Memory)>(snapshot.Formats.Count + 3);
        var formats = new HashSet<uint>();
        try
        {
            // Fully read and allocate before emptying the live clipboard.
            foreach (var blob in snapshot.Formats)
            {
                if (!ClipboardFormats.IsValidStoredFormat(blob))
                    throw new InvalidDataException("Invalid clipboard format.");
                if (!ClipboardFormats.IsReplayableFormat(blob))
                    continue;
                var format = blob.StandardId != 0 ? blob.StandardId : RegisterClipboardFormat(blob.Name);
                if (format == 0 || !formats.Add(format)) throw new InvalidDataException("Invalid clipboard format.");
                var bytes = _assets.ReadBlob(blob);
                // Zero any allocator padding exposed via GlobalSize to other readers.
                var memory = GlobalAlloc(0x0042, (UIntPtr)bytes.Length);
                if (memory == IntPtr.Zero) throw new OutOfMemoryException();
                prepared.Add((format, memory));
                var pointer = GlobalLock(memory);
                if (pointer == IntPtr.Zero) throw new ExternalException("Clipboard allocation failed.");
                try { Marshal.Copy(bytes, 0, pointer, bytes.Length); } finally { GlobalUnlock(memory); }
            }
            if (prepared.Count == 0) throw new InvalidDataException("Invalid clipboard snapshot.");
            if (forcePrivacyRestrictions || snapshot.PrivacyRestricted)
            {
                foreach (var (markerFormat, markerBytes) in new (uint, byte[])[]
                {
                    (Exclude, new byte[] { 1, 0, 0, 0 }),
                    (History, new byte[] { 0, 0, 0, 0 }),
                    (Cloud, new byte[] { 0, 0, 0, 0 }),
                })
                {
                    if (markerFormat == 0 || !formats.Add(markerFormat)) continue;
                    var memory = GlobalAlloc(0x0042, (UIntPtr)markerBytes.Length);
                    if (memory == IntPtr.Zero) throw new OutOfMemoryException();
                    prepared.Add((markerFormat, memory));
                    var pointer = GlobalLock(memory);
                    if (pointer == IntPtr.Zero) throw new ExternalException("Clipboard allocation failed.");
                    try { Marshal.Copy(markerBytes, 0, pointer, markerBytes.Length); } finally { GlobalUnlock(memory); }
                }
            }
            if (!OpenWithRetry()) throw new ExternalException("Clipboard is busy.", CannotOpen);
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
