using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class Interaction24Checks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var monotonic = true; var previous = -1d;
        for (var i = 0; i <= 1000; i++)
        {
            var value = i / 10d; var position = SliderScale.Position(value, 0, 100, 2);
            monotonic &= position >= previous && Math.Abs(SliderScale.Value(position, 0, 100, 2) - value) < 1e-9; previous = position;
        }
        check(monotonic && Math.Abs(SliderScale.Position(1, 0, 100, 2) - .1) < 1e-10 && Math.Abs(SliderScale.Position(4, 0, 100, 2) - .2) < 1e-10,
            "Fine color scale gives the lowest four percent a fifth of the rail, roundtrips all values and stays monotonic");
        check(SliderScale.Value(-1, 0, 100, 2) == 0 && SliderScale.Value(2, 0, 100, 2) == 100 && SliderScale.Value(.25, 10, 20) == 12.5,
            "Pointer overshoot clamps exact endpoints while ordinary size sliders retain a linear scale");
        var detector = new ShakeDetector(); long time = 10000; double point = 0; var triggers = 0;
        void Stroke(double target, bool vertical = false, bool eligible = true)
        {
            var direction = Math.Sign(target - point);
            while (Math.Abs(target - point) > .001) { point += direction * Math.Min(3, Math.Abs(target - point)); time += 10; if (detector.Push(vertical ? 200 : point, vertical ? point : 300, time, 30, eligible)) triggers++; }
        }
        detector.Push(0, 300, time, 30); Stroke(36); Stroke(0); Stroke(36); Stroke(0);
        check(triggers == 1, "A smooth shake accumulates three-pixel samples and reveals once after three real reversals");
        Stroke(36); Stroke(0); Stroke(36); Stroke(0);
        check(triggers == 1, "Repeated movement during the two-second cooldown cannot toggle or retrigger the panel");
        time += 2200; detector.ResetMovement(); point = 0; detector.Push(200, 0, time, 30);
        Stroke(36, true); Stroke(0, true); Stroke(36, true); Stroke(0, true);
        check(triggers == 2, "Vertical shaking works again after cooldown and an idle sample gap");
        detector = new(); triggers = 0; point = 0; time += 3000; detector.Push(0, 300, time, 30);
        Stroke(180); Stroke(0, eligible: false); Stroke(36); Stroke(0);
        check(triggers == 0, "One-way travel and ineligible movement cannot contribute stale turns to a later gesture");
        detector = new(); var jitter = false;
        for (var i = 0; i < 500; i++) jitter |= detector.Push(500 + Math.Sin(i) * 5, 400 + Math.Cos(i) * 5, time + i * 20, 12);
        check(!jitter && ShakeDetector.StrokeDistance(100) < ShakeDetector.StrokeDistance(0), "Pointer jitter never reveals the dock even at maximum sensitivity");
        detector = new(); point = 0; triggers = 0; time += 20000; detector.Push(0, 300, time, 30);
        Stroke(36); Stroke(0); time += 700; Stroke(36); Stroke(0);
        check(triggers == 0, "A pause between reversals expires the gesture instead of joining separate ordinary movements");
        var fast = new HoverTransition(0, 0, 1) { Duration = .06 }; var slow = fast with { Duration = .6 };
        check(fast.Sample(.02).Position > slow.Sample(.02).Position && fast.Sample(.06) == new MotionSample(1, 0) && slow.Retarget(.02, 0).Duration == .6,
            "Configurable hover response changes real settling time and preserves its duration through interruption");
        var settings = new ShelfSettings { HoverIconScale = 0, HoverTextScale = 0, InactiveVisibility = 0, DimInactiveLabels = false, DimmingDuration = 0, DockIdleDelay = 0, DockFadeDuration = 80, ShakeSensitivity = 0, ShakeIgnoreFullscreen = false, DownloadsFolder = "PRIVATE_24", ShakeTrigger = "Drag" };
        var layout = AppearanceLayout.Capture(settings); var current = new ShelfSettings(); layout.Apply(current);
        check(current.HoverIconScale == 0 && current.InactiveVisibility == 0 && !current.DimInactiveLabels && current.DockIdleDelay == 0 && layout.Clone().EquivalentTo(layout),
            "Appearance capture and restore preserve exact zero/false feedback and idle controls");
        var oldLayout = JsonNode.Parse(JsonSerializer.Serialize(layout))!.AsObject();
        foreach (var name in InteractionSettings.AdditiveFields) oldLayout.Remove(name);
        var legacyLayout = JsonSerializer.Deserialize<AppearanceLayout>(oldLayout.ToJsonString())!;
        current.HoverResponse = 90; current.HoverTextScale = 8; legacyLayout.Apply(current);
        check(current.HoverResponse == 90 && current.HoverTextScale == 8 && legacyLayout.Matches(AppearanceLayout.Capture(current)),
            "Old named presets leave newer feedback choices intact and still match their explicitly stored values");
        AppearanceLayout.Capture(new ShelfSettings()).Apply(current);
        check(current.HoverResponse == 650 && current.HoverIconScale == 25 && current.DimInactiveLabels,
            "Complete appearance reset explicitly restores new feedback defaults rather than treating them as absent legacy fields");
        var store = new StateStore(Path.Combine(root, "interaction24")); var state = store.Load(); state.Settings = settings; state.Items.Add(ShelfItem.FromText("Keep schema11 data"));
        var node = JsonNode.Parse(store.CaptureSnapshot(state))!; node["SchemaVersion"] = 11;
        foreach (var name in InteractionSettings.AdditiveFields) node["Settings"]!.AsObject().Remove(name);
        var original = Encoding.UTF8.GetBytes(node.ToJsonString()); File.WriteAllBytes(Path.Combine(store.Root, "shelf.json"), original);
        var upgrade = new StateStore(store.Root); var loaded = upgrade.Load(); upgrade.Save(loaded);
        check(loaded.SchemaVersion == ShelfState.CurrentSchema && loaded.Settings.HoverResponse == 650 && loaded.Settings.ShakeTrigger == "Pointer" && loaded.Items.Single().Content == "Keep schema11 data" && loaded.Settings.DownloadsFolder == "PRIVATE_24",
            "Schema11 gains interaction defaults while preserving clips and existing user connections");
        var recovery = Path.Combine(store.Root, $"shelf.json.schema-11-before-v{ShelfState.CurrentSchema}.bak");
        check(File.ReadAllBytes(recovery).SequenceEqual(original), "The current migration retains the exact issued schema11 bytes before its first write");
        state.Settings = settings; store.Save(state); var reopened = new StateStore(store.Root).Load().Settings;
        check(reopened.ShakeTrigger == "Drag" && reopened.ShakeSensitivity == 0 && !reopened.ShakeIgnoreFullscreen && reopened.HoverTextScale == 0 && reopened.DimmingDuration == 0,
            "New shake and appearance preferences survive save/restart without replacing zero or false");
        var package = JsonNode.Parse(SettingsBundle.Export(settings, store.Root))!;
        foreach (var name in InteractionSettings.AdditiveFields) package["Settings"]!.AsObject().Remove(name);
        check(SettingsBundle.Decode(Encoding.UTF8.GetBytes(package.ToJsonString())).Settings.HoverResponse == 650,
            "Previously exported complete settings remain accepted with the new additive controls");
        var json = Encoding.UTF8.GetString(AppearanceBundle.Export(settings, store.Root, "2.4 Preview", false));
        check(json.Contains("\"HoverIconScale\": 0") && !json.Contains("PRIVATE_24") && !json.Contains("ShakeTrigger") && !json.Contains("ShakeSensitivity"),
            "Copy appearance contains current visual values and excludes paths and behavioral gesture preferences");
        var defaults = new ShelfSettings();
        check(defaults.MatchDownloadsDockSize && defaults.DownloadsRows == 5 && defaults.DownloadsRowHeight == 45 &&
            defaults.DownloadsRowSpacing == 0 && defaults.HoverIconScale == 25 && defaults.HoverTextScale == 11 &&
            defaults.HoverResponse == 650 && defaults.InactiveVisibility == 2.5 && defaults.DimmingDuration == 280 &&
            defaults.DockTileRadius == 10 && defaults.DockRadius == 14, "New installs use the requested Downloads and Dock defaults");
        settings.HoverIconScale = 173.5; settings.HoverResponse = 1250;
        settings.HomeDisplayId = "PRIVATE_MONITOR";
        settings.DockLeft = 123;
        settings.ShareXWatchFolder = "PRIVATE_SHAREX";
        var fullCopy = SettingsBundle.Export(settings, store.Root);
        var exported = SettingsBundle.Decode(fullCopy).Settings;
        check(exported.HoverIconScale == 173.5 && exported.HoverResponse == 1250 &&
            exported.DownloadsFolder == "PRIVATE_24" && exported.HomeDisplayId == "PRIVATE_MONITOR",
            "Full clipboard backup uses the importable file format and preserves machine settings and extended values");
        var defaultsCopyBytes = SettingsBundle.ExportDefaults(settings, store.Root);
        var defaultsCopy = Encoding.UTF8.GetString(defaultsCopyBytes);
        check(defaultsCopy.Contains("ClipDrop.SettingsDefaults") && defaultsCopy.Contains("173.5") &&
            defaultsCopy.Contains("1250") && defaultsCopy.Contains("\"DownloadsSource\": \"Folder\"") &&
            !defaultsCopy.Contains("PRIVATE_24") && !defaultsCopy.Contains("PRIVATE_MONITOR") && !defaultsCopy.Contains("PRIVATE_SHAREX"),
            "Settings for sharing keep behavior and numeric values while stripping paths and monitor identity");
        var decodedDefaults = SettingsBundle.Decode(defaultsCopyBytes);
        var workstation = new ShelfSettings
        {
            DownloadsFolder = @"D:\MyLocalDownloads",
            ShareXWatchFolder = @"D:\MyLocalShareX",
            HomeDisplayId = "WORKSTATION_MONITOR",
            DockLeft = 777,
            DockOpacity = 100,
            MiddleClickDeletes = true
        };
        SettingsBundle.ApplyPackage(decodedDefaults, workstation);
        check(workstation.HoverIconScale == 173.5 && workstation.HoverResponse == 1250 &&
            workstation.InactiveVisibility == 0 && workstation.DockIdleDelay == 0 &&
            !workstation.DimInactiveLabels && !workstation.ShakeIgnoreFullscreen &&
            workstation.DownloadsFolder == @"D:\MyLocalDownloads" &&
            workstation.ShareXWatchFolder == @"D:\MyLocalShareX" &&
            workstation.HomeDisplayId == "WORKSTATION_MONITOR" &&
            workstation.DockLeft == 777,
            "Importing ClipDrop.SettingsDefaults applies portable preferences including zero/false while retaining local folders and monitor placement");
        workstation.DockOpacity = 0; workstation.MiddleClickDeletes = false;
        SettingsBundle.ResetAllToDefaults(workstation, preserveMachinePaths: true);
        check(workstation.HoverIconScale == InteractionSettings.DefaultIconZoom && workstation.MiddleClickDeletes &&
            workstation.DockOpacity == 100 && workstation.DownloadsFolder == @"D:\MyLocalDownloads" &&
            workstation.HomeDisplayId == "WORKSTATION_MONITOR",
            "ResetAllToDefaults restores canonical defaults while preserving workstation paths and monitor layout");
        var longResponse = new HoverTransition(0, 0, 1) { Duration = 1.5 };
        check(longResponse.Sample(.65).Position is > 0 and < 1 && longResponse.Sample(1.5).Position == 1,
            "Long hover responses still animate beyond the old 600 ms bound");
        settings.HoverIconScale = 201; var rejected = false;
        try { SettingsBundle.Export(settings, store.Root); } catch (InvalidDataException) { rejected = true; }
        check(rejected, "Out-of-bounds hover settings are rejected before import, storage or adoption");
    }
}
