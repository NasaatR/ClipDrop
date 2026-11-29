using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class Interaction27Checks
{
    private static int Waves(double sensitivity, double amplitude, int legMs = 120, int legs = 4,
        double angle = 0, double scale = 1, double drift = 0, int tick = 10)
    {
        var detector = new ShakeDetector();
        var count = 0;
        for (var t = 0; t <= legMs * legs; t += tick)
        {
            var phase = (t % (2 * legMs)) / (double)legMs;
            var along = amplitude * (1 - Math.Abs(phase - 1));
            var x = along * Math.Cos(angle) - drift * t * Math.Sin(angle);
            var y = along * Math.Sin(angle) + drift * t * Math.Cos(angle);
            if (detector.Push(x * scale, y * scale, t, ShakeDetector.StrokeDistance(sensitivity) * scale)) count++;
        }
        return count;
    }

    public static void Run(string root, Action<bool, string> check)
    {
        check(Waves(100, 30) == 0 && Waves(50, 50) == 0, "Tiny wiggles and ordinary pointer corrections cannot summon Dock");
        check(Waves(100, 55) == 1 && Waves(50, 55) == 0 && Waves(0, 55) == 0, "The same recorded path triggers only at high sensitivity");
        check(Waves(50, 115) == 1 && Waves(0, 115) == 0 && Waves(0, 175) == 1, "Normal and deliberate settings accept distinctly different travel");
        check(new[] { 0, 25, 50, 75, 100 }.All(s => Waves(s, 210, tick: 20) == 1),
            "Wide, deliberate shakes remain valid across the whole sensitivity range");
        check(Waves(50, 130, legMs: 480) == 0 && Waves(50, 130, legs: 3) == 0, "Slow pointing and incomplete gestures stay quiet");
        check(Waves(50, 130, drift: .8) == 0, "Drifting zigzags do not count as reciprocation along one line");
        check(Waves(50, 130, legs: 56) == 1, "A sustained shake does not move the dock again after the cooldown");
        foreach (var dpi in new[] { 1d, 1.25, 1.5, 2, 3 })
            check(Waves(50, 130, angle: Math.PI / 4, scale: dpi, tick: 20) == 1 &&
                Waves(50, 72, angle: Math.PI / 2, scale: dpi, tick: 20) == 0, "Real timer cadence and DPI keep the same physical-to-logical gesture mapping");

        var store = new StateStore(Path.Combine(root, "corners27"));
        var state = store.Load(); state.Items.Add(ShelfItem.FromText("saved item"));
        var legacy = JsonNode.Parse(store.CaptureSnapshot(state))!;
        legacy["SchemaVersion"] = 13;
        foreach (var key in new[] { "DockTileRadius", "DownloadsTileRadius", "IconArtworkRadius" }) legacy["Settings"]!.AsObject().Remove(key);
        var original = JsonSerializer.SerializeToUtf8Bytes(legacy);
        File.WriteAllBytes(Path.Combine(store.Root, "shelf.json"), original);
        store = new StateStore(store.Root); state = store.Load(); store.Save(state);
        var s = state.Settings;
        check(s.DockTileRadius == 10 && s.DownloadsTileRadius == 12 && s.IconArtworkRadius == 0 && state.Items.Single().Content == "saved item" &&
            File.ReadAllBytes(Path.Combine(store.Root, $"shelf.json.schema-13-before-v{ShelfState.CurrentSchema}.bak")).SequenceEqual(original),
            "Legacy shelves receive default tile shape, preserve uncropped artwork and keep exact schema13 recovery bytes");
        s.MatchDownloadsDockSize = false; s.DockButtonSize = 24; s.DockTileRadius = 36; s.DownloadsTileRadius = 0; s.IconArtworkRadius = 6;
        check(SurfaceSizing.DockCorner(s) == 12 && SurfaceSizing.DownloadsCorner(s) == 0, "Outer radii clamp to half the button while explicit square corners survive");
        s.MatchDownloadsDockSize = true;
        check(SurfaceSizing.DownloadsCorner(s) == 12 && s.DownloadsTileRadius == 0, "Matching inherits the effective corner and keeps the separate preference");
        var copy = JsonSerializer.Deserialize<AppearancePackage>(AppearanceBundle.Export(s, store.Root, "2.7 Preview", true))!;
        var restored = new ShelfSettings(); copy.Layout.Apply(restored);
        check(restored.IconArtworkRadius == 6 && restored.DockTileRadius == 36 && restored.DownloadsTileRadius == 0 && restored.MatchDownloadsDockSize, "Copy appearance and named layouts round-trip the artwork and tile radii");
        new AppearanceLayout().Apply(restored);
        check(restored.DockTileRadius == 36 && restored.IconArtworkRadius == 6, "An older preset without radii preserves custom rounding");
        var full = SettingsBundle.Decode(SettingsBundle.Export(s, store.Root)).Settings;
        check(full.IconArtworkRadius == 6 && full.DownloadsTileRadius == 0, "Full settings transfer also preserves explicit zero and artwork radius");
    }
}
