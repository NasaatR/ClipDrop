using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClipDrop.Core;

internal static class AppearanceFolderChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var data = Path.Combine(root, "appearance-folder"); Directory.CreateDirectory(data);
        var current = new ShelfSettings { DownloadsWidth = 390, DownloadsRowHeight = 44, DownloadsRowSpacing = 0, DownloadsShowTime = false,
            DownloadsAlwaysShowFolder = true, DockMaxWidth = 890, AnimationsEnabled = false, MotionDuration = 510, MotionStyle = "Soft",
            DownloadsFolder = "PRIVATE_WATCHED_PATH", ShareXWatchFolder = "PRIVATE_SHAREX_PATH", HomeDisplayId = "PRIVATE_MONITOR", DockLeft = 491,
            AutoSaveClipboard = true, ShareXEnabled = true, DockOpacity = 0, AlwaysOnTop = false };
        var layout = AppearanceLayout.Capture(current); var style = current.Snapshot();
        new AppearanceStyle().CopyTo(current); new AppearanceLayout().Apply(current);
        check(current.DownloadsWidth == 272 && current.AnimationsEnabled && current.DockOpacity == 100 && current.DockMaxWidth == 640,
            "Complete appearance reset uses canonical visual and Downloads defaults");
        check(current.ShareXWatchFolder == "PRIVATE_SHAREX_PATH" && current.AutoSaveClipboard && current.ShareXEnabled && current.DockLeft == 491 && !current.AlwaysOnTop,
            "Appearance reset preserves private paths, capture policy and window placement");
        style.CopyTo(current); layout.Apply(current);
        check(current.DownloadsRowSpacing == 0 && !current.DownloadsShowTime && !current.AnimationsEnabled && current.MotionDuration == 510 && current.DockOpacity == 0,
            "Restoring a visual preset retains explicit false and zero, Downloads and motion");
        current.SavedStyles.Add(new SavedStyle { Name = "Everything visual", Style = style, Layout = layout.Clone() });
        var store = new StateStore(data); var state = store.Load(); state.Settings = current; store.Save(state);
        var reopened = new StateStore(data).Load().Settings;
        check(reopened.SavedStyles.Single().Layout!.EquivalentTo(layout) && reopened.SavedStyles.Single().Style.EquivalentTo(style),
            "Complete named appearance presets survive storage and reopen");
        var bytes = AppearanceBundle.Export(current, data, "2.0 Preview", false); var json = Encoding.UTF8.GetString(bytes);
        var snapshot = JsonSerializer.Deserialize<AppearancePackage>(bytes)!;
        check(snapshot.Format == "ClipDrop.Appearance" && snapshot.Version == 1 && snapshot.SourceScope == "Personal" && snapshot.Persistence == "Pending" && snapshot.Units["Sizes"] == "DIP",
            "Appearance copy declares product, schema, scope, units and pending persistence truthfully");
        check(!json.Contains("PRIVATE_", StringComparison.Ordinal) && !json.Contains("AutoSaveClipboard", StringComparison.Ordinal) && !json.Contains("ShareXEnabled", StringComparison.Ordinal) && !json.Contains("DockLeft", StringComparison.Ordinal),
            "Shareable appearance JSON excludes private paths, display identity, positions and capture policy");
        check(snapshot.Layout.EquivalentTo(layout) && snapshot.Style.EquivalentTo(style), "Appearance copy captures every supported visual value exactly");
        check(JsonSerializer.Deserialize<AppearancePackage>(AppearanceBundle.Export(current, data, "2.0 Preview", true))!.Persistence == "Saved", "Acknowledged appearance copy records Saved only when requested by its store acknowledgement");
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png)); Directory.CreateDirectory(Path.Combine(data, "icons"));
        File.WriteAllBytes(Path.Combine(data, "icons", hash + ".png"), png); current.PngIcons["Save"] = hash;
        snapshot = JsonSerializer.Deserialize<AppearancePackage>(AppearanceBundle.Export(current, data, "2.0 Preview", true))!;
        check(snapshot.Icons[hash].SequenceEqual(png) && snapshot.Style.PngIcons["Save"] == hash, "Copy appearance embeds verified custom PNGs rather than dangling local paths");
        var oldBundle = JsonNode.Parse(SettingsBundle.Export(current, data))!;
        oldBundle["Settings"]!.AsObject().Remove("ShareXWatchFolder"); oldBundle["Settings"]!.AsObject().Remove("ShareXWatchSinceUtc");
        foreach (var saved in oldBundle["Settings"]!["SavedStyles"]!.AsArray()) saved!.AsObject().Remove("Layout");
        var compatible = SettingsBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(oldBundle));
        check(compatible.Settings.ShareXWatchFolder == "" && compatible.Settings.SavedStyles.Single().Layout is null && compatible.Settings.DockOpacity == 0,
            "1.8/1.9 complete settings exports remain importable with safe additive defaults");
        var legacy = JsonNode.Parse(store.CaptureSnapshot(state))!; legacy["SchemaVersion"] = 9;
        legacy["Settings"]!.AsObject().Remove("ShareXWatchFolder"); legacy["Settings"]!.AsObject().Remove("ShareXWatchSinceUtc");
        var oldBytes = JsonSerializer.SerializeToUtf8Bytes(legacy); File.WriteAllBytes(Path.Combine(data, "shelf.json"), oldBytes);
        var upgradedStore = new StateStore(data); var upgraded = upgradedStore.Load(); upgradedStore.Save(upgraded);
        check(upgraded.SchemaVersion == ShelfState.CurrentSchema && File.ReadAllBytes(Path.Combine(data, $"shelf.json.schema-9-before-v{ShelfState.CurrentSchema}.bak")).SequenceEqual(oldBytes),
            "Schema-9 upgrade keeps exact old state bytes and initializes folder intake disconnected");

        var portable = AppearanceBundle.Export(current, data, "3.1 Preview", true);
        var imported = AppearanceBundle.Decode(portable);
        var target = Path.Combine(root, "imported-appearance");
        AppearanceBundle.InstallIcons(imported, target);
        check(File.ReadAllBytes(Path.Combine(target, "icons", hash + ".png")).SequenceEqual(png),
            "A copied appearance is importable in another library and installs its verified PNG bytes");
        var appearanceStore = new StateStore(target);
        var destination = appearanceStore.Load();
        destination.Settings.DownloadsFolder = "KEEP_LOCAL";
        destination.Settings.AlwaysOnTop = false;
        imported.Style.CopyTo(destination.Settings); imported.Layout.Apply(destination.Settings);
        AppearanceBundle.SaveDefault(destination.Settings);
        destination.Settings.PngIcons.Clear();
        destination.Settings.DockOpacity = 100;
        appearanceStore.Save(destination);
        var personal = new StateStore(target).Load().Settings;
        check(personal.PngIcons.Count == 0 && personal.SavedStyles.Single().IsDefault && AppearanceBundle.RestoreDefault(personal) &&
              personal.PngIcons["Save"] == hash && personal.DockOpacity == 0 &&
              personal.DownloadsFolder == "KEEP_LOCAL" && !personal.AlwaysOnTop,
              "Personal appearance survives a restart and restores icons and exact visual values while preserving local settings");
        AppearanceBundle.SaveDefault(personal);
        var full = SettingsBundle.Decode(SettingsBundle.Export(personal, target));
        check(full.Settings.SavedStyles.Count == 1 && full.Settings.SavedStyles.Single().IsDefault && full.Icons.ContainsKey(hash),
            "Updating the personal default reuses its preset and full settings backups include the default icons");
        var tampered = JsonNode.Parse(portable)!;
        tampered["Icons"]![hash] = Convert.ToBase64String(new byte[] { 3, 2, 1 });
        try { _ = AppearanceBundle.Decode(JsonSerializer.SerializeToUtf8Bytes(tampered)); throw new Exception("Mismatched PNG accepted"); }
        catch (InvalidDataException) { check(true, "An appearance pack with a replaced PNG is rejected before install"); }
        check(!AppearanceBundle.RestoreDefault(new ShelfSettings()), "A fresh profile inherits factory appearance until a personal default is stored");

        check(!compatible.Settings.UseDownloadsFolderIcon && !compatible.Settings.UseSaveBookmarkIcon && !compatible.Settings.UseMonochromeIcons && new ShelfSettings().EquivalentTo(new AppearanceStyle()),
            "Older settings and fresh installs retain the default colored Save and Downloads icons");
        personal.UseDownloadsFolderIcon = true;
        personal.UseSaveBookmarkIcon = true;
        personal.UseMonochromeIcons = true;
        check(!personal.Snapshot().EquivalentTo(style),
            "Built-in icon changes affect appearance preset comparison");
        var variant = AppearanceBundle.Decode(AppearanceBundle.Export(personal, target, "4.7 Preview", true));
        variant.Style.CopyTo(destination.Settings);
        check(destination.Settings.UseDownloadsFolderIcon && destination.Settings.UseSaveBookmarkIcon && destination.Settings.UseMonochromeIcons && variant.Icons.Count == 1,
            "Appearance packs restore built-in variants and monochrome icon set choice without embedding resources");
        AppearanceBundle.SaveDefault(destination.Settings);
        appearanceStore.Save(destination);
        var reopenedVariant = new StateStore(target).Load().Settings;
        new AppearanceStyle().CopyTo(reopenedVariant);
        check(!reopenedVariant.UseDownloadsFolderIcon && !reopenedVariant.UseSaveBookmarkIcon && !reopenedVariant.UseMonochromeIcons &&
            AppearanceBundle.RestoreDefault(reopenedVariant) && reopenedVariant.UseDownloadsFolderIcon && reopenedVariant.UseSaveBookmarkIcon && reopenedVariant.UseMonochromeIcons,
            "Factory reset and personal defaults restore built-in icon and monochrome set choices after reopening");
        var variantBackedUp = SettingsBundle.Decode(SettingsBundle.Export(reopenedVariant, target));
        check(variantBackedUp.Settings.UseDownloadsFolderIcon && variantBackedUp.Settings.UseSaveBookmarkIcon && variantBackedUp.Settings.UseMonochromeIcons &&
            variantBackedUp.Settings.SavedStyles.Single().Style.UseDownloadsFolderIcon && variantBackedUp.Settings.SavedStyles.Single().Style.UseSaveBookmarkIcon &&
            variantBackedUp.Settings.SavedStyles.Single().Style.UseMonochromeIcons,
            "Full settings backups carry the current and saved built-in icon and icon-set choices");

        var folder = Path.Combine(root, "screenshots"); var monthly = Path.Combine(folder, "2026-11"); Directory.CreateDirectory(monthly);
        var since = DateTimeOffset.UtcNow.AddMinutes(-1);
        var old = Path.Combine(folder, "old.png"); File.WriteAllBytes(old, png); File.SetLastWriteTimeUtc(old, since.AddHours(-1).UtcDateTime);
        var fresh = Path.Combine(monthly, "Снимок с пробелами.png"); File.WriteAllBytes(fresh, png);
        File.WriteAllText(Path.Combine(monthly, "private.txt"), "not a screenshot");
        var tracker = new ShareXFolderTracker(data, folder, since); var candidates = tracker.Candidates();
        check(candidates.Length == 1 && candidates[0].Path == fresh, "Folder connection includes new monthly screenshots and excludes old history or unrelated files");
        var captured = candidates[0]; tracker.Accept(captured);
        check(new ShareXFolderTracker(data, folder, since).Candidates().Length == 0, "A restarted folder bridge does not reimport accepted or intentionally removed captures");
        File.SetLastWriteTimeUtc(fresh, DateTime.UtcNow.AddSeconds(1));
        check(tracker.Candidates().Single().Path == fresh, "A new version saved under the same screenshot name is eligible again");
        check(captured.SourceIdentity == Path.GetFullPath(fresh).ToUpperInvariant() + "\n" + captured.ModifiedTicks, "Folder and direct Action use the identical deterministic capture source identity");
        check(tracker.Candidates(() => true).Length == 0, "Changing or pausing the connection cancels discovery before intake");
        try { tracker.Accept(ShareXFileStamp.Read(Path.Combine(data, "shelf.json"))); throw new Exception("Outside screenshot accepted"); }
        catch (InvalidDataException) { check(true, "Folder journal rejects a capture outside the selected screenshots folder"); }
        check(tracker.Candidates().Length == 1, "Unaccepted file versions remain eligible for retry");
        File.WriteAllText(Path.Combine(data, "sharex-folder-journal.json"), "{broken");
        try { _ = new ShareXFolderTracker(data, folder, since); throw new Exception("Broken journal silently reset"); }
        catch (JsonException) { check(true, "A damaged intake journal is kept and reported instead of silently forgetting handled screenshots"); }
        check(File.ReadAllText(Path.Combine(data, "sharex-folder-journal.json")) == "{broken", "Journal validation never removes recovery evidence");
    }
}
