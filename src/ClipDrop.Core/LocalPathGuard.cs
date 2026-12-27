using System;
using System.IO;

namespace ClipDrop.Core;

public enum LocalPathStatus { Safe, Missing, Unsafe }

// Consistent Windows local-path and root-to-leaf reparse-point checks.
// Prevents outbound SMB/NTLM traffic when inspecting untrusted paths or symlinks.
public static class LocalPathGuard
{
    public static bool HasForbiddenPathChars(string path)
    {
        // Windows forbids ASCII C0 controls (0x00..0x1F) in paths while permitting
        // valid Unicode filename characters (including C1 code points such as U+0085).
        foreach (var ch in path)
            if (ch < 0x20) return true;
        return false;
    }

    public static bool TryNormalizeLocalPath(string? path, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(path) || HasForbiddenPathChars(path)) return false;
        if (!Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal) ||
            path.IndexOf(':', 2) >= 0)
            return false;
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsUnc)
            return false;
        try
        {
            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal) ||
                full.StartsWith("//", StringComparison.Ordinal) ||
                full.IndexOf(':', 2) >= 0)
                return false;
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
                return false;
            normalized = full;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // Walks from the drive root toward the leaf so an ancestor symlink or junction
    // is rejected before any Win32 lookup ever traverses into a remote UNC target.
    public static LocalPathStatus CheckSafeLocalEntry(string? path, bool allowDirectory, out string normalized, out FileAttributes leafAttributes)
    {
        leafAttributes = default;
        if (!TryNormalizeLocalPath(path, out normalized)) return LocalPathStatus.Unsafe;
        try
        {
            var root = Path.GetPathRoot(normalized);
            if (string.IsNullOrEmpty(root)) return LocalPathStatus.Unsafe;
            var drive = new DriveInfo(root);
            if (drive.DriveType == DriveType.Network) return LocalPathStatus.Unsafe;

            var rootAttrs = File.GetAttributes(root);
            if ((rootAttrs & FileAttributes.ReparsePoint) != 0) return LocalPathStatus.Unsafe;

            var trimmed = Path.TrimEndingDirectorySeparator(normalized);
            if (string.Equals(trimmed, Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
            {
                leafAttributes = rootAttrs;
                return allowDirectory ? LocalPathStatus.Safe : LocalPathStatus.Missing;
            }

            var relative = normalized[root.Length..].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var current = root;
            var attrs = rootAttrs;
            foreach (var segment in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return LocalPathStatus.Unsafe;
            }
            if (!allowDirectory && (attrs & FileAttributes.Directory) != 0) return LocalPathStatus.Missing;
            leafAttributes = attrs;
            return LocalPathStatus.Safe;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return LocalPathStatus.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return LocalPathStatus.Unsafe;
        }
    }

    public static bool TryCheckSafeLocalEntry(string? path, bool allowDirectory, out string normalized, out FileAttributes leafAttributes) =>
        CheckSafeLocalEntry(path, allowDirectory, out normalized, out leafAttributes) == LocalPathStatus.Safe;
}
