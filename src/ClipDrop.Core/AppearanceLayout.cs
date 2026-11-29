using System;
using System.IO;
using System.Text.Json;

namespace ClipDrop.Core;

// Portable visual values, deliberately separate from capture policy, paths,
// screen identities and device-specific window positions.
public sealed partial class AppearanceLayout
{
    public bool AnimationsEnabled { get; set; } = true;
    public double MotionDuration { get; set; } = 240;
    public string MotionStyle { get; set; } = "Spring";
    public double DockMaxWidth { get; set; } = 640;
    public string DockDirection { get; set; } = "Auto";
    public bool CollapseWhenIdle { get; set; } = true;
    public double DownloadsWidth { get; set; } = 272;
    public double DownloadsRows { get; set; } = SurfaceSizing.DefaultRows;
    public double DownloadsRowHeight { get; set; } = SurfaceSizing.DefaultRowHeight;
    public double DownloadsIconSize { get; set; } = 44;
    public bool? MatchDownloadsDockSize { get; set; }
    public double DownloadsRowSpacing { get; set; } = SurfaceSizing.DefaultRowSpacing;
    public bool DownloadsShowTime { get; set; } = true;
    public bool DownloadsAlwaysShowFolder { get; set; }
    public string DownloadsDirection { get; set; } = "Auto";

    public static AppearanceLayout Capture(ShelfSettings settings)
    {
        var result = new AppearanceLayout();
        foreach (var property in typeof(AppearanceLayout).GetProperties())
            property.SetValue(result, typeof(ShelfSettings).GetProperty(property.Name)!.GetValue(settings));
        return result;
    }
    public void Apply(ShelfSettings settings)
    {
        Validate();
        foreach (var property in typeof(AppearanceLayout).GetProperties())
            if (property.GetValue(this) is { } value) typeof(ShelfSettings).GetProperty(property.Name)!.SetValue(settings, value);
    }
    public AppearanceLayout Clone() => JsonSerializer.Deserialize<AppearanceLayout>(JsonSerializer.Serialize(this))!;
    public bool Matches(AppearanceLayout current)
    {
        foreach (var property in typeof(AppearanceLayout).GetProperties())
            if (property.GetValue(this) is { } value && !Equals(value, property.GetValue(current))) return false;
        return true;
    }
    public bool EquivalentTo(AppearanceLayout other) => JsonSerializer.Serialize(this) == JsonSerializer.Serialize(other);
    public void Validate()
    {
        InteractionSettings.Validate(this);
        foreach (var property in typeof(AppearanceLayout).GetProperties())
            if (property.GetValue(this) is double number && (!double.IsFinite(number) || number < 0 || number > 100000))
                throw new InvalidDataException("Invalid appearance layout value: " + property.Name);
        if (MotionStyle is not ("Soft" or "Spring") || DockDirection is not ("Auto" or "Left" or "Right") || DownloadsDirection is not ("Auto" or "Above" or "Below"))
            throw new InvalidDataException("Unsupported appearance layout choice.");
    }
}
