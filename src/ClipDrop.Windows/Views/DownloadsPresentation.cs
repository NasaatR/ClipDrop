using System;
using System.Windows;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

// The floating list and non-expiring Settings sample share these exact metrics.
public static class DownloadsPresentation
{
    public static DownloadsSize Apply(FrameworkElement target, ShelfSettings settings)
    {
        var size = SurfaceSizing.Downloads(settings);
        void Set(string key, object value) { if (!target.Resources.Contains(key) || !Equals(target.Resources[key], value)) target.Resources[key] = value; }
        Set("DownloadsRowHeight", size.RowHeight);
        Set("DownloadsRowMargin", new Thickness(0, 0, 0, size.RowSpacing));
        Set("DownloadsIconSize", size.IconSize);
        Set("DownloadsCapsuleHeight", new GridLength(size.CapsuleHeight));
        var zoom = Motion.Allowed ? 1 + Motion.IconScale : 1;
        var icon = Math.Min(30, (size.RowHeight - 8) / zoom);
        Set("DownloadsPreviewSize", icon);
        Set("DownloadsPreviewSlot", new GridLength(Math.Ceiling(icon * zoom) + 7));
        Set("DownloadsActionSize", Math.Clamp(size.RowHeight - 6, 22, 30));
        Set("DownloadsNameFontSize", 13d);
        Set("DownloadsGlyphSize", SurfaceSizing.PanelGlyph(size.IconSize));
        Set("ArtworkCorners", settings.IconArtworkRadius);
        Set("DownloadsCapsuleRadius", new CornerRadius(SurfaceSizing.DownloadsCorner(settings)));
        Set("DownloadsTimeVisibility", settings.DownloadsShowTime ? Visibility.Visible : Visibility.Collapsed);
        Set("DownloadsFolderTooltip", settings.DownloadsRevealMode == "WindowsExplorer" ? "Show in Windows Explorer · select file" : "Show in Explorer · uses your default file manager");
        Set("DownloadsAlwaysShowFolder", settings.DownloadsAlwaysShowFolder);
        return size;
    }
}
