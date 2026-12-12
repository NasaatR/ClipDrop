using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using ClipDrop.Core;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ClipDrop.Windows.Services;

public static class VirtualFileReader
{
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr handle);

    private static readonly System.Text.Encoding Utf16 = new System.Text.UnicodeEncoding(false, false, true);
    private static string FileTitle(ReadOnlySpan<byte> field)
    {
        var length = 0;
        while (length < field.Length && (field[length] | field[length + 1]) != 0) length += 2;
        try { return Path.GetFileName(Utf16.GetString(field[..length])).TrimEnd(' ', '.'); }
        catch (System.Text.DecoderFallbackException ex) { throw new InvalidDataException("Invalid virtual file name.", ex); }
    }

    public static List<ShelfItem> Read(System.Windows.IDataObject data, string root)
    {
        var result = new List<ShelfItem>();
        if (!data.GetDataPresent("FileGroupDescriptorW", false) || data is not ComDataObject com) return result;
        using var descriptor = data.GetData("FileGroupDescriptorW", false) as Stream;
        if (descriptor is null) return result;
        const int descriptorSize = 592;
        // Allow allocator padding but never allocate a full image-sized buffer for metadata.
        var bytes = ImageFiles.ReadStream(descriptor, 64 * 1024);
        if (bytes.Length < 4) return result;
        var count = BitConverter.ToUInt32(bytes, 0);
        if (count > 64 || bytes.Length < 4L + count * descriptorSize)
            throw new InvalidDataException("This virtual file group is too large or incomplete.");
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The virtual file destination was redirected.");
        var created = new List<string>();
        var buffer = new byte[65536];
        try
        {
            for (var i = 0; i < (int)count; i++)
            {
                var offset = 4 + i * descriptorSize;
                var flags = BitConverter.ToUInt32(bytes, offset);
                var attributes = BitConverter.ToUInt32(bytes, offset + 36);
                if ((flags & 0x04) != 0 && (attributes & 0x10) != 0) continue;
                ulong? size = (flags & 0x40) == 0 ? null :
                    ((ulong)BitConverter.ToUInt32(bytes, offset + 64) << 32) | BitConverter.ToUInt32(bytes, offset + 68);
                if (size > ImageFiles.MaximumBytes) throw new InvalidDataException("Virtual file exceeds 64 MB.");
                var title = FileTitle(bytes.AsSpan(offset + 72, 520));
                var extension = Path.GetExtension(title);
                if (extension.Length > 16) extension = ".bin";
                else if (extension.Length > 0)
                    foreach (var ch in extension.AsSpan(1))
                        if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('_' or '-')) { extension = ".bin"; break; }
                var format = new FORMATETC { cfFormat = unchecked((short)DataFormats.GetDataFormat("FileContents").Id),
                    dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = i, tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL };
                var path = Path.Combine(root, Guid.NewGuid().ToString("N") + extension);
                com.GetData(ref format, out var medium);
                try
                {
                    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    created.Add(path);
                    WriteContents(medium, output, buffer, size);
                }
                finally { ReleaseStgMedium(ref medium); }
                var item = ShelfItem.FromPath(path);
                if (title.Length > 0) item.Title = title;
                item.OwnedAsset = true;
                result.Add(item);
            }
            return result;
        }
        catch
        {
            // Only our CreateNew paths, including a partially written current file.
            foreach (var path in created)
            {
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    private static void WriteContents(STGMEDIUM medium, Stream output, byte[] buffer, ulong? size)
    {
        if (medium.unionmember == IntPtr.Zero) throw new InvalidDataException("Missing virtual file contents.");
        if (medium.tymed == TYMED.TYMED_HGLOBAL)
        {
            var allocated = GlobalSize(medium.unionmember).ToUInt64();
            var length = size ?? allocated; // HGLOBAL can include allocator padding
            if (length > allocated || length > ImageFiles.MaximumBytes) throw new InvalidDataException("Invalid virtual file size.");
            if (length == 0) return;
            var pointer = GlobalLock(medium.unionmember);
            if (pointer == IntPtr.Zero) throw new IOException("Could not read the virtual file.");
            try
            {
                for (var offset = 0; offset < (int)length; offset += buffer.Length)
                {
                    var bytes = Math.Min(buffer.Length, (int)length - offset);
                    Marshal.Copy(pointer + offset, buffer, 0, bytes);
                    output.Write(buffer, 0, bytes);
                }
            }
            finally { GlobalUnlock(medium.unionmember); }
            return;
        }
        if (medium.tymed != TYMED.TYMED_ISTREAM) throw new InvalidDataException("Unsupported virtual file format.");
        var source = Marshal.GetObjectForIUnknown(medium.unionmember);
        try
        {
            if (source is not IStream stream) throw new InvalidDataException("Missing virtual file stream.");
            var read = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                while (true)
                {
                    Marshal.WriteInt32(read, -1);
                    stream.Read(buffer, buffer.Length, read);
                    var count = Marshal.ReadInt32(read);
                    if (count == 0) break;
                    if (count < 0 || count > buffer.Length || output.Position + count > ImageFiles.MaximumBytes)
                        throw new InvalidDataException("Invalid or oversized virtual file.");
                    output.Write(buffer, 0, count);
                }
                if (size.HasValue && (ulong)output.Position != size.Value)
                    throw new InvalidDataException("Virtual file transfer was incomplete.");
            }
            finally { Marshal.FreeCoTaskMem(read); }
        }
        finally { if (Marshal.IsComObject(source)) Marshal.ReleaseComObject(source); }
    }
}
