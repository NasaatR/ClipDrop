using System;
using System.IO;
using System.Linq;
using ClipDrop.Core;

internal static class Wave4Checks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var existing = new[]
        {
            new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = "Work Dark", Style = new AppearanceStyle { Theme = "Dark" }, IsDefault = true },
            new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = "Client Paper", Style = new AppearanceStyle { Theme = "Light" } }
        };
        var incoming = new[]
        {
            new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = "client paper", Style = new AppearanceStyle { Theme = "Light", DockSpacing = 0 } },
            new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = "Midnight Compact", Style = new AppearanceStyle { Theme = "Midnight" }, IsDefault = true }
        };

        var merged = SettingsBundle.MergeSavedStyles(existing, incoming);
        check(merged.Count == 3 && merged.Count(s => s.IsDefault) == 1 && merged[0].IsDefault && merged.Any(s => s.Name == "Midnight Compact"),
            "MergeSavedStyles preserves existing presets, deduplicates case-insensitively, and keeps a single IsDefault");

        var fullExisting = Enumerable.Range(1, 19)
            .Select(i => new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = $"Preset {i}", Style = new AppearanceStyle() })
            .ToArray();
        var reserved = SettingsBundle.MergeSavedStyles(fullExisting, new[] { new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = "Extra", Style = new AppearanceStyle() } }, reserveDefaultSlot: true);
        check(reserved.Count == 19,
            "MergeSavedStyles reserves a 20th slot when promoting a default preset with no prior IsDefault");

        var incomingDefaultMixed = SettingsBundle.MergeSavedStyles(fullExisting, new[]
        {
            new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = "Extra First", Style = new AppearanceStyle() },
            new SavedStyle { Id = Guid.NewGuid().ToString("N"), Name = "Incoming Default", Style = new AppearanceStyle { Theme = "Light" }, IsDefault = true }
        }, reserveDefaultSlot: true);
        check(incomingDefaultMixed.Count == 20 && incomingDefaultMixed.Count(s => s.IsDefault) == 1 && incomingDefaultMixed.Any(s => s.Name == "Incoming Default" && s.IsDefault),
            "MergeSavedStyles prioritizes incoming IsDefault over non-default candidates at the 20-preset cap");

        var remoteFolder = Path.Combine(root, "wave4-remote");
        var localFolder = Path.Combine(root, "wave4-local");
        Directory.CreateDirectory(remoteFolder);
        Directory.CreateDirectory(localFolder);
        var remoteSettings = new ShelfSettings
        {
            Theme = "Midnight",
            DockSpacing = 2,
            MotionDuration = 310,
            SavedStyles = new() { new SavedStyle { Name = "Imported Pack", Style = new AppearanceStyle { Theme = "Midnight" } } }
        };
        var package = SettingsBundle.Decode(SettingsBundle.ExportDefaults(remoteSettings, remoteFolder));
        var target = new ShelfSettings
        {
            DownloadsFolder = @"D:\Local\Downloads",
            HomeDisplayId = "LOCAL_DISPLAY",
            SavedStyles = existing.ToList()
        };
        SettingsBundle.ApplyPackage(package, target, mergeSavedStyles: true, reserveDefaultSlot: true);
        AppearanceBundle.SaveDefault(target);
        check(target.Theme == "Midnight" && target.DockSpacing == 2 && target.MotionDuration == 310 &&
              target.DownloadsFolder == @"D:\Local\Downloads" && target.HomeDisplayId == "LOCAL_DISPLAY" &&
              target.SavedStyles.Count == 3 && target.SavedStyles.Count(s => s.IsDefault) == 1 &&
              target.SavedStyles.Single(s => s.IsDefault).Style.Theme == "Midnight",
            "ApplyPackage merge + SaveDefault promotes portable defaults onto IsDefault while preserving workstation paths and existing presets");
    }
}
