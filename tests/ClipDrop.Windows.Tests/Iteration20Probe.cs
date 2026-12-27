using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Iteration20Probe
{
    private static void Finish(Task task)
    {
        if (!UiProbe.Until(() => task.IsCompleted, 12000)) throw new TimeoutException("Iteration 2.0 native operation timed out.");
        task.GetAwaiter().GetResult();
    }
    public static void Run(string root, string output, Action<bool, string> check)
    {
        var icons = Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ShellFileIcons.Get("example.zip", true))); Finish(icons);
        check(icons.Result.All(i => i is { Image.IsFrozen: true }) && icons.Result.All(i => ReferenceEquals(i, icons.Result[0])),
            "Actual Windows file associations return frozen cached icons across concurrent rows");
        var executable = ShellFileIcons.Get(Environment.ProcessPath!); Finish(executable);
        check(executable.Result is { Image.IsFrozen: true }, "Actual executable icon extraction completes without launching the executable");

        var data = Path.Combine(root, "iteration20-state"); var screenshots = Path.Combine(root, "iteration20-captures");
        Directory.CreateDirectory(screenshots);
        var store = new StateStore(data); var state = store.Load();
        state.Settings.ShareXEnabled = true; state.Settings.ShareXWatchFolder = screenshots;
        state.Settings.ShareXWatchSinceUtc = DateTimeOffset.UtcNow.AddSeconds(-2);
        state.Settings.DownloadsWidth = 360; state.Settings.DownloadsShowTime = false;
        state.Settings.AnimationsEnabled = false; state.Settings.ShareXHistoryOnly = false;
        using var session = new ShelfSession(store, state); session.ChangeSettings(); check(session.TrySave(), "Native folder connection is persisted before intake");
        using var monitor = new ShareXMonitor(session);
        var image = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 20, 40, 60, 255, 60, 40, 20, 255 }, 8);
        var bytes = ImageFiles.Encode(image); var path = Path.Combine(screenshots, "Screenshot.png"); File.WriteAllBytes(path, bytes);
        var firstScan = monitor.ScanFolder();
        var secondScan = monitor.ScanFolder();
        check(!secondScan.IsCompleted, "CD2 overlapping folder scans cannot acknowledge the second request while the first is pending");
        Finish(secondScan);
        check(firstScan.IsCompletedSuccessfully, "CD2 waiting for the folder rescan includes the first file intake");
        Finish(monitor.Drain());
        check(UiProbe.Until(() => state.Items.Count == 1 && new ShareXInbox(data).PendingIds().Length == 0, 12000) && state.Items[0].CaptureOrigin == "ShareX" && state.Items[0].IsPinned && File.ReadAllBytes(state.Items[0].FilePath!).SequenceEqual(bytes),
            "A real saved PNG passes folder intake, image validation, durable persistence and dock pinning unchanged");
        check(ShareXIntake.Receive(new[] { "--import-sharex", path }, data, () => { }) == 0, "The direct Action accepts the same local screenshot");
        Finish(monitor.Drain()); check(UiProbe.Until(() => new ShareXInbox(data).PendingIds().Length == 0, 12000) && state.Items.Count == 1, "Folder plus direct Action produces exactly one canonical dock capture");
        state.Settings.ShareXEnabled = false; session.ChangeSettings();
        File.WriteAllBytes(Path.Combine(screenshots, "Paused.png"), bytes); Finish(monitor.ScanFolder());
        check(state.Items.Count == 1 && new ShareXInbox(data).PendingIds().Length == 0, "Native folder pause prevents a new screenshot from entering the queue");

        state.Settings.AutoSaveClipboard = true; session.ChangeSettings();
        var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, data, copyPreferenceText: session.CopyPreferenceText);
        try
        {
            settings.Show(); settings.ShowSection("Style"); UiProbe.Pump();
            UiProbe.Find<TextBox>(settings, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Style name").Text = "Native complete appearance";
            UiProbe.Find<Button>(settings, b => b.Content as string == "Save preset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.Settings.SavedStyles.Single().Layout is { DownloadsWidth: 360, DownloadsShowTime: false, AnimationsEnabled: false },
                "Save preset includes actual Downloads and motion values through the settings UI");
            var copyAppearance = UiProbe.Find<Button>(settings, b => b.Content as string == "Copy appearance");
            var json = UiProbe.CopyAppearance(copyAppearance, 12000);
            var snapshot = JsonSerializer.Deserialize<AppearancePackage>(json)!;
            check(snapshot.Format == "ClipDrop.Appearance",
                "The actual one-click appearance action writes structured JSON to the Windows clipboard");
            check(snapshot.Persistence == "Saved" && snapshot.Layout.DownloadsWidth == 360 && !json.Contains(screenshots, StringComparison.Ordinal),
                "Clipboard appearance reflects acknowledged values and excludes the local capture path");
            UiProbe.Pump(400); check(state.Items.Count == 1, "Copy appearance is suppressed from automatic clipboard History instead of creating a settings clip");
            state.Settings.AutoSaveClipboard = false; session.ChangeSettings();
            copyAppearance.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Clipboard.SetText("A newer user clipboard value");
            check(UiProbe.Until(() => copyAppearance.IsEnabled, 12000), "The superseded appearance copy finishes and re-enables its controls");
            check(Clipboard.GetText() == "A newer user clipboard value", "A pending appearance copy cannot replace a newer user clipboard write");
            UiProbe.Find<Button>(settings, b => b.Content as string == "Factory appearance").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.Settings.DownloadsWidth == 272 && state.Settings.AnimationsEnabled && state.Settings.SavedStyles.Count == 1 && !state.Settings.ShareXEnabled && state.Items.Count == 1,
                "Native appearance reset restores complete visual defaults while preserving presets, paused intake and clips");
            UiProbe.Find<Button>(settings, b => b.Content as string == "Undo appearance change").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.Settings.DownloadsWidth == 360 && !state.Settings.DownloadsShowTime && !state.Settings.AnimationsEnabled,
                "Native Undo appearance restores the previous complete layout");
            settings.ShowSection("Downloads"); UiProbe.Pump();
            var row = UiProbe.Find<DownloadRowView>(settings.DownloadPreview, _ => true);
            var content = UiProbe.Find<Grid>(row, grid => grid.Name == "RowContent");
            check(content.ToolTip is ToolTip { MaxWidth: 320, MaxHeight: 76 }, "Downloads uses the compact two-line tooltip bounds");
            UiProbe.CaptureWindow(settings, Path.Combine(output, "iteration20-downloads-dark.png"));
            settings.ShowSection("ShareX"); UiProbe.Pump(); UiProbe.CaptureWindow(settings, Path.Combine(output, "iteration20-sharex-dark.png"));
        }
        finally { settings.Close(); IconAssets.Initialize(root); }
    }
}
