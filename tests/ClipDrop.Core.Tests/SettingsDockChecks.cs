using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class SettingsDockChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var settings = new ShelfSettings { DockSpacing = 19, AlwaysOnTop = false, DownloadsShowTime = false, ShareXHistoryOnly = true, DownloadsFolder = "private", DockDirection = "Left" };
        check(SettingDefaults.Value(() => settings.DockSpacing) == 4 && SettingDefaults.Value(() => settings.AlwaysOnTop) && SettingDefaults.Value(() => settings.DownloadsShowTime),
            "Scoped defaults come from canonical settings rather than current edited values");
        check(!SettingDefaults.Value(() => settings.AutoSaveClipboard) && SettingDefaults.Value(() => settings.DownloadsRowSpacing) == 0 &&
            SettingDefaults.Value(() => settings.ShareXHistoryOnly ? "History" : "Dock") == "Dock",
            "Default lookup preserves false and supports derived capture choices without changing the live settings");
        check(SettingDefaults.Value(() => settings.EffectiveDownloadsSource) == "Chrome" && settings.DownloadsFolder == "private" && settings.DockDirection == "Left",
            "Default evaluation never mutates private paths or current panel direction");
        check(ClipDockGeometry.OpensLeft("Auto", 850, 1000) && !ClipDockGeometry.OpensLeft("Auto", 150, 1000) &&
            ClipDockGeometry.OpensLeft("Left", 50, 1000) && !ClipDockGeometry.OpensLeft("Right", 950, 1000),
            "Auto opens toward available horizontal space with explicit left/right overrides");
        var stable = true; var bounded = true;
        foreach (var scale in new[] { 1d, 1.25, 1.5, 2, 3 })
        foreach (var origin in new[] { -2560d, 0, 3840 })
        foreach (var width in new[] { 80d, 260, 640 })
        {
            var work = 1920 * scale;
            foreach (var anchor in new[] { 60d, 900, 1800 })
            {
                var leftward = ClipDockGeometry.OpensLeft("Auto", anchor, 1920);
                var localSave = leftward ? width - 33 : 33;
                var x = ClipDockGeometry.Left(origin, work, width * scale, anchor, localSave, scale);
                bounded &= x >= origin && x + width * scale <= origin + work;
                var requested = origin + (anchor - localSave) * scale;
                if (requested >= origin && requested + width * scale <= origin + work)
                    stable &= Math.Abs(x + localSave * scale - (origin + anchor * scale)) < .00001;
            }
        }
        check(stable && bounded, "Save anchors remain physically stable across widths, negative monitor origins and125–300percent DPI while staying in the work area");
        check(ClipDockGeometry.Left(-1280, 400, 800, 380, 767, 1) == -1280,
            "Oversized docks keep a reachable origin when the display cannot contain the whole window");
        var layout = AppearanceLayout.Capture(settings); settings.DockDirection = "Right"; layout.Apply(settings);
        check(settings.DockDirection == "Left" && layout.Clone().EquivalentTo(layout), "Appearance presets roundtrip the exact panel expansion direction");
        new AppearanceLayout().Apply(settings);
        check(settings.DockDirection == "Auto" && settings.DownloadsFolder == "private", "Appearance reset restores automatic expansion without touching folder connections");
        var store = new StateStore(Path.Combine(root, "settings23")); var state = store.Load();
        state.Items.Add(ShelfItem.FromText("Preserved clip")); state.Settings.DockOpacity = 0; state.Settings.MiddleClickDeletes = false;
        state.Settings.Docks.Add(new() { DisplayId = "screen", OffsetX = 380, OffsetY = 120 });
        var legacy = JsonNode.Parse(store.CaptureSnapshot(state))!; legacy["SchemaVersion"] = 10; legacy["Settings"]!.AsObject().Remove("DockDirection");
        var old = JsonSerializer.SerializeToUtf8Bytes(legacy); File.WriteAllBytes(Path.Combine(store.Root, "shelf.json"), old);
        var upgradedStore = new StateStore(store.Root); var upgraded = upgradedStore.Load(); upgradedStore.Save(upgraded);
        check(upgraded.SchemaVersion == ShelfState.CurrentSchema && upgraded.Settings.DockDirection == "Auto" && upgraded.Settings.DockOpacity == 0 && !upgraded.Settings.MiddleClickDeletes &&
            upgraded.Settings.Docks.Single().OffsetX == 380 && upgraded.Items.Single().Content == "Preserved clip",
            "Schema10 migration preserves clips, zero/false choices and old positions while enabling automatic expansion");
        check(File.ReadAllBytes(Path.Combine(store.Root, "shelf.json.schema-10-before-v" + ShelfState.CurrentSchema + ".bak")).SequenceEqual(old),
            "Current upgrade retains the exact immutable schema10 bytes before writing new placement semantics");
        var backup = Path.Combine(root, "schema10-restore.clipdrop.zip"); BackupArchive.Create(store.Root, old, backup);
        check(BackupArchive.Preview(backup, upgradedStore.CaptureSnapshot(upgraded)).IdenticalClips == 1,
            "Old schema10 backup metadata remains inspectable against the migrated library");
        var oldBundle = JsonNode.Parse(SettingsBundle.Export(upgraded.Settings, store.Root))!; oldBundle["Settings"]!.AsObject().Remove("DockDirection");
        check(SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(oldBundle)).Settings.DockDirection == "Auto",
            "Previously issued complete settings files accept the additive default direction");
        var json = Encoding.UTF8.GetString(AppearanceBundle.Export(new ShelfSettings { DockDirection = "Left", DownloadsFolder = "PRIVATE_23" }, store.Root, "2.3 Preview", false));
        check(JsonSerializer.Deserialize<AppearancePackage>(json)!.Layout.DockDirection == "Left" && !json.Contains("PRIVATE_23"),
            "Copy appearance includes expansion direction while excluding private paths");
        upgraded.Settings.DockDirection = "Unsupported"; var rejected = false;
        try { StateStore.ReadSnapshot(upgradedStore.CaptureSnapshot(upgraded)); } catch (InvalidDataException) { rejected = true; }
        check(rejected, "Unsupported panel direction is rejected before state adoption");
    }
}
