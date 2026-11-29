using System;
using System.IO;
using System.Linq;
using ClipDrop.Core;

internal static class Wave2Checks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var current = new ShelfSettings
        {
            Theme = "Dark",
            DockSpacing = 4,
            AnimationsEnabled = true,
            AutoSaveClipboard = false,
            DownloadsFolder = @"C:\Work\Downloads",
            ShareXWatchFolder = @"C:\Work\ShareX",
            HomeDisplayId = "DISPLAY_A"
        };
        var incoming = new ShelfSettings
        {
            Theme = "Light",
            DockSpacing = 0,
            AnimationsEnabled = false,
            AutoSaveClipboard = true,
            HoverIconScale = 150,
            DownloadsFolder = @"D:\Other\Downloads",
            ShareXWatchFolder = @"D:\Other\ShareX",
            HomeDisplayId = "DISPLAY_B",
            DownloadsSource = "Folder"
        };

        var portableDiff = SettingsBundle.DescribeChanges(current, incoming, portableDefaultsOnly: true);
        check(portableDiff.Any(c => c.Label == "App theme" && c.CurrentValue == "Dark" && c.IncomingValue == "Light") &&
              portableDiff.Any(c => c.Label == "Dock spacing" && c.CurrentValue == "4" && c.IncomingValue == "0") &&
              portableDiff.Any(c => c.Label == "Animations" && c.CurrentValue == "on" && c.IncomingValue == "off") &&
              portableDiff.Any(c => c.Label == "Auto-save clipboard" && c.CurrentValue == "off" && c.IncomingValue == "on") &&
              portableDiff.Any(c => c.Label == "Hover icon zoom" && c.CurrentValue == "25" && c.IncomingValue == "150") &&
              !portableDiff.Any(c => c.Label is "Downloads folder" or "ShareX watch folder" or "Main display"),
            "Portable settings diff surfaces explicit 0/false/extended changes while omitting workstation-local paths and display IDs");

        var fullDiff = SettingsBundle.DescribeChanges(current, incoming, portableDefaultsOnly: false);
        check(fullDiff.Any(c => c.Label == "Downloads folder" && c.IncomingValue == @"D:\Other\Downloads") &&
              fullDiff.Any(c => c.Label == "ShareX watch folder" && c.IncomingValue == @"D:\Other\ShareX") &&
              fullDiff.Any(c => c.Label == "Main display" && c.IncomingValue == "DISPLAY_B"),
            "Full settings diff includes workstation folder paths and display identity");

        var zeroDiff = SettingsBundle.DescribeChanges(current, SettingsBundle.Clone(current), portableDefaultsOnly: true);
        check(zeroDiff.Count == 0, "Identical settings snapshots produce an empty diff");

        var store = new StateStore(Path.Combine(root, "wave2-defaults"));
        var state = store.Load();
        state.Settings = incoming;
        var exportedDefaults = SettingsBundle.ExportDefaults(state.Settings, store.Root);
        var decoded = SettingsBundle.Decode(exportedDefaults);
        var workstation = new ShelfSettings
        {
            DownloadsFolder = @"E:\LocalDownloads",
            ShareXWatchFolder = @"E:\LocalShareX",
            HomeDisplayId = "LOCAL_MONITOR",
            DockLeft = 420
        };
        SettingsBundle.ApplyPackage(decoded, workstation);
        check(workstation.Theme == "Light" && workstation.DockSpacing == 0 && !workstation.AnimationsEnabled &&
              workstation.AutoSaveClipboard && workstation.HoverIconScale == 150 &&
              workstation.DownloadsFolder == @"E:\LocalDownloads" && workstation.ShareXWatchFolder == @"E:\LocalShareX" &&
              workstation.HomeDisplayId == "LOCAL_MONITOR" && workstation.DockLeft == 420,
            "Promoting portable defaults preserves explicit 0/false/extended settings alongside local workstation paths and coordinates");
    }
}
