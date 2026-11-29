using System;
using System.Collections.Generic;
using System.IO;

namespace ClipDrop.Core;

public sealed partial class ShelfSettings
{
    public double DockTileRadius { get; set; } = SurfaceSizing.DefaultDockTileRadius;
    public double DownloadsTileRadius { get; set; } = 12;
    public double IconArtworkRadius { get; set; }
    public string ShakeTrigger { get; set; } = "Pointer";
    public double ShakeSensitivity { get; set; } = 50;
    public bool ShakeNearPointer { get; set; } = true;
    public bool ShakeIgnoreFullscreen { get; set; } = true;
    public double HoverIconScale { get; set; } = InteractionSettings.DefaultIconZoom;
    public double HoverTextScale { get; set; } = InteractionSettings.DefaultTextZoom;
    public double HoverResponse { get; set; } = InteractionSettings.DefaultHoverResponse;
    public double InactiveVisibility { get; set; } = InteractionSettings.DefaultInactiveVisibility;
    public bool DimInactiveLabels { get; set; } = true;
    public double DimmingDuration { get; set; } = InteractionSettings.DefaultDimmingDuration;
    public double DockIdleDelay { get; set; } = 80;
    public double DockFadeDuration { get; set; } = 360;
}

public sealed partial class AppearanceLayout
{
    // Null means absent in a legacy preset, preserving newer customizations.
    public double? DockTileRadius { get; set; }
    public double? DownloadsTileRadius { get; set; }
    public double? IconArtworkRadius { get; set; }
    public double? HoverIconScale { get; set; }
    public double? HoverTextScale { get; set; }
    public double? HoverResponse { get; set; }
    public double? InactiveVisibility { get; set; }
    public bool? DimInactiveLabels { get; set; }
    public double? DimmingDuration { get; set; }
    public double? DockIdleDelay { get; set; }
    public double? DockFadeDuration { get; set; }
}

public static class InteractionSettings
{
    public const double DefaultIconZoom = 25;
    public const double DefaultTextZoom = 11;
    public const double DefaultHoverResponse = 650;
    public const double DefaultInactiveVisibility = 2.5;
    public const double DefaultDimmingDuration = 280;
    public const double MaximumIconZoom = 200;
    public const double MinimumHoverResponse = 60;
    public const double MaximumHoverResponse = 1500;

    public static IReadOnlySet<string> AdditiveFields { get; } = new HashSet<string>(StringComparer.Ordinal) {
        "DockTileRadius", "DownloadsTileRadius", "IconArtworkRadius", "ShakeTrigger", "ShakeSensitivity", "ShakeNearPointer", "ShakeIgnoreFullscreen", "HoverIconScale", "HoverTextScale",
        "HoverResponse", "InactiveVisibility", "DimInactiveLabels", "DimmingDuration", "DockIdleDelay", "DockFadeDuration"
    };
    private static readonly (string Name, double Min, double Max)[] Ranges = {
        ("DockTileRadius", 0, 36), ("DownloadsTileRadius", 0, 32), ("IconArtworkRadius", 0, 36),
        ("ShakeSensitivity", 0, 100), ("HoverIconScale", 0, MaximumIconZoom), ("HoverTextScale", 0, 15), ("HoverResponse", MinimumHoverResponse, MaximumHoverResponse),
        ("InactiveVisibility", 0, 100), ("DimmingDuration", 0, 400), ("DockIdleDelay", 0, 3000), ("DockFadeDuration", 80, 1200)
    };
    public static void Validate(object source)
    {
        foreach (var (name, min, max) in Ranges)
            if (source.GetType().GetProperty(name)?.GetValue(source) is double value && (!double.IsFinite(value) || value < min || value > max))
                throw new InvalidDataException("Invalid interaction setting: " + name);
        if (source is ShelfSettings settings && settings.ShakeTrigger is not ("Pointer" or "Drag"))
            throw new InvalidDataException("Invalid shake gesture mode.");
    }
}
