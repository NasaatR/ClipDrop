using System;
using System.Collections.Generic;

namespace ClipDrop.Core;

// Shared clipboard format policy enforced across capture, persistence,
// native clipboard restore, and drag-out DataObject construction.
public static class ClipboardFormats
{
    private static readonly HashSet<string> BlockedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ole Private Data",
        "DataObject",
        "Preferred DropEffect",
        "Performed DropEffect",
        "Logical Performed DropEffect",
        "Paste Succeeded",
        "InShellDragLoop",
        "DragWindow",
        "FileGroupDescriptorW",
        "FileGroupDescriptor",
        "FileContents",
        "FileDrop",
    };

    // Legacy ClipDrop snapshots may contain Shell drag preview or file-alias formats
    // captured by previous builds. Allow reading them from existing shelves/archives so
    // upgrades never lock users out, while omitting them on new captures and replays.
    private static readonly HashSet<string> LegacyOmittedOnReplay = new(StringComparer.OrdinalIgnoreCase)
    {
        "DragContext",
        "DragImageBits",
        "FileName",
        "FileNameW",
    };

    // Windows clipboard history/cloud policy markers are preserved across manual
    // Save -> Copy roundtrips (and legacy backups), but omitted from drag-out DataObjects.
    private static readonly HashSet<string> PrivacyMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore",
        "CanIncludeInClipboardHistory",
        "CanUploadToCloudClipboard",
    };

    // Standard ID 15 (CF_HDROP) is intentionally excluded so opaque clipboard snapshots
    // cannot inject unchecked file drop lists; file transfers use verified ShelfItem paths.
    public static bool IsAllowedStandardId(uint standardId) =>
        standardId is 1 or 4 or 5 or 6 or 7 or 8 or 13 or 16 or 17 or 129;

    public static bool IsBlockedName(string? name) =>
        !string.IsNullOrEmpty(name) &&
        (BlockedNames.Contains(name) || name.StartsWith("NasaatR.ClipDrop.", StringComparison.OrdinalIgnoreCase));

    public static bool IsOmittedOnReplay(string? name) =>
        !string.IsNullOrEmpty(name) && LegacyOmittedOnReplay.Contains(name);

    public static bool IsPrivacyMarker(string? name) =>
        !string.IsNullOrEmpty(name) && PrivacyMarkers.Contains(name);

    public static bool HasControlChars(string name)
    {
        foreach (var ch in name)
            if (char.IsControl(ch)) return true;
        return false;
    }

    // Permissive storage/load check: preserves upgrade compatibility with older shelves
    // that persisted registered clipboard names containing whitespace/control characters
    // such as tab or U+0085, while still rejecting NUL and blocked formats.
    public static bool IsValidStoredCustomName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && name.IndexOf('\0') < 0 && !IsBlockedName(name);

    public static bool IsValidStoredFormat(ClipboardFormatBlob? blob)
    {
        if (blob is null) return false;
        if (blob.StandardId == 0) return IsValidStoredCustomName(blob.Name);
        return IsAllowedStandardId(blob.StandardId) &&
            blob.Name is not null && blob.Name.Length <= 255 && blob.Name.IndexOf('\0') < 0 &&
            !IsBlockedName(blob.Name);
    }

    // Strict check for new captures and replay/export onto the live Windows clipboard.
    public static bool IsValidCustomName(string? name) =>
        IsValidStoredCustomName(name) && !HasControlChars(name!);

    public static bool IsReplayableFormat(ClipboardFormatBlob? blob) =>
        IsValidStoredFormat(blob) &&
        !HasControlChars(blob!.Name) &&
        !(blob.StandardId == 0 && IsOmittedOnReplay(blob.Name));

    public static bool IsValidFormat(ClipboardFormatBlob? blob) =>
        IsValidStoredFormat(blob);
}
