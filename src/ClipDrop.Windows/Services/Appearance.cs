using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using ClipDrop.Core;
namespace ClipDrop.Windows.Services;
public static class Appearance
{
    private sealed class Applied
    {
        public string Palette = "";
        public string Feedback = "";
        public Color Raised, Ink, Muted;
        public long IconRevision = -1;
        public Dictionary<string, (string? Hash, string Asset, bool Monochrome)>? IconChoices;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ResourceDictionary, Applied> AppliedStyles = new();
    public static double Bound(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    public static void Apply(ShelfSettings settings)
    {
        Motion.Configure(settings);
        Motion.Enabled = settings.AnimationsEnabled;
        var resources = Application.Current.Resources;
        ApplyTo(resources, settings, settings.Theme, settings.BackgroundFor());
        var applied = AppliedStyles.GetOrCreateValue(resources);
        var choices = applied.IconChoices ??= new(StringComparer.Ordinal);
        if (applied.IconRevision != IconAssets.Revision)
        {
            choices.Clear();
            applied.IconRevision = IconAssets.Revision;
        }
        ShellFileIcons.UseMonochromeIcons = settings.UseMonochromeIcons;
        foreach (var role in Views.AppIcon.Roles)
        {
            settings.PngIcons.TryGetValue(role.Key, out var hash);
            var asset = role.Key switch
            {
                "Downloads" when settings.UseDownloadsFolderIcon => IconAssets.DownloadsFolder,
                "Save" when settings.UseSaveBookmarkIcon => IconAssets.SaveBookmark,
                _ => role.Key
            };
            var choice = (hash, asset, settings.UseMonochromeIcons);
            if (choices.TryGetValue(role.Key, out var previous) && previous == choice) continue;
            var key = "IconImage." + role.Key;
            var image = IconAssets.Get(hash, settings.UseMonochromeIcons) ?? IconAssets.Default(asset, settings.UseMonochromeIcons);
            if (!ReferenceEquals(resources[key], image)) resources[key] = image;
            choices[role.Key] = choice;
        }
    }
    public static void Apply(ShelfSettings settings, FrameworkElement surface, bool dock = false)
    {
        Apply(settings);
        var palette = dock ? settings.DockPalette : settings.LibraryPalette;
        ApplyTo(surface.Resources, settings, palette == "Shared" ? settings.Theme : palette, settings.BackgroundFor(dock));
    }
    public static Color Mix(Color a, Color b, double weight) => Color.FromRgb(
        (byte)Math.Round(a.R * (1 - weight) + b.R * weight), (byte)Math.Round(a.G * (1 - weight) + b.G * weight), (byte)Math.Round(a.B * (1 - weight) + b.B * weight));
    public static double Luminance(Color color)
    {
        static double Channel(byte value) { var v = value / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
        return .2126 * Channel(color.R) + .7152 * Channel(color.G) + .0722 * Channel(color.B);
    }
    public static double Contrast(Color a, Color b) => (Math.Max(Luminance(a), Luminance(b)) + .05) / (Math.Min(Luminance(a), Luminance(b)) + .05);
    private static Color Read(string value) => (Color)ColorConverter.ConvertFromString(ThemeColors.Neutral(value));
    private static void ApplyTo(ResourceDictionary resources, ShelfSettings settings, string palette, string custom)
    {
        var applied = AppliedStyles.GetOrCreateValue(resources);
        var paletteKey = string.Join("|", palette, custom, settings.AccentColor);
        if (applied.Palette != paletteKey)
        {
            ApplyPalette(resources, settings, palette, custom, applied);
            applied.Palette = paletteKey;
        }

        var radius = new CornerRadius(Bound(settings.CornerRadius, 0, 24, 8));
        if (!Equals(resources["ItemRadius"], radius)) resources["ItemRadius"] = radius;
        var feedbackKey = string.Join("|", paletteKey, settings.InactiveVisibility, settings.DimInactiveLabels,
            settings.HoverIconScale, settings.HoverTextScale, settings.HoverResponse, settings.DimmingDuration, settings.AnimationsEnabled);
        if (applied.Feedback == feedbackKey) return;

        var requestedOpacity = Bound(settings.InactiveVisibility, 0, 100, InteractionSettings.DefaultInactiveVisibility) / 100;
        var dimOpacity = settings.DimInactiveLabels ? requestedOpacity : 1;
        var raised = applied.Raised;
        while (dimOpacity < 1 && (Contrast(Mix(raised, applied.Ink, dimOpacity), raised) < 4.5 ||
            Contrast(Mix(raised, applied.Muted, dimOpacity), raised) < 4.5))
            dimOpacity = Math.Min(1, dimOpacity + .02);

        if (!Equals(resources["DownloadsDimOpacity"], dimOpacity)) resources["DownloadsDimOpacity"] = dimOpacity;
        if (!Equals(resources["DownloadsIconDimOpacity"], requestedOpacity)) resources["DownloadsIconDimOpacity"] = requestedOpacity;
        resources["DownloadsFeedbackVersion"] = feedbackKey;
        applied.Feedback = feedbackKey;
    }

    private static void ApplyPalette(ResourceDictionary resources, ShelfSettings settings, string palette, string custom, Applied applied)
    {
        var bg = Read(ThemeColors.Background(palette));
        if (AppearanceStyle.TryColor(custom, out var normalized) && normalized.Length > 0) bg = Read(normalized);
        var light = Luminance(bg) > .179;
        var ink = Read(light ? "#000000" : "#FFFFFF");
        var accent = Read(light ? ThemeColors.LightAutoAccent : "#FFFFFF");
        if (AppearanceStyle.TryColor(settings.AccentColor, out normalized) && normalized.Length > 0) accent = Read(normalized);
        // A custom accent always keeps a readable foreground on its own button.
        var onAccent = Read(Luminance(accent) > .179 ? "#000000" : "#FFFFFF");
        Color Background(Color value)
        {
            var away = Read(light ? "#FFFFFF" : "#000000");
            for (var i = 0; i < 20 && Contrast(value, ink) < 4.5; i++) value = Mix(value, away, .12);
            return value;
        }
        var raised = Background(Mix(bg, ink, .055));
        var muted = Mix(bg, ink, .70);
        for (var i = 0; i < 20 && (Contrast(muted, bg) < 4.5 || Contrast(muted, raised) < 4.5); i++) muted = Mix(muted, ink, .12);
        var controlStroke = Mix(bg, ink, light ? .46 : .42);
        for (var i = 0; i < 20 && (Contrast(controlStroke, bg) < 3.05 || Contrast(controlStroke, raised) < 3.05); i++) controlStroke = Mix(controlStroke, ink, .12);
        applied.Raised = raised;
        applied.Ink = ink;
        applied.Muted = muted;
        foreach (var pair in new Dictionary<string, Color> {
            ["Surface"] = bg, ["Raised"] = raised, ["Hover"] = Background(Mix(bg, ink, light ? .12 : .13)),
            ["Control"] = Background(Mix(raised, ink, .06)), ["Stroke"] = Mix(bg, ink, .16), ["ControlStroke"] = controlStroke,
            ["Ink"] = ink, ["Muted"] = muted,
            ["Selected"] = Background(Mix(raised, accent, .22)), ["Accent"] = accent, ["OnAccent"] = onAccent })
        {
            if (resources[pair.Key] is SolidColorBrush existing && existing.Color == pair.Value) continue;
            var brush = new SolidColorBrush(pair.Value);
            brush.Freeze();
            resources[pair.Key] = brush;
        }
    }
}
