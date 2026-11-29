using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipDrop.Core;

// Portable preferences, never clips, clipboard formats or library membership.
public sealed class SettingsPackage
{
    public string Format { get; set; } = "ClipDrop.Settings";
    public int Version { get; set; } = 1;
    public ShelfSettings Settings { get; set; } = new();
    public Dictionary<string, byte[]> Icons { get; set; } = new();
}

public static class SettingsBundle
{
    public const int MaximumBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() {
        WriteIndented = true, MaxDepth = 20,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public static ShelfSettings Clone(ShelfSettings settings) =>
        JsonSerializer.Deserialize<ShelfSettings>(JsonSerializer.SerializeToUtf8Bytes(settings, Json), Json)!;

    public static bool IsDefaultsFormat(string? format) => format == "ClipDrop.SettingsDefaults";

    public static void Apply(ShelfSettings source, ShelfSettings target)
    {
        ValidateFinite(source);
        var copy = Clone(source);
        ValidateSettings(copy);
        foreach (var property in typeof(ShelfSettings).GetProperties().Where(p => p.CanWrite))
            property.SetValue(target, property.GetValue(copy));
    }

    // Apply portable settings defaults while retaining workstation-local paths,
    // display assignments, and window coordinates.
    public static void ApplyDefaults(ShelfSettings source, ShelfSettings target)
    {
        var left = target.Left; var top = target.Top;
        var dockLeft = target.DockLeft; var dockTop = target.DockTop;
        var homeDisplayId = target.HomeDisplayId;
        var docks = target.Docks.Select(CloneLayout).ToList();
        var downloadsLayout = CloneLayout(target.DownloadsLayout);
        var downloadsLayouts = target.DownloadsLayouts.Select(CloneLayout).ToList();
        var downloadsFolder = target.DownloadsFolder;
        var shareXFolder = target.ShareXWatchFolder;
        var shareXSince = target.ShareXWatchSinceUtc;
        Apply(source, target);
        target.Left = left; target.Top = top;
        target.DockLeft = dockLeft; target.DockTop = dockTop;
        target.HomeDisplayId = homeDisplayId;
        target.Docks = docks;
        target.DownloadsLayout = downloadsLayout;
        target.DownloadsLayouts = downloadsLayouts;
        target.DownloadsFolder = downloadsFolder;
        target.ShareXWatchFolder = shareXFolder;
        target.ShareXWatchSinceUtc = shareXSince;
    }

    public static void ApplyPackage(SettingsPackage package, ShelfSettings target)
    {
        if (IsDefaultsFormat(package.Format)) ApplyDefaults(package.Settings, target);
        else Apply(package.Settings, target);
    }

    public static void ResetAllToDefaults(ShelfSettings target, bool preserveMachinePaths = true)
    {
        var defaults = new ShelfSettings();
        if (preserveMachinePaths) ApplyDefaults(defaults, target);
        else Apply(defaults, target);
    }

    private static DockLayout CloneLayout(DockLayout layout) => new()
    {
        DisplayId = layout.DisplayId, OffsetX = layout.OffsetX, OffsetY = layout.OffsetY,
        AnchorX = layout.AnchorX, AnchorY = layout.AnchorY, Enabled = layout.Enabled, Visible = layout.Visible
    };
    // A settings-only copy for choosing defaults, without workstation details.
    public static byte[] ExportDefaults(ShelfSettings snapshot, string dataRoot)
    {
        ValidateFinite(snapshot);
        var portable = Clone(snapshot);
        portable.Left = portable.Top = portable.DockLeft = portable.DockTop = null;
        portable.HomeDisplayId = "";
        portable.Docks.Clear();
        portable.DownloadsLayout = new DockLayout();
        portable.DownloadsLayouts.Clear();
        portable.DownloadsFolder = "";
        // Resolve the user's source mode before clearing its machine-specific path.
        portable.DownloadsSource = snapshot.EffectiveDownloadsSource;
        portable.ShareXWatchFolder = "";
        portable.ShareXWatchSinceUtc = null;
        return Export(portable, dataRoot, shareDefaults: true);
    }
    public static byte[] Export(ShelfSettings snapshot, string dataRoot) => Export(snapshot, dataRoot, false);

    private static byte[] Export(ShelfSettings snapshot, string dataRoot, bool shareDefaults)
    {
        ValidateFinite(snapshot);
        var package = new SettingsPackage { Settings = Clone(snapshot) };
        if (shareDefaults) package.Format = "ClipDrop.SettingsDefaults";
        ValidateSettings(package.Settings);
        package.Icons = CollectIconPayloads(IconHashes(package.Settings), dataRoot);
        var output = JsonSerializer.SerializeToUtf8Bytes(package, Json);
        if (output.Length > MaximumBytes) throw new InvalidDataException("Settings file exceeds 64 MB.");
        return output;
    }
    public static SettingsPackage Read(string path) => Decode(ReadBounded(path, MaximumBytes));
    public static SettingsPackage Decode(byte[] bytes)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Settings file exceeds 64 MB.");
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("Format", out var format) || !document.RootElement.TryGetProperty("Version", out var version) ||
            !document.RootElement.TryGetProperty("Settings", out var preferences) || !document.RootElement.TryGetProperty("Icons", out _))
            throw new InvalidDataException("Settings file is incomplete.");
        if (format.ValueKind != JsonValueKind.String || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var versionNumber))
            throw new InvalidDataException("Settings file is incomplete.");
        var formatName = format.GetString();
        if (formatName is not ("ClipDrop.Settings" or "ClipDrop.SettingsDefaults") || versionNumber != 1)
            throw new NotSupportedException("Unsupported settings file. Use a matching ClipDrop version.");
        if (preferences.ValueKind != JsonValueKind.Object || typeof(ShelfSettings).GetProperties()
            .Where(p => p.CanWrite && !InteractionSettings.AdditiveFields.Contains(p.Name) && p.Name is not (nameof(ShelfSettings.ShareXWatchFolder) or nameof(ShelfSettings.ShareXWatchSinceUtc) or nameof(ShelfSettings.DockDirection) or nameof(ShelfSettings.MatchDownloadsDockSize) or nameof(ShelfSettings.UseDownloadsFolderIcon) or nameof(ShelfSettings.UseSaveBookmarkIcon)))
            .Any(p => !preferences.TryGetProperty(p.Name, out _)))
            throw new InvalidDataException("The settings snapshot is incomplete. Export it again from ClipDrop.");
        var package = JsonSerializer.Deserialize<SettingsPackage>(bytes, Json)
            ?? throw new InvalidDataException("Settings file is empty.");
        if (package.Settings is null || package.Icons is null || package.Icons.Count > 1344)
            throw new InvalidDataException("Settings file is incomplete.");
        if (!preferences.TryGetProperty(nameof(ShelfSettings.MatchDownloadsDockSize), out _)) package.Settings.MatchDownloadsDockSize = false;
        ValidateSettings(package.Settings);
        ValidateIconPayloads(IconHashes(package.Settings), package.Icons);
        return package;
    }
    internal static Dictionary<string, byte[]> CollectIconPayloads(IEnumerable<string> hashes, string dataRoot)
    {
        var icons = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        foreach (var hash in hashes.Distinct(StringComparer.Ordinal))
        {
            var path = Path.Combine(dataRoot, "icons", hash + ".png");
            var bytes = ReadBounded(path, 5 * 1024 * 1024);
            ValidateIcon(hash, bytes);
            total += bytes.Length;
            if (total > MaximumBytes / 2) throw new InvalidDataException("Settings icons exceed the portable file limit.");
            icons.Add(hash, bytes);
        }
        return icons;
    }
    internal static void ValidateIconPayloads(IEnumerable<string> hashes, Dictionary<string, byte[]> icons)
    {
        if (!hashes.ToHashSet(StringComparer.Ordinal).SetEquals(icons.Keys))
            throw new InvalidDataException("Settings icon payloads are incomplete.");
        long total = 0;
        foreach (var icon in icons)
        {
            ValidateIcon(icon.Key, icon.Value);
            total += icon.Value.Length;
            if (total > MaximumBytes / 2) throw new InvalidDataException("Settings icons exceed the portable file limit.");
        }
    }
    public static void InstallIcons(SettingsPackage package, string dataRoot)
    {
        if (package.Format is not ("ClipDrop.Settings" or "ClipDrop.SettingsDefaults") || package.Version != 1)
            throw new NotSupportedException("Unsupported settings file. Use a matching ClipDrop version.");
        ValidateSettings(package.Settings);
        ValidateIconPayloads(IconHashes(package.Settings), package.Icons);
        InstallIconPayloads(package.Icons, dataRoot);
    }
    internal static void InstallIconPayloads(Dictionary<string, byte[]> icons, string dataRoot)
    {
        var root = Path.Combine(dataRoot, "icons"); Directory.CreateDirectory(root);
        foreach (var icon in icons)
        {
            var path = Path.Combine(root, icon.Key + ".png");
            if (!File.Exists(path))
            {
                try { WriteAtomic(path, icon.Value, false); }
                catch (IOException) when (File.Exists(path)) { }
            }
            ValidateIcon(icon.Key, ReadBounded(path, 5 * 1024 * 1024));
        }
    }
    public static void WriteAtomic(string path, byte[] bytes, bool overwrite = true)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            { file.Write(bytes); file.Flush(true); }
            File.Move(temporary, path, overwrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static byte[] ReadBounded(string path, int maximum)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > maximum) throw new InvalidDataException("File exceeds its size limit.");
        var bytes = new byte[checked((int)file.Length)]; file.ReadExactly(bytes); return bytes;
    }
    private static string[] IconHashes(ShelfSettings settings) => settings.SavedStyles.Select(s => s.Style)
        .Prepend(settings).SelectMany(s => s.PngIcons.Values).Distinct(StringComparer.Ordinal).ToArray();
    private static void ValidateIcon(string hash, byte[] bytes)
    {
        if (bytes is null || bytes.Length is < 8 or > 5 * 1024 * 1024 ||
            !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A settings PNG is missing, invalid or changed.");
    }
    private static void ValidateFinite(ShelfSettings settings)
    {
        if (settings is null) throw new InvalidDataException("Invalid shelf settings.");
        foreach (var property in typeof(ShelfSettings).GetProperties())
            if (property.GetValue(settings) is double number && !double.IsFinite(number))
                throw new InvalidDataException("Nonfinite settings values are unsupported.");
        if (settings.SavedStyles is null) throw new InvalidDataException("Invalid saved styles.");
        foreach (var saved in settings.SavedStyles)
        {
            if (saved?.Style is null) continue;
            foreach (var property in typeof(AppearanceStyle).GetProperties())
                if (property.GetValue(saved.Style) is double number && !double.IsFinite(number))
                    throw new InvalidDataException("Nonfinite settings values are unsupported.");
        }
    }
    internal static void ValidateSettings(ShelfSettings settings)
    {
        ValidateFinite(settings);
        // Reuse the canonical structure/identity/monitor checks without loading a store.
        _ = StateStore.ReadSnapshot(JsonSerializer.SerializeToUtf8Bytes(new ShelfState { Settings = settings }));
        if (settings.Theme is not ("Dark" or "Light" or "Midnight") ||
            settings.MotionStyle is not ("Soft" or "Spring") ||
            settings.DownloadsDirection is not ("Auto" or "Above" or "Below") ||
            settings.DownloadsRevealMode is not ("Default" or "WindowsExplorer"))
            throw new InvalidDataException("Unsupported settings choice.");
        foreach (var style in settings.SavedStyles.Select(s => s.Style).Prepend(settings))
            if (style.Theme is not ("Dark" or "Light" or "Midnight") ||
                style.DockPalette is not ("Shared" or "Dark" or "Light" or "Midnight") ||
                style.LibraryPalette is not ("Shared" or "Dark" or "Light" or "Midnight") ||
                style.AccentColor is null || style.SharedBackgroundColor is null || style.DockColor is null || style.LibraryColor is null ||
                !AppearanceStyle.TryColor(style.AccentColor, out _) || !AppearanceStyle.TryColor(style.SharedBackgroundColor, out _) ||
                !AppearanceStyle.TryColor(style.DockColor, out _) || !AppearanceStyle.TryColor(style.LibraryColor, out _))
                throw new InvalidDataException("Unsupported appearance settings.");
    }
}
