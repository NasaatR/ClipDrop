using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipDrop.Core;

public enum SnapshotImportMode { Merge, Replace }

public sealed record SettingChange(string Label, string CurrentValue, string IncomingValue);

// Portable preferences, never clips, clipboard formats or library membership.
public sealed class SettingsPackage
{
    public string Format { get; set; } = "ClipDrop.Settings";
    public int Version { get; set; } = 1;
    public ShelfSettings Settings { get; set; } = new();
    public Dictionary<string, byte[]> Icons { get; set; } = new();

    // A legacy v1 file may predate some fields. Omission differs from explicit zero/false.
    internal HashSet<string>? Fields { get; set; }
    internal bool Contains(string name) => Fields?.Contains(name) ?? true;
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
        var libraryLayout = target.LibraryLayout is null ? null : CloneLayout(target.LibraryLayout);
        var dockLeft = target.DockLeft; var dockTop = target.DockTop;
        var homeDisplayId = target.HomeDisplayId;
        var docks = target.Docks.Select(CloneLayout).ToList();
        var downloadsLayout = CloneLayout(target.DownloadsLayout);
        var downloadsLayouts = target.DownloadsLayouts.Select(CloneLayout).ToList();
        var downloadsFolder = target.DownloadsFolder;
        var shareXFolder = target.ShareXWatchFolder;
        var shareXSince = target.ShareXWatchSinceUtc;
        var siteRoutes = target.SiteRoutes.ToList();
        var since = target.RoutingSinceUtc;
        Apply(source, target);
        target.Left = left; target.Top = top;
        target.LibraryLayout = libraryLayout;
        target.DockLeft = dockLeft; target.DockTop = dockTop;
        target.HomeDisplayId = homeDisplayId;
        target.Docks = docks;
        target.DownloadsLayout = downloadsLayout;
        target.DownloadsLayouts = downloadsLayouts;
        target.DownloadsFolder = downloadsFolder;
        target.ShareXWatchFolder = shareXFolder;
        target.ShareXWatchSinceUtc = shareXSince;
        target.SiteRoutes = siteRoutes;
        target.RoutingSinceUtc = since;
    }

    public static void ApplyPackage(SettingsPackage package, ShelfSettings target) =>
        ApplyPackage(package, target, SnapshotImportMode.Replace);

    public static void ApplyPackage(SettingsPackage package, ShelfSettings target, bool mergeSavedStyles, bool reserveDefaultSlot = false) =>
        Apply(PlanImport(package, target, mergeSavedStyles ? SnapshotImportMode.Merge : SnapshotImportMode.Replace,
            reserveDefaultSlot), target);

    public static void ApplyPackage(SettingsPackage package, ShelfSettings target, SnapshotImportMode mode) =>
        Apply(PlanImport(package, target, mode), target);

    // Plan the exact candidate first. No folders are opened, icons installed or preferences
    // written until the caller has reviewed this object and rechecked the live revision.
    public static ShelfSettings PlanImport(SettingsPackage package, ShelfSettings current, SnapshotImportMode mode,
        bool reserveDefaultSlot = false)
    {
        if (mode is not (SnapshotImportMode.Merge or SnapshotImportMode.Replace))
            throw new ArgumentOutOfRangeException(nameof(mode));
        ValidatePackage(package);
        var portable = IsDefaultsFormat(package.Format);
        var merge = mode == SnapshotImportMode.Merge;
        var next = Clone(current);
        if (portable || merge) ApplyDefaults(package.Settings, next);
        else Apply(package.Settings, next);

        if (merge)
        {
            // New scalars win, but old snapshots cannot reset controls unknown to their writer.
            foreach (var property in typeof(ShelfSettings).GetProperties().Where(p => p.CanWrite &&
                (InteractionSettings.AdditiveFields.Contains(p.Name) ||
                 p.Name is nameof(ShelfSettings.DockDirection) or nameof(ShelfSettings.MatchDownloadsDockSize))))
                if (!package.Contains(property.Name)) property.SetValue(next, property.GetValue(current));

            next.SavedStyles = MergeSavedStyles(current.SavedStyles, next.SavedStyles, reserveDefaultSlot);
            foreach (var (role, hash) in current.PngIcons) next.PngIcons[role] = hash;
        }

        // Portable copies and older snapshots cannot replace machine-only rules.
        // Never arm a rule from imported JSON, even if its exported cursor was active.
        if (portable || !package.Contains(nameof(ShelfSettings.SiteRoutes)))
            next.SiteRoutes = current.SiteRoutes.ToList();
        else if (merge)
        {
            var domains = current.SiteRoutes.Select(r => SiteRouting.NormalizeDomain(r.Domain)).ToHashSet(StringComparer.Ordinal);
            next.SiteRoutes.AddRange(package.Settings.SiteRoutes.Where(r => domains.Add(SiteRouting.NormalizeDomain(r.Domain))));
        }
        next.RoutingSinceUtc = next.SiteRoutes.SequenceEqual(current.SiteRoutes) ? current.RoutingSinceUtc : null;
        ValidateSettings(next);
        return next;
    }

    public static List<SavedStyle> MergeSavedStyles(IReadOnlyList<SavedStyle> existing, IReadOnlyList<SavedStyle> incoming, bool reserveDefaultSlot = false)
    {
        var merged = CloneStyles(existing);
        var hasDefault = merged.Any(style => style.IsDefault);
        if (merged.Count >= 20) return merged.Take(20).ToList();
        var candidates = CloneStyles(incoming);
        if (reserveDefaultSlot && !hasDefault && merged.Count + candidates.Count > 20)
            candidates = candidates.OrderByDescending(style => style.IsDefault).ToList();
        foreach (var candidate in candidates)
        {
            var effectiveLimit = reserveDefaultSlot && !hasDefault && !candidate.IsDefault ? 19 : 20;
            if (merged.Count >= effectiveLimit) continue;
            if (merged.Any(style => style.Id.Equals(candidate.Id, StringComparison.OrdinalIgnoreCase) ||
                style.Name.Equals(candidate.Name, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (candidate.IsDefault && hasDefault) candidate.IsDefault = false;
            else if (candidate.IsDefault) hasDefault = true;
            merged.Add(candidate);
        }
        return merged;
    }

    private static List<SavedStyle> CloneStyles(IReadOnlyList<SavedStyle> styles) =>
        JsonSerializer.Deserialize<List<SavedStyle>>(JsonSerializer.SerializeToUtf8Bytes(styles, Json), Json) ?? new();

    public static void ResetAllToDefaults(ShelfSettings target, bool preserveMachinePaths = true)
    {
        var defaults = new ShelfSettings();
        if (preserveMachinePaths) ApplyDefaults(defaults, target);
        else Apply(defaults, target);
    }

    public static IReadOnlyList<SettingChange> DescribeChanges(ShelfSettings current, ShelfSettings incoming, bool portableDefaultsOnly)
    {
        var changes = new List<SettingChange>();
        static string FormatValue(string name, object? value) => value switch
        {
            null => "unset",
            bool flag => flag ? "on" : "off",
            double number => number.ToString("0.##", CultureInfo.InvariantCulture),
            string text when text.Length == 0 => name.EndsWith("Color", StringComparison.Ordinal) ? "Theme" : "default",
            string text => text,
            _ => value.ToString() ?? ""
        };
        void Compare(string label, string key, object? before, object? after)
        {
            var beforeText = FormatValue(key, before);
            var afterText = FormatValue(key, after);
            if (!string.Equals(beforeText, afterText, StringComparison.Ordinal))
                changes.Add(new SettingChange(label, beforeText, afterText));
        }

        Compare("App theme", nameof(ShelfSettings.Theme), current.Theme, incoming.Theme);
        Compare("Shared background", nameof(ShelfSettings.SharedBackgroundColor), current.SharedBackgroundColor, incoming.SharedBackgroundColor);
        Compare("Accent", nameof(ShelfSettings.AccentColor), current.AccentColor, incoming.AccentColor);
        Compare("Dock palette", nameof(ShelfSettings.DockPalette), current.DockPalette, incoming.DockPalette);
        Compare("Dock color", nameof(ShelfSettings.DockColor), current.DockColor, incoming.DockColor);
        Compare("Library palette", nameof(ShelfSettings.LibraryPalette), current.LibraryPalette, incoming.LibraryPalette);
        Compare("Library color", nameof(ShelfSettings.LibraryColor), current.LibraryColor, incoming.LibraryColor);
        Compare("Animations", nameof(ShelfSettings.AnimationsEnabled), current.AnimationsEnabled, incoming.AnimationsEnabled);
        Compare("Motion style", nameof(ShelfSettings.MotionStyle), current.MotionStyle, incoming.MotionStyle);
        Compare("Animation duration", nameof(ShelfSettings.MotionDuration), current.MotionDuration, incoming.MotionDuration);
        Compare("Text size", nameof(ShelfSettings.FontSize), current.FontSize, incoming.FontSize);
        Compare("Row spacing", nameof(ShelfSettings.RowSpacing), current.RowSpacing, incoming.RowSpacing);
        Compare("Row corners", nameof(ShelfSettings.CornerRadius), current.CornerRadius, incoming.CornerRadius);
        Compare("Dock size", nameof(ShelfSettings.DockButtonSize), current.DockButtonSize, incoming.DockButtonSize);
        Compare("Match Downloads size", nameof(ShelfSettings.MatchDownloadsDockSize), current.MatchDownloadsDockSize, incoming.MatchDownloadsDockSize);
        Compare("Downloads icon size", nameof(ShelfSettings.DownloadsIconSize), current.DownloadsIconSize, incoming.DownloadsIconSize);
        Compare("Dock icon corners", nameof(ShelfSettings.DockTileRadius), current.DockTileRadius, incoming.DockTileRadius);
        Compare("Downloads icon corners", nameof(ShelfSettings.DownloadsTileRadius), current.DownloadsTileRadius, incoming.DownloadsTileRadius);
        Compare("Artwork corners", nameof(ShelfSettings.IconArtworkRadius), current.IconArtworkRadius, incoming.IconArtworkRadius);
        Compare("Expand clips", nameof(ShelfSettings.DockDirection), current.DockDirection, incoming.DockDirection);
        Compare("Maximum panel width", nameof(ShelfSettings.DockMaxWidth), current.DockMaxWidth, incoming.DockMaxWidth);
        Compare("Dock spacing", nameof(ShelfSettings.DockSpacing), current.DockSpacing, incoming.DockSpacing);
        Compare("Tray corners", nameof(ShelfSettings.DockRadius), current.DockRadius, incoming.DockRadius);
        Compare("Dock opacity", nameof(ShelfSettings.DockOpacity), current.DockOpacity, incoming.DockOpacity);
        Compare("Idle delay", nameof(ShelfSettings.DockIdleDelay), current.DockIdleDelay, incoming.DockIdleDelay);
        Compare("Idle fade", nameof(ShelfSettings.DockFadeDuration), current.DockFadeDuration, incoming.DockFadeDuration);
        Compare("Idle visibility", nameof(ShelfSettings.IdleDockOpacity), current.IdleDockOpacity, incoming.IdleDockOpacity);
        Compare("Collapse when idle", nameof(ShelfSettings.CollapseWhenIdle), current.CollapseWhenIdle, incoming.CollapseWhenIdle);
        Compare("Middle-click deletes", nameof(ShelfSettings.MiddleClickDeletes), current.MiddleClickDeletes, incoming.MiddleClickDeletes);
        Compare("Shake to show", nameof(ShelfSettings.ShakeToShow), current.ShakeToShow, incoming.ShakeToShow);
        Compare("Shake trigger", nameof(ShelfSettings.ShakeTrigger), current.ShakeTrigger, incoming.ShakeTrigger);
        Compare("Shake sensitivity", nameof(ShelfSettings.ShakeSensitivity), current.ShakeSensitivity, incoming.ShakeSensitivity);
        Compare("Show near pointer", nameof(ShelfSettings.ShakeNearPointer), current.ShakeNearPointer, incoming.ShakeNearPointer);
        Compare("Pause in fullscreen", nameof(ShelfSettings.ShakeIgnoreFullscreen), current.ShakeIgnoreFullscreen, incoming.ShakeIgnoreFullscreen);
        Compare("Downloads stack", nameof(ShelfSettings.DownloadsEnabled), current.DownloadsEnabled, incoming.DownloadsEnabled);
        Compare("Downloads source", nameof(ShelfSettings.DownloadsSource),
            portableDefaultsOnly ? current.EffectiveDownloadsSource : current.DownloadsSource,
            portableDefaultsOnly ? incoming.EffectiveDownloadsSource : incoming.DownloadsSource);
        Compare("Downloads width", nameof(ShelfSettings.DownloadsWidth), current.DownloadsWidth, incoming.DownloadsWidth);
        Compare("Visible rows", nameof(ShelfSettings.DownloadsRows), current.DownloadsRows, incoming.DownloadsRows);
        Compare("Row height", nameof(ShelfSettings.DownloadsRowHeight), current.DownloadsRowHeight, incoming.DownloadsRowHeight);
        Compare("Space between rows", nameof(ShelfSettings.DownloadsRowSpacing), current.DownloadsRowSpacing, incoming.DownloadsRowSpacing);
        Compare("Show download time", nameof(ShelfSettings.DownloadsShowTime), current.DownloadsShowTime, incoming.DownloadsShowTime);
        Compare("Always show folder button", nameof(ShelfSettings.DownloadsAlwaysShowFolder), current.DownloadsAlwaysShowFolder, incoming.DownloadsAlwaysShowFolder);
        Compare("Show in Explorer", nameof(ShelfSettings.DownloadsRevealMode), current.DownloadsRevealMode, incoming.DownloadsRevealMode);
        Compare("List opens", nameof(ShelfSettings.DownloadsDirection), current.DownloadsDirection, incoming.DownloadsDirection);
        Compare("Hover icon zoom", nameof(ShelfSettings.HoverIconScale), current.HoverIconScale, incoming.HoverIconScale);
        Compare("Hover text zoom", nameof(ShelfSettings.HoverTextScale), current.HoverTextScale, incoming.HoverTextScale);
        Compare("Hover response", nameof(ShelfSettings.HoverResponse), current.HoverResponse, incoming.HoverResponse);
        Compare("Inactive visibility", nameof(ShelfSettings.InactiveVisibility), current.InactiveVisibility, incoming.InactiveVisibility);
        Compare("Dim inactive labels", nameof(ShelfSettings.DimInactiveLabels), current.DimInactiveLabels, incoming.DimInactiveLabels);
        Compare("Dimming transition", nameof(ShelfSettings.DimmingDuration), current.DimmingDuration, incoming.DimmingDuration);
        Compare("Follow dock", nameof(ShelfSettings.LibraryFollowsDock), current.LibraryFollowsDock, incoming.LibraryFollowsDock);
        Compare("Auto-save clipboard", nameof(ShelfSettings.AutoSaveClipboard), current.AutoSaveClipboard, incoming.AutoSaveClipboard);
        Compare("Fetch dropped images", nameof(ShelfSettings.FetchDroppedImages), current.FetchDroppedImages, incoming.FetchDroppedImages);
        Compare("Receive ShareX", nameof(ShelfSettings.ShareXEnabled), current.ShareXEnabled, incoming.ShareXEnabled);
        Compare("ShareX target", nameof(ShelfSettings.ShareXHistoryOnly), current.ShareXHistoryOnly, incoming.ShareXHistoryOnly);
        Compare("Always on top", nameof(ShelfSettings.AlwaysOnTop), current.AlwaysOnTop, incoming.AlwaysOnTop);
        Compare("Start hidden", nameof(ShelfSettings.StartHidden), current.StartHidden, incoming.StartHidden);
        Compare("Alt+F4 hides to tray", nameof(ShelfSettings.CloseToTray), current.CloseToTray, incoming.CloseToTray);
        Compare("Mirror docks", nameof(ShelfSettings.MirrorDocks), current.MirrorDocks, incoming.MirrorDocks);
        Compare("All dock displays", nameof(ShelfSettings.AllDockDisplays), current.AllDockDisplays, incoming.AllDockDisplays);
        Compare("Mirror Downloads", nameof(ShelfSettings.MirrorDownloads), current.MirrorDownloads, incoming.MirrorDownloads);
        Compare("Window width", nameof(ShelfSettings.Width), current.Width, incoming.Width);
        Compare("Window height", nameof(ShelfSettings.Height), current.Height, incoming.Height);
        Compare("Downloads folder icon", nameof(ShelfSettings.UseDownloadsFolderIcon), current.UseDownloadsFolderIcon, incoming.UseDownloadsFolderIcon);
        Compare("Save bookmark icon", nameof(ShelfSettings.UseSaveBookmarkIcon), current.UseSaveBookmarkIcon, incoming.UseSaveBookmarkIcon);
        Compare("Monochrome line icons", nameof(ShelfSettings.UseMonochromeIcons), current.UseMonochromeIcons, incoming.UseMonochromeIcons);
        Compare("Custom icons", "Count", current.PngIcons.Count, incoming.PngIcons.Count);
        Compare("Saved styles", "Count", current.SavedStyles.Count, incoming.SavedStyles.Count);

        // Counts alone miss a replaced icon, rule, preset or monitor assignment.
        void CompareList(string label, object before, object after)
        {
            if (JsonSerializer.Serialize(before) != JsonSerializer.Serialize(after))
                changes.Add(new SettingChange(label, "current", "updated"));
        }
        CompareList("Icon assignments", current.PngIcons.OrderBy(p => p.Key), incoming.PngIcons.OrderBy(p => p.Key));
        CompareList("Preset contents", current.SavedStyles, incoming.SavedStyles);
        if (!portableDefaultsOnly)
        {
            Compare("Downloads folder", nameof(ShelfSettings.DownloadsFolder), current.DownloadsFolder, incoming.DownloadsFolder);
            Compare("ShareX watch folder", nameof(ShelfSettings.ShareXWatchFolder), current.ShareXWatchFolder, incoming.ShareXWatchFolder);
            Compare("Main display", nameof(ShelfSettings.HomeDisplayId), current.HomeDisplayId, incoming.HomeDisplayId);
            CompareList("Display layout", new { current.Docks, current.DownloadsLayout, current.DownloadsLayouts },
                new { incoming.Docks, incoming.DownloadsLayout, incoming.DownloadsLayouts });
            CompareList("Window positions", new { current.Left, current.Top, current.DockLeft, current.DockTop },
                new { incoming.Left, incoming.Top, incoming.DockLeft, incoming.DockTop });
            CompareList("ShareX watch start", current.ShareXWatchSinceUtc?.ToString("O") ?? "", incoming.ShareXWatchSinceUtc?.ToString("O") ?? "");
            Compare("Routing", nameof(ShelfSettings.RoutingSinceUtc), current.RoutingSinceUtc.HasValue, incoming.RoutingSinceUtc.HasValue);
            static Dictionary<string, string> RuleDetails(ShelfSettings settings) =>
                settings.SiteRoutes.ToDictionary(r => SiteRouting.NormalizeDomain(r.Domain),
                    r => $"{r.Folder} · {r.Template}" + (r.IncludeSubdomains ? " · includes subdomains" : ""));
            var before = RuleDetails(current);
            var after = RuleDetails(incoming);
            foreach (var domain in before.Keys.Union(after.Keys))
                Compare("Rule · " + domain, nameof(ShelfSettings.SiteRoutes), before.GetValueOrDefault(domain), after.GetValueOrDefault(domain));
        }
        return changes;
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
        portable.LibraryLayout = null;
        portable.HomeDisplayId = "";
        portable.Docks.Clear();
        portable.DownloadsLayout = new DockLayout();
        portable.DownloadsLayouts.Clear();
        portable.DownloadsFolder = "";
        // Resolve the user's source mode before clearing its machine-specific path.
        portable.DownloadsSource = snapshot.EffectiveDownloadsSource;
        portable.ShareXWatchFolder = "";
        portable.ShareXWatchSinceUtc = null;
        portable.SiteRoutes.Clear();
        portable.RoutingSinceUtc = null;
        return Export(portable, dataRoot, shareDefaults: true);
    }
    public static byte[] Export(ShelfSettings snapshot, string dataRoot) => Export(snapshot, dataRoot, false);

    private static byte[] Export(ShelfSettings snapshot, string dataRoot, bool shareDefaults)
    {
        ValidateFinite(snapshot);
        var exported = Clone(snapshot);
        // Keep v1 settings packages strictly compatible with prior ClipDrop builds that
        // deserialize ShelfSettings with UnmappedMemberHandling.Disallow.
        exported.LibraryLayout = null;
        var package = new SettingsPackage { Settings = exported };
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
        using var document = SnapshotJson.Open(bytes);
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
            .Where(p => p.CanWrite && !InteractionSettings.AdditiveFields.Contains(p.Name) && p.Name is not (nameof(ShelfSettings.SiteRoutes) or nameof(ShelfSettings.RoutingSinceUtc) or nameof(ShelfSettings.ShareXWatchFolder) or nameof(ShelfSettings.ShareXWatchSinceUtc) or nameof(ShelfSettings.DockDirection) or nameof(ShelfSettings.MatchDownloadsDockSize) or nameof(ShelfSettings.UseDownloadsFolderIcon) or nameof(ShelfSettings.UseSaveBookmarkIcon) or nameof(ShelfSettings.UseMonochromeIcons) or nameof(ShelfSettings.LibraryLayout)))
            .Any(p => !preferences.TryGetProperty(p.Name, out _)))
            throw new InvalidDataException("The settings snapshot is incomplete. Export it again from ClipDrop.");
        var package = document.RootElement.Deserialize<SettingsPackage>(Json)
            ?? throw new InvalidDataException("Settings file is empty.");
        package.Fields = preferences.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        if (!package.Contains(nameof(ShelfSettings.MatchDownloadsDockSize))) package.Settings.MatchDownloadsDockSize = false;
        ValidatePackage(package);
        return package;
    }
    internal static Dictionary<string, byte[]> CollectIconPayloads(IEnumerable<string> hashes, string dataRoot)
    {
        var icons = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        foreach (var hash in hashes.Distinct(StringComparer.Ordinal))
        {
            var path = Path.Combine(dataRoot, "icons", hash + ".png");
            RestorePaths.Check(Path.Combine(dataRoot, "icons"));
            RestorePaths.Check(path);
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
    private static void ValidatePackage(SettingsPackage package)
    {
        if (package.Format is not ("ClipDrop.Settings" or "ClipDrop.SettingsDefaults") || package.Version != 1)
            throw new NotSupportedException("Unsupported settings file. Use a matching ClipDrop version.");
        if (package.Settings is null || package.Icons is null || package.Icons.Count > 1344)
            throw new InvalidDataException("Settings file is incomplete.");
        ValidateSettings(package.Settings);
        ValidateIconPayloads(IconHashes(package.Settings), package.Icons);
    }
    public static void InstallIcons(SettingsPackage package, string dataRoot)
    {
        ValidatePackage(package);
        InstallIconPayloads(package.Icons, dataRoot);
    }
    internal static void InstallIconPayloads(Dictionary<string, byte[]> icons, string dataRoot)
    {
        if (icons.Count == 0) return;
        var root = Path.Combine(dataRoot, "icons");
        Directory.CreateDirectory(dataRoot);
        RestorePaths.EnsureDirectory(dataRoot, root);
        foreach (var icon in icons)
        {
            var path = Path.Combine(root, icon.Key + ".png");
            if (!File.Exists(path))
            {
                try { WriteAtomic(path, icon.Value, false); }
                catch (IOException) when (File.Exists(path)) { }
            }
            RestorePaths.Check(path);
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
        var length = file.Length;
        if (length > maximum) throw new InvalidDataException("File exceeds its size limit.");
        var bytes = GC.AllocateUninitializedArray<byte>((int)length);
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1) throw new InvalidDataException("File changed during the read.");
        return bytes;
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
