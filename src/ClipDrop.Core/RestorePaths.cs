using System;
using System.IO;

namespace ClipDrop.Core;

internal static class RestorePaths
{
    // Never create through an existing redirected component, including a dangling
    // link. Check before AND after directory creation; no recursive extraction.
    internal static void EnsureDirectory(string root, string path)
    {
        root = Path.GetFullPath(root); path = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(root, path);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(relative))
            throw new InvalidDataException("Restore destination escapes the data folder.");
        Check(root);
        var current = root;
        if (relative == ".") return;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (Exists(current)) Check(current);
            else Directory.CreateDirectory(current);
            Check(current);
        }
    }
    internal static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    internal static void Check(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Restore destination contains a symbolic link or redirected path.");
    }
    internal static void WriteNew(string path, byte[] bytes)
    {
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough);
        output.Write(bytes); output.Flush(true);
    }
}
