using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class PanelSizeChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var folder = Path.Combine(root, "panel-sizing");
        var store = new StateStore(folder);
        var state = store.Load();
        state.Items.Add(ShelfItem.FromText("Preserve this clip"));
        var settings = state.Settings;
        settings.DockButtonSize = 27.5;
        settings.DownloadsIconSize = 59;
        settings.DockSpacing = 0;
        settings.AnimationsEnabled = false;
        settings.DownloadsLayouts.Add(new() { DisplayId = "screen", AnchorX = 400, AnchorY = 210 });
        var source = JsonNode.Parse(store.CaptureSnapshot(state))!;
        source["SchemaVersion"] = 12;
        source["Settings"]!.AsObject().Remove(nameof(ShelfSettings.MatchDownloadsDockSize));
        var previous = JsonSerializer.SerializeToUtf8Bytes(source);
        File.WriteAllBytes(Path.Combine(folder, "shelf.json"), previous);

        store = new StateStore(folder); state = store.Load(); settings = state.Settings;
        check(state.SchemaVersion == ShelfState.CurrentSchema && !settings.MatchDownloadsDockSize &&
            SurfaceSizing.DockButton(settings) == 27.5 && SurfaceSizing.Downloads(settings).IconSize == 59 &&
            state.Items.Single().Content == "Preserve this clip" && !settings.AnimationsEnabled && settings.DockSpacing == 0,
            "Schema12 keeps independent fractional sizes, explicit false and zero, and existing clips");
        store.Save(state);
        check(File.ReadAllBytes(Path.Combine(folder, $"shelf.json.schema-12-before-v{ShelfState.CurrentSchema}.bak")).SequenceEqual(previous),
            "The linked size opt-in keeps the exact schema12 recovery bytes");

        var legacyPreset = new AppearanceLayout { DownloadsIconSize = 60 };
        settings.MatchDownloadsDockSize = true;
        foreach (var size in new[] { 24d, 27.5, 48, 65.25, 72 })
        {
            settings.DockButtonSize = size;
            var actual = SurfaceSizing.Downloads(settings);
            var placement = DownloadsGeometry.Place(settings, 1220, 780, new(400, 210));
            var edge = size / 2 + 10;
            check(actual.IconSize == size && placement.AnchorX == 400 && placement.AnchorY == 210 &&
                placement.Left + edge == 400 && placement.Top + edge == 210 && settings.DownloadsIconSize == 59,
                "Linked size follows the full dock range while keeping the Downloads center and dormant override");
        }
        legacyPreset.Apply(settings);
        check(settings.MatchDownloadsDockSize && settings.DownloadsIconSize == 60 && SurfaceSizing.DownloadsButton(settings) == 72,
            "An older style can update its remembered separate size while preserving the current link");
        var layout = AppearanceLayout.Capture(settings);
        settings.MatchDownloadsDockSize = false;
        check(SurfaceSizing.DownloadsButton(settings) == 60, "Unlinking restores the separate size without changing the dock");
        layout.Apply(settings);
        store.Save(state);
        var reopened = new StateStore(folder).Load().Settings;
        var appearance = JsonSerializer.Deserialize<AppearancePackage>(AppearanceBundle.Export(reopened, folder, "2.5 Preview", true))!;
        check(reopened.MatchDownloadsDockSize && reopened.DownloadsLayouts.Single().AnchorX == 400 &&
            appearance.Layout.MatchDownloadsDockSize == true && appearance.Layout.DownloadsIconSize == 60 && appearance.Style.DockButtonSize == 72,
            "The link and separate override persist through reload and shareable appearance export");
        AppearanceLayout.Capture(new ShelfSettings()).Apply(reopened);
        check(reopened.MatchDownloadsDockSize && reopened.DownloadsIconSize == 44 && reopened.DownloadsLayouts.Single().AnchorY == 210,
            "Reset appearance restores linked sizing by default without resetting monitor anchors");

        var oldSettings = JsonNode.Parse(SettingsBundle.Export(settings, folder))!;
        oldSettings["Settings"]!.AsObject().Remove(nameof(ShelfSettings.MatchDownloadsDockSize));
        var imported = SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(oldSettings)).Settings;
        check(!imported.MatchDownloadsDockSize && imported.DownloadsIconSize == 60 && imported.DockButtonSize == 72,
            "Older complete settings exports still decode with independent sizing");
    }
}
