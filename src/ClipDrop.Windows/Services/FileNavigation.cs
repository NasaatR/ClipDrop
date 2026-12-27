using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using ClipDrop.Core;
using ClipDrop.Windows.Views;

namespace ClipDrop.Windows.Services;

public static class FileNavigation
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".bat", ".cmd", ".com", ".ps1", ".psd1", ".psm1",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
        ".hta", ".msi", ".msp", ".msix", ".appx", ".application", ".xbap", ".jnlp",
        ".py", ".pyw",
        ".scr", ".pif", ".lnk", ".url", ".website",
        ".reg", ".msc", ".cpl", ".inf", ".jar", ".chm",
        ".scf", ".shb", ".shs", ".appref-ms", ".diagcab", ".settingcontent-ms"
    };

    public static bool RequiresOpenConfirmation(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var extension = Path.GetExtension(path.TrimEnd('.', ' '));
        return extension.Length > 0 && DangerousExtensions.Contains(extension);
    }

    public static ProcessStartInfo ContainingFolder(string path, bool windowsExplorer = false)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('"') || LocalPathGuard.HasForbiddenPathChars(path))
            throw new InvalidDataException("Invalid file or folder path.");
        if (!Path.IsPathFullyQualified(path))
            throw new FileNotFoundException("The file or folder is no longer available.");
        var status = LocalPathGuard.CheckSafeLocalEntry(path, allowDirectory: true, out var normalized, out var attrs);
        if (status == LocalPathStatus.Missing)
            throw new FileNotFoundException("The file or folder is no longer available.");
        if (status == LocalPathStatus.Unsafe)
            throw new InvalidOperationException("Network or redirected file paths cannot be opened directly.");
        if (normalized.Contains('"') || LocalPathGuard.HasForbiddenPathChars(normalized))
            throw new InvalidDataException("Invalid file or folder path.");
        var isDirectory = (attrs & FileAttributes.Directory) != 0;
        var isFile = !isDirectory;
        var target = isDirectory ? Path.TrimEndingDirectorySeparator(normalized) : normalized;
        var folder = Path.GetDirectoryName(target);
        // Let the shell use the configured default folder verb/handler. Calling
        // explorer.exe or SHOpenFolderAndSelectItems bypasses replacements.
        if (!windowsExplorer)
        {
            var openDir = isFile ? folder : (folder ?? target);
            if (string.IsNullOrWhiteSpace(openDir) ||
                LocalPathGuard.CheckSafeLocalEntry(openDir, allowDirectory: true, out var safeDir, out var dirAttrs) != LocalPathStatus.Safe ||
                (dirAttrs & FileAttributes.Directory) == 0)
                throw new DirectoryNotFoundException("The containing folder is unavailable.");
            return new ProcessStartInfo(safeDir) { UseShellExecute = true };
        }
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windows) || !Path.IsPathFullyQualified(windows))
            throw new InvalidOperationException("Windows directory is unavailable.");
        var explorer = Path.Combine(windows, "explorer.exe");
        if (!File.Exists(explorer))
            throw new FileNotFoundException("Windows Explorer is unavailable.", explorer);
        // Explicitly quote the path so Windows Explorer does not split commas without spaces.
        return new ProcessStartInfo(explorer)
        {
            UseShellExecute = false,
            Arguments = folder is null ? target : $"/select,\"{target}\""
        };
    }

    public static bool TryPrepareOpen(ShelfItem item, out ProcessStartInfo? start, out bool requiresConfirmation)
    {
        start = null;
        requiresConfirmation = false;
        if (item.Kind is ItemKind.Text or ItemKind.Clipboard) return false;
        if (item.Kind == ItemKind.Link)
        {
            var target = (item.Content ?? "").Trim();
            if (target.Length == 0 || target.Any(char.IsControl) ||
                !Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https") || uri.IsFile || uri.IsUnc)
                return false;
            start = new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true };
            return true;
        }
        // File/Folder/Image never fall back to Content, and never traverse junctions/UNC.
        if (string.IsNullOrWhiteSpace(item.FilePath))
            throw new InvalidOperationException("This item has no valid file path.");
        var status = LocalPathGuard.CheckSafeLocalEntry(item.FilePath, allowDirectory: item.Kind == ItemKind.Folder, out var path, out var attrs);
        if (status == LocalPathStatus.Unsafe)
            throw new InvalidOperationException("Network or redirected file paths cannot be opened directly.");
        if (status == LocalPathStatus.Missing)
            throw new FileNotFoundException(item.Kind == ItemKind.Folder ? "The folder is no longer available." : "The file is no longer available.", item.FilePath);
        if (item.Kind == ItemKind.Folder)
        {
            if ((attrs & FileAttributes.Directory) == 0)
                throw new FileNotFoundException("The folder is no longer available.", path);
        }
        else
        {
            requiresConfirmation = RequiresOpenConfirmation(path);
        }
        start = new ProcessStartInfo(path) { UseShellExecute = true };
        return true;
    }

    public static bool OpenSafe(ShelfItem item, Window? owner, Action? beforePromptOrLaunch = null,
        Func<string, bool>? confirmExecutable = null, Action<ProcessStartInfo>? launch = null)
    {
        if (!TryPrepareOpen(item, out var start, out var requiresConfirmation) || start is null)
            return false;
        beforePromptOrLaunch?.Invoke();
        if (requiresConfirmation)
        {
            var allowed = confirmExecutable is not null
                ? confirmExecutable(start.FileName)
                : ThemedDialog.Confirm(owner, "Open executable file?",
                    $"\"{Path.GetFileName(start.FileName)}\" can run programs or commands on your computer.\n\nPath:\n{start.FileName}\n\nOpen only if you trust its source.",
                    "Open anyway", "Cancel", defaultCancel: true);
            if (!allowed) return false;
        }
        if (launch is not null) launch(start);
        else { using var _ = Process.Start(start); }
        return true;
    }
}
