using System;

namespace ClipDrop.Core;

public readonly record struct DownloadsSize(double Width, double Height, int Rows, double RowHeight, double IconSize)
{
    public double CapsuleHeight => IconSize + 20;
    public double RowSpacing { get; init; }
    public double RowStride => RowHeight + RowSpacing;
}

public static class SurfaceSizing
{
    private static double Bound(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    public const int DefaultRows = 5;
    public const double DefaultRowHeight = 45;
    public const double DefaultRowSpacing = 0;
    public const double DefaultTrayRadius = 14;
    public const double DefaultDockTileRadius = 10;
    public const double DockMinimum = 24;
    public const double DockMaximum = 72;
    public const double DownloadsMinimum = 32;
    public const double DownloadsMaximum = 64;

    public static double DockButton(ShelfSettings settings) => Bound(settings.DockButtonSize, DockMinimum, DockMaximum, 36);
    public static double DownloadsButton(ShelfSettings settings) => settings.MatchDownloadsDockSize
        ? DockButton(settings)
        : Bound(settings.DownloadsIconSize, DownloadsMinimum, DownloadsMaximum, 44);
    public static double PanelGlyph(double buttonSize) => Math.Round(buttonSize * .54);
    public static double ClipThumbnail(double buttonSize) => Math.Round(buttonSize * .73);
    public static double DockCorner(ShelfSettings settings) => Math.Min(Bound(settings.DockTileRadius, 0, 36, DefaultDockTileRadius), DockButton(settings) / 2);
    public static double DownloadsCorner(ShelfSettings settings) => settings.MatchDownloadsDockSize
        ? DockCorner(settings)
        : Math.Min(Bound(settings.DownloadsTileRadius, 0, 32, 12), DownloadsButton(settings) / 2);

    public static DownloadsSize Downloads(ShelfSettings settings)
    {
        var rows = (int)Math.Round(Bound(settings.DownloadsRows, 4, 20, DefaultRows));
        var row = Bound(settings.DownloadsRowHeight, 28, 52, DefaultRowHeight);
        var icon = DownloadsButton(settings);
        var gap = Bound(settings.DownloadsRowSpacing, 0, 12, DefaultRowSpacing);
        return new(Bound(settings.DownloadsWidth, 220, 480, 272), rows * (row + gap) + icon + 90, rows, row, icon) { RowSpacing = gap };
    }
}
