using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json;

namespace ClipDrop.Core;

public sealed class AppearancePackage
{
    public string Format { get; set; } = "ClipDrop.Appearance";
    public int Version { get; set; } = 1;
    public string ProductVersion { get; set; } = "";
    public string SourceScope { get; set; } = "Personal";
    public string Persistence { get; set; } = "Pending";
    public Dictionary<string, string> Units { get; set; } = new() { ["Sizes"] = "DIP", ["DownloadsRows"] = "count", ["Opacity"] = "percent", ["MotionDuration"] = "ms", ["Colors"] = "sRGB HEX or empty for inherited", ["HoverIconScale"] = "percent", ["HoverTextScale"] = "percent", ["InactiveVisibility"] = "percent", ["HoverResponse"] = "ms", ["DimmingDuration"] = "ms", ["DockIdleDelay"] = "ms", ["DockFadeDuration"] = "ms" };
    public AppearanceStyle Style { get; set; } = new();
    public AppearanceLayout Layout { get; set; } = new();
    public Dictionary<string, byte[]> Icons { get; set; } = new();
    public Dictionary<string, string> ResolvedColors { get; set; } = new();
}

public static class AppearanceBundle
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, MaxDepth = 20, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static byte[] Export(ShelfSettings settings, string dataRoot, string productVersion, bool saved)
    {
        // Build from the allowlisted visual DTOs, never serialize ShelfSettings
        // into the shareable snapshot. Reuse verified PNG packaging only.
        var visual = new ShelfSettings(); settings.Snapshot().CopyTo(visual);
        var layout = AppearanceLayout.Capture(settings); layout.Apply(visual);
        SettingsBundle.ValidateSettings(visual);
        var icons = SettingsBundle.CollectIconPayloads(visual.PngIcons.Values, dataRoot);
        var package = new AppearancePackage { ProductVersion = productVersion, Persistence = saved ? "Saved" : "Pending",
            Style = visual.Snapshot(), Layout = layout, Icons = icons, ResolvedColors = ThemeColors.Resolve(visual) };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(package, Json);
        if (bytes.Length > SettingsBundle.MaximumBytes) throw new InvalidDataException("Appearance snapshot exceeds 64 MB. Export smaller custom icons first.");
        return bytes;
    }
    public static AppearancePackage Decode(byte[] bytes)
    {
        if (bytes.Length > SettingsBundle.MaximumBytes) throw new InvalidDataException("Appearance snapshot exceeds 64 MB.");
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("Format", out var format) ||
            !document.RootElement.TryGetProperty("Version", out var version) ||
            new[] { "Style", "Layout", "Icons" }.Any(name => !document.RootElement.TryGetProperty(name, out _)))
            throw new InvalidDataException("Appearance snapshot is incomplete.");
        if (format.ValueKind != JsonValueKind.String || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var versionNumber))
            throw new InvalidDataException("Appearance snapshot is incomplete.");
        if (format.GetString() != "ClipDrop.Appearance" || versionNumber != 1)
            throw new NotSupportedException("Copy appearance from a compatible ClipDrop version.");
        var package = document.RootElement.Deserialize<AppearancePackage>(Json)
            ?? throw new InvalidDataException("Appearance snapshot is incomplete.");
        Validate(package);
        return package;
    }

    public static void InstallIcons(AppearancePackage package, string dataRoot)
    {
        Validate(package);
        SettingsBundle.InstallIconPayloads(package.Icons, dataRoot);
    }

    private static void Validate(AppearancePackage package)
    {
        if (package.Style?.PngIcons is null || package.Layout is null || package.Icons is null)
            throw new InvalidDataException("Appearance snapshot is incomplete.");
        var visual = new ShelfSettings();
        package.Style.CopyTo(visual);
        package.Layout.Validate();
        package.Layout.Apply(visual);
        SettingsBundle.ValidateSettings(visual);
        SettingsBundle.ValidateIconPayloads(visual.PngIcons.Values, package.Icons);
    }

    public static void SaveDefault(ShelfSettings settings)
    {
        var preset = settings.SavedStyles.SingleOrDefault(style => style.IsDefault);
        if (preset is null)
        {
            if (settings.SavedStyles.Count >= 20) throw new InvalidOperationException("Remove an unused preset before saving a default.");
            var name = "My default";
            for (var suffix = 2; settings.SavedStyles.Any(style => style.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); suffix++)
                name = "My default " + suffix;
            preset = new SavedStyle { Name = name, IsDefault = true };
            settings.SavedStyles.Add(preset);
        }
        preset.Style = settings.Snapshot();
        preset.Layout = AppearanceLayout.Capture(settings);
    }

    public static bool RestoreDefault(ShelfSettings settings)
    {
        var preset = settings.SavedStyles.SingleOrDefault(style => style.IsDefault);
        if (preset is null) return false;
        preset.Style.CopyTo(settings);
        preset.Layout?.Apply(settings);
        return true;
    }

}
