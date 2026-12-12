using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Wave4Probe
{
    public static void Run(string root, string output, Action<bool, string> check, Action<FrameworkElement, string>? render = null)
    {
        var probeRoot = Path.Combine(root, "wave4-audit");
        var store = new StateStore(probeRoot);
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        state.Settings.SavedStyles.Add(new SavedStyle
        {
            Name = "Local Preset",
            Style = new AppearanceStyle { Theme = "Dark", DockSpacing = 4 }
        });

        var sampleImage = Path.Combine(probeRoot, "preview.png");
        Directory.CreateDirectory(probeRoot);
        File.WriteAllBytes(sampleImage, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="));

        using var session = new ShelfSession(store, state);
        var alpha = ShelfItem.FromText("Alpha wave4 note");
        var beta = ShelfItem.FromText("Beta wave4 note");
        var photo = ShelfItem.FromPath(sampleImage);
        session.Add(new[] { alpha, beta, photo }, pin: true);

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var profileSecret = string.IsNullOrEmpty(userProfile)
            ? @"C:\Users\profile-fallback\Documents\client-nda.txt"
            : Path.Combine(userProfile, "Documents", "client-nda.txt");
        session.Diagnostics.Record("Test error", new IOException(@"Failed reading C:\Users\tester\secret.txt from https://private.example/token"));
        session.Diagnostics.Note("Test note", @"Opened D:\Secret\folder via https://intranet.local/api");
        session.Diagnostics.Note("Profile note", $"Saved {profileSecret} and %USERPROFILE%\\Desktop\\private-notes.txt");

        var library = new MainWindow(session);
        var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root,
            captureBackup: session.BackupSnapshot, copyPreferenceText: session.CopyPreferenceText, backupSession: session);
        try
        {
            // 1. Library ClearSearchButton + filtered CountLabel + Alt/Ctrl workflow helpers + SendFigmaButton
            library.Width = 376;
            library.Height = 500;
            library.Show();
            UiProbe.Pump();

            var searchBox = (TextBox)library.FindName("SearchBox");
            var clearBtn = (Button)library.FindName("ClearSearchButton");
            var countLabel = (TextBlock)library.FindName("CountLabel");
            var itemList = (ListBox)library.FindName("ItemList");
            var sendFigmaBtn = (Button)library.FindName("SendFigmaButton");

            check(!clearBtn.IsVisible && countLabel.Text == "3",
                "Library ClearSearchButton stays collapsed when SearchBox is empty and CountLabel shows unfiltered total");

            searchBox.Text = "Alpha";
            UiProbe.Pump(180);
            check(clearBtn.IsVisible && clearBtn.ActualWidth >= 24 && clearBtn.ActualHeight >= 24 && countLabel.Text == "1 / 3",
                "Library search shows 24x24 ClearSearchButton and filtered '1 / 3' count");
            render?.Invoke((FrameworkElement)library.Content, Path.Combine(output, "library-wave4-search.png"));

            clearBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(searchBox.Text == "" && !clearBtn.IsVisible && countLabel.Text == "3",
                "Clicking Library ClearSearchButton resets query and restores full count");

            // Select image row -> SendFigmaButton becomes visible; select text -> collapsed
            var photoRow = itemList.Items.Cast<ItemRow>().Single(r => r.Item.Id == photo.Id);
            itemList.SelectedItems.Clear();
            itemList.SelectedItems.Add(photoRow);
            UiProbe.Pump();
            check(sendFigmaBtn.IsVisible, "Selecting a local image in Library surfaces contextual To Figma button");

            var alphaRow = itemList.Items.Cast<ItemRow>().Single(r => r.Item.Id == alpha.Id);
            itemList.SelectedItems.Clear();
            itemList.SelectedItems.Add(alphaRow);
            UiProbe.Pump();
            check(!sendFigmaBtn.IsVisible, "Selecting plain text keeps contextual To Figma button collapsed");

            // Ctrl+K / Ctrl+P keyboard action helpers + Alt+2 / Alt+1 filter switching
            check(!alpha.KeepAfterUse && library.ToggleSelectedKeep() && alpha.KeepAfterUse,
                "Library Keep toggle helper marks selected clip KeepAfterUse");
            check(alpha.IsPinned && library.ToggleSelectedPin() && !alpha.IsPinned,
                "Library Pin toggle helper unpins selected clip from active dock");
            check(library.SwitchFilter("Pinned") && itemList.Items.Count == 2 && library.SwitchFilter("All") && itemList.Items.Count == 3,
                "Library filter switching moves cleanly between Pinned and All tabs");

            searchBox.Focus();
            searchBox.Text = "Beta";
            UiProbe.Pump(180);
            check(library.TrySwitchFilterKey(System.Windows.Input.Key.D2, System.Windows.Input.ModifierKeys.Alt) &&
                  itemList.Items.Count == 1 && searchBox.Text == "Beta",
                "Alt+2 switches Library filter tab while SearchBox stays focused and keeps active query");
            check(library.TrySwitchFilterKey(System.Windows.Input.Key.D1, System.Windows.Input.ModifierKeys.Alt),
                "Alt+1 returns Library filter tab to All from SearchBox");
            clearBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();

            // 2. ColorFieldControl clears stale inline HEX status error on Reset/Sync
            settings.Show();
            settings.ShowSection("Appearance");
            UiProbe.Pump();

            var bgField = UiProbe.Find<ColorFieldControl>(settings, f =>
                UiProbe.Find<Button>(f, b => AutomationProperties.GetName(b) == "Shared background color picker") is not null);
            var inlineHex = UiProbe.Find<TextBox>(bgField, t => AutomationProperties.GetName(t) == "Shared background HEX value");
            var inlineStatus = UiProbe.Find<TextBlock>(bgField, t => t.TextWrapping == TextWrapping.Wrap && t.FontSize == 10.5);
            inlineHex.Focus();
            inlineHex.Text = "bad-hex";
            inlineHex.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(inlineHex)!, 0, System.Windows.Input.Key.Enter)
                { RoutedEvent = UIElement.PreviewKeyDownEvent });
            UiProbe.Pump();
            check(inlineStatus.IsVisible && ClipDrop.Windows.Views.FieldFeedback.IsInvalid(inlineHex) && inlineHex.BorderThickness.Left == 2,
                "Invalid inline color draft shows validation error before reset");

            bgField.Sync(force: true);
            UiProbe.Pump();
            check(!inlineStatus.IsVisible && inlineHex.Text == "#111111",
                "ColorFieldControl Sync clears stale inline validation status alongside red border");

            // 3. SettingsTransferSection: Paste & set default + SavedStyles merge + Undo import
            settings.ShowSection("Backups");
            UiProbe.Pump();
            var transfer = UiProbe.Find<SettingsTransferSection>(settings, _ => true);
            var pasteDefaultBtn = UiProbe.Find<Button>(transfer, b => Equals(b.Content, "Paste & set default"));
            check(pasteDefaultBtn is not null, "SettingsTransferSection exposes Paste & set default button");
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-wave4-backups.png"));

            var incomingSettings = new ShelfSettings
            {
                Theme = "Light",
                DockSpacing = 1,
                SavedStyles = new() { new SavedStyle { Name = "Incoming Style", Style = new AppearanceStyle { Theme = "Light" } } }
            };
            var package = SettingsBundle.Decode(SettingsBundle.ExportDefaults(incomingSettings, store.Root));
            check(transfer.CommitImportedPackage(package, mergeSavedStyles: true, promoteDefault: true),
                "CommitImportedPackage applies portable defaults with merged saved styles and promotes personal default");
            UiProbe.Pump();
            check(state.Settings.Theme == "Light" &&
                  state.Settings.DockSpacing == 1 &&
                  state.Settings.SavedStyles.Any(s => s.Name == "Local Preset") &&
                  state.Settings.SavedStyles.Any(s => s.Name == "Incoming Style") &&
                  state.Settings.SavedStyles.Count(s => s.IsDefault) == 1 &&
                  state.Settings.SavedStyles.Single(s => s.IsDefault).Style.Theme == "Light" &&
                  transfer.UndoButton.IsVisible,
                "Paste & set default retains existing local presets, sets Light default, and exposes Undo import");

            check(transfer.UndoLastImport() && state.Settings.Theme == "Dark" && state.Settings.SavedStyles.Count == 1 && !transfer.UndoButton.IsVisible,
                "UndoLastImport restores pre-import theme and exact SavedStyles list");

            // 3b. 20 non-default presets + Paste & set default rolls back atomically without partial mutation
            for (var idx = 2; idx <= 20; idx++)
                state.Settings.SavedStyles.Add(new SavedStyle { Name = $"Local Preset {idx}", Style = new AppearanceStyle { Theme = "Dark" } });
            var beforeOverflowTheme = state.Settings.Theme;
            var beforeOverflowSpacing = state.Settings.DockSpacing;
            check(!transfer.CommitImportedPackage(package, mergeSavedStyles: true, promoteDefault: true) &&
                  !transfer.UndoButton.IsVisible &&
                  transfer.StatusText.Contains("Remove an unused preset", StringComparison.OrdinalIgnoreCase) &&
                  state.Settings.Theme == beforeOverflowTheme &&
                  state.Settings.DockSpacing == beforeOverflowSpacing &&
                  state.Settings.SavedStyles.Count == 20 &&
                  !state.Settings.SavedStyles.Any(s => s.Name == "Incoming Style" || s.IsDefault),
                "CommitImportedPackage rolls back settings atomically when 20 non-default presets block Paste & set default");
            state.Settings.SavedStyles.RemoveRange(1, 19);

            // 3c. Settings Find popup Escape from results list returns focus to Find input
            var (findBox, findPopup, findResults) = settings.FindSearchControls;
            settings.Activate();
            UiProbe.Pump();
            findBox.Focus();
            findBox.Text = "theme";
            UiProbe.Pump();
            check(findPopup.IsOpen && findResults.Items.Count > 0,
                "Settings Find popup opens with matching results when typing in Find box");
            findResults.Focus();
            UiProbe.Pump();
            var source = PresentationSource.FromVisual(findResults) ?? PresentationSource.FromVisual(settings);
            findResults.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice, source!, 0, System.Windows.Input.Key.Escape)
                { RoutedEvent = UIElement.PreviewKeyDownEvent });
            UiProbe.Pump();
            check(!findPopup.IsOpen && findBox.IsKeyboardFocusWithin,
                "Escape from Settings search results closes popup and restores focus to Find settings input");
            findBox.Clear();
            UiProbe.Pump();

            // 4. Diagnostics sanitization + runtime context + Export diagnostics
            settings.ShowSection("App");
            UiProbe.Pump();
            var exportBtn = UiProbe.Find<Button>(settings, b => Equals(b.Content, "Export diagnostics…"));
            check(exportBtn is not null, "Settings App Support exposes Export diagnostics… button");
            var report = settings.DiagnosticReport();
            check(report.Contains("Theme: Dark") &&
                  report.Contains("Panels:") &&
                  report.Contains("Trash:") &&
                  report.Contains("[path]") &&
                  report.Contains("[URL]") &&
                  !report.Contains("secret.txt") &&
                  !report.Contains("client-nda.txt") &&
                  !report.Contains("private-notes.txt") &&
                  !report.Contains("private.example") &&
                  !report.Contains("intranet.local") &&
                  !report.Contains("Alpha wave4 note"),
                "DiagnosticReport includes sanitized runtime context and strips profile/drive paths, URLs, and clip contents");

            var diagPath = Path.Combine(probeRoot, "exported-diagnostics.txt");
            check(settings.ExportDiagnosticsTo(diagPath) && File.Exists(diagPath) && File.ReadAllText(diagPath).Contains("ClipDrop "),
                "ExportDiagnosticsTo writes sanitized diagnostic report atomically to TXT file");

            // 5. DownloadsWindow keyboard helpers (Ctrl+A, Ctrl+Shift+C, Shift+Enter)
            var downloadsDir = Path.Combine(probeRoot, "dl-watch");
            Directory.CreateDirectory(downloadsDir);
            var dlA = Path.Combine(downloadsDir, "first-asset.png");
            var dlB = Path.Combine(downloadsDir, "second-asset.png");
            File.WriteAllBytes(dlA, new byte[] { 1, 2, 3 });
            File.WriteAllBytes(dlB, new byte[] { 4, 5, 6 });
            using var feed = new DownloadsFeed(downloadsDir, library.Dispatcher, chrome: false);
            ProcessStartInfo? revealed = null;
            var dlWin = new DownloadsWindow(session, feed, () => { }, () => { }, info => revealed = info);
            try
            {
                dlWin.ShowStack();
                UiProbe.Pump(1300);
                dlWin.SelectAllRows();
                UiProbe.Pump();
                check(dlWin.DownloadList.SelectedItems.Count == 2 && dlWin.SummaryText.Length > 0,
                    "DownloadsWindow SelectAllRows selects all ready download rows");
                check(dlWin.CopySelectedPaths() && Clipboard.GetText().Contains("first-asset.png") && Clipboard.GetText().Contains("second-asset.png"),
                    "DownloadsWindow CopySelectedPaths copies newline-separated download file paths");

                dlWin.ShowStack();
                UiProbe.Pump();
                dlWin.DownloadList.SelectedIndex = 0;
                UiProbe.Pump();
                check(dlWin.RevealSelectedFolder() && revealed is not null,
                    "DownloadsWindow RevealSelectedFolder invokes containing-folder navigation cleanly");
            }
            finally
            {
                dlWin.DisposeView();
            }
        }
        finally
        {
            if (settings.IsVisible) settings.Close();
            if (library.IsVisible) library.Close();
        }
    }
}
