using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class UiAuditProbe
{
    private static bool IsNeutralGray(Color c) => c.R == c.G && c.G == c.B;

    private static void AssertMonochromeTheme(SettingsWindow window, string label, Action<bool, string> check)
    {
        var keys = new[] { "Surface", "Raised", "Control", "Hover", "Stroke", "ControlStroke", "Ink", "Muted", "Selected", "Accent", "OnAccent" };
        var allNeutral = true;
        foreach (var key in keys)
        {
            var brush = window.TryFindResource(key) as SolidColorBrush;
            if (brush is null || !IsNeutralGray(brush.Color)) { allNeutral = false; break; }
        }
        var raised = ((SolidColorBrush)window.FindResource("Raised")).Color;
        var surface = ((SolidColorBrush)window.FindResource("Surface")).Color;
        var controlStroke = ((SolidColorBrush)window.FindResource("ControlStroke")).Color;
        var muted = ((SolidColorBrush)window.FindResource("Muted")).Color;
        var ink = ((SolidColorBrush)window.FindResource("Ink")).Color;
        check(allNeutral, $"{label}: all neutral UI tokens satisfy strict R=G=B monochrome");
        check(Appearance.Contrast(controlStroke, raised) >= 3.0 && Appearance.Contrast(controlStroke, surface) >= 3.0,
            $"{label}: interactive ControlStroke achieves >= 3.0:1 boundary contrast");
        check(Appearance.Contrast(muted, raised) >= 4.5 && Appearance.Contrast(ink, surface) >= 4.5,
            $"{label}: Muted and Ink text achieve >= 4.5:1 contrast");
    }

    private static void CheckClipboardAndThumbnails(Action<bool, string> check)
    {
        check(Shortcuts.Control(ModifierKeys.Control) && Shortcuts.Control(ModifierKeys.Control | ModifierKeys.Shift, true) &&
            !Shortcuts.Control(ModifierKeys.Control | ModifierKeys.Alt) &&
            !Shortcuts.Control(ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, true),
            "Shortcut modifiers accept Control and Control+Shift while leaving AltGr to text input");
        using var source = new MemoryStream(new byte[] { 1, 2, 3, 4 }) { Position = 2 };
        check(ImageFiles.ReadStream(source, 4).SequenceEqual(new byte[] { 1, 2, 3, 4 }) && source.Position == 2,
            "The complete payload can be read without taking ownership or changing the caller's position");
        var rejected = false;
        try { ImageFiles.ReadStream(source, 3); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected && source.CanRead && source.Position == 2, "Over-limit stream reads restore position even on failure");

        var pixels = new byte[] { 12, 72, 254, 128, 222, 44, 91, 255 };
        var original = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        var preview = IconAssets.NeutralIcon(original);
        var gray = new byte[8];
        preview.CopyPixels(gray, 8, 0);
        check(preview.IsFrozen && gray[0] == gray[1] && gray[1] == gray[2] && gray[3] == 128 &&
            gray[4] == gray[5] && gray[5] == gray[6] && gray[7] == 255,
            "Custom icon preview preserves alpha and projects all RGB channels to equal values");
        var portrait = BitmapSource.Create(32, 320, 96, 96, PixelFormats.Bgra32, null, new byte[32 * 320 * 4], 32 * 4);
        var thumb = ImageFiles.Load(ImageFiles.Encode(portrait), 80);
        check(thumb.IsFrozen && thumb.PixelHeight == 80 && thumb.PixelWidth == 8,
            "Portrait thumbnails use the longest side and preserve the original aspect ratio");
    }

    public static void Run(string root, string output, Action<bool, string> check, Action<FrameworkElement, string>? render = null)
    {
        CheckClipboardAndThumbnails(check);
        var store = new StateStore(Path.Combine(root, "ui-audit"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        using var session = new ShelfSession(store, state);
        var library = new MainWindow(session);
        var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root,
            captureBackup: session.BackupSnapshot, copyPreferenceText: session.CopyPreferenceText, backupSession: session);
        try
        {
            settings.Show();
            settings.ShowSection("Appearance");
            UiProbe.Pump();

            // 1. Strict R=G=B monochrome on Dark and Light default themes
            AssertMonochromeTheme(settings, "Graphite Dark", check);
            var custom = new ShelfSettings { Theme = "Midnight", DockColor = "#0028F0", LibraryColor = "#FF0088", AccentColor = "#00DDAA" };
            foreach (var dock in new[] { false, true })
            {
                var preview = new Border();
                Appearance.Apply(custom, preview, dock);
                var keys = new[] { "Surface", "Raised", "Control", "Hover", "Stroke", "ControlStroke", "Ink", "Muted", "Selected", "Accent", "OnAccent" };
                Color BrushColor(string name) => ((SolidColorBrush)preview.FindResource(name)).Color;
                check(keys.All(key => IsNeutralGray(BrushColor(key))) && Appearance.Contrast(BrushColor("Accent"), BrushColor("OnAccent")) >= 4.5,
                    $"Imported palette has neutral controls and readable action text on {(dock ? "dock" : "library")}");
            }
            Appearance.Apply(state.Settings);
            var appTheme = UiProbe.Find<SegmentedControl>(settings, c => AutomationProperties.GetName(c) == "App theme");
            appTheme.SelectIndex(1); // Paper (Light)
            UiProbe.Pump();
            check(state.Settings.Theme == "Light" && ((SolidColorBrush)settings.FindResource("Surface")).Color == Color.FromRgb(0xF5, 0xF5, 0xF5),
                "Segmented theme selector switches live to strict #F5F5F5 Paper theme");
            AssertMonochromeTheme(settings, "Paper Light", check);
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-audit-light.png"));
            appTheme.SelectIndex(0); // Graphite (Dark)
            UiProbe.Pump();

            // 2. Control semantics audit across sections (expand Per-surface colors to verify its visual tree too)
            var perSurface = UiProbe.Find<Expander>(settings, e => (e.Header as string)?.StartsWith("Per-surface colors", StringComparison.Ordinal) == true);
            perSurface.IsExpanded = true;
            UiProbe.Pump();
            var segmentedNames = new[]
            {
                "App theme", "Dock palette", "Library palette", "Motion",
                "Expand clips", "Gesture", "Show in Explorer", "List opens", "Source", "Save screenshots to"
            };
            foreach (var name in segmentedNames)
            {
                var seg = UiProbe.Find<SegmentedControl>(settings, c => AutomationProperties.GetName(c) == name);
                check(seg.Options.Count >= 2 && seg.Options.Count <= 4,
                    $"Control semantics: '{name}' uses a SegmentedControl ({seg.Options.Count} options)");
            }
            perSurface.IsExpanded = false;
            UiProbe.Pump();
            check(UiProbe.Find<ComboBox>(settings, c => AutomationProperties.GetName(c) == "Style preset") is not null,
                "Control semantics: dynamic Style preset remains a ComboBox");
            check(UiProbe.Find<Button>(settings, b => Equals(b.Content, "Paste & set default")) is not null,
                "AppearanceActions exposes Paste & set default action");

            // 3. Inline HEX color editing + validation + Reset
            var hexInput = UiProbe.Find<TextBox>(settings, t => AutomationProperties.GetName(t) == "Shared background HEX value");
            hexInput.Focus();
            hexInput.Text = "#336699";
            hexInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(hexInput)!, 0, Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            UiProbe.Pump();
            check(state.Settings.SharedBackgroundColor == "#336699",
                "Inline HEX editor applies valid color directly from keyboard Enter");
            hexInput.Focus();
            hexInput.Text = "not-hex";
            hexInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(hexInput)!, 0, Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            UiProbe.Pump();
            check(state.Settings.SharedBackgroundColor == "#336699" && ClipDrop.Windows.Views.FieldFeedback.IsInvalid(hexInput) && hexInput.BorderThickness.Left == 2,
                "Invalid inline HEX draft flags error state without overwriting valid color");
            hexInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(hexInput)!, 0, Key.Escape) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            UiProbe.Pump();
            check(hexInput.Text == "#336699", "Escape on inline HEX restores active valid hex");
            var resetBg = UiProbe.Find<Button>(settings, b => AutomationProperties.GetName(b) == "Reset Shared background to theme color");
            resetBg.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(state.Settings.SharedBackgroundColor == "" && !resetBg.IsEnabled && hexInput.Text == "#111111",
                "Reset Shared background clears override, syncs inline HEX, and disables reset button at inherited state");
            // Ensure moving focus away after reset does not replay old #336699
            var find = UiProbe.Find<TextBox>(settings, t => AutomationProperties.GetName(t) == "Find settings");
            find.Focus();
            UiProbe.Pump();
            check(state.Settings.SharedBackgroundColor == "", "Moving focus after inline color reset does not overwrite inherited color");

            // 4. Double-click slider reset + stale focus guard & unbounded numeric values
            var duration = UiProbe.Find<NumberField>(settings, f => f.Label == "Animation duration");
            duration.Input.Focus();
            duration.Input.Text = "1500";
            duration.Commit();
            UiProbe.Pump();
            check(state.Settings.MotionDuration == 1500 && duration.Rail.Maximum == 600 && Equals(duration.Rail.Tag, "extended") && Motion.DurationMs == 1500,
                "Unbounded numeric entry accepts 1500 ms beyond 600 ms slider rail and marks rail extended");

            settings.ShowSection("Dock");
            UiProbe.Pump();
            var maxWidth = UiProbe.Find<NumberField>(settings, f => f.Label == "Maximum panel width");
            maxWidth.Input.Text = "2560";
            maxWidth.Commit();
            UiProbe.Pump();
            check(state.Settings.DockMaxWidth == 2560 && maxWidth.Rail.Maximum == 1200 && Equals(maxWidth.Rail.Tag, "extended"),
                "Maximum panel width accepts 2560 px ultrawide value beyond 1200 px slider rail");

            var opacity = UiProbe.Find<NumberField>(settings, f => f.Label == "Opacity");
            opacity.Input.Focus();
            opacity.Input.Text = "42";
            // Simulate real WPF double-click on Rail while Input still has uncommitted text
            var dbl = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
            typeof(MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(dbl, 2);
            opacity.Rail.RaiseEvent(dbl);
            UiProbe.Pump();
            check(state.Settings.DockOpacity == 100 && opacity.Input.Text == "100",
                "Double-click on slider resets DockOpacity to 100 even when numeric input held uncommitted text");

            // 5. Modified settings search filter
            opacity.Input.Text = "55";
            opacity.Commit();
            UiProbe.Pump();
            Keyboard.Focus(find);
            find.Text = "modified";
            UiProbe.Pump();
            var findPopup = UiProbe.Find<System.Windows.Controls.Primitives.Popup>(settings, p => p.PlacementTarget == find);
            var results = UiProbe.Find<ListBox>(findPopup.Child, _ => true);
            var matched = results.Items.Cast<object>().Select(o => o.ToString()).ToArray();
            check(matched.Contains("Opacity") && matched.Contains("Animation duration") && matched.Contains("Maximum panel width"),
                "Find settings 'modified' surfaces customized parameters across sections");
            find.Clear();
            findPopup.IsOpen = false;

            // 6. Backups transfer controls + BackupComparisonView radio semantics
            settings.ShowSection("Backups");
            UiProbe.Pump();
            check(UiProbe.Find<Button>(settings, b => Equals(b.Content, "Paste settings")) is not null &&
                  UiProbe.Find<Button>(settings, b => Equals(b.Content, "Reset all settings…")) is not null,
                "SettingsTransferSection exposes Paste settings and Reset all settings actions");

            var copy = UiProbe.Find<Button>(settings, b => Equals(b.Content, "Copy settings"));
            var paste = UiProbe.Find<Button>(settings, b => Equals(b.Content, "Paste settings"));
            check(AutomationProperties.GetAcceleratorKey(copy) == "Ctrl+Shift+C" &&
                AutomationProperties.GetAcceleratorKey(paste) == "Ctrl+Shift+V",
                "Settings copy and review shortcuts are exposed to assistive technology");
            var transfer = UiProbe.Find<SettingsTransferSection>(settings, _ => true);
            var prior = state.Settings.DockOpacity;
            var incoming = SettingsBundle.Clone(state.Settings);
            incoming.DockOpacity = prior == 67 ? 44 : 67;
            var trial = new SettingsPackage { Settings = incoming };
            check(transfer.CommitImportedPackage(trial, false, false) && state.Settings.DockOpacity == incoming.DockOpacity,
                "Import applies a complete validated settings candidate");
            incoming.DockOpacity = double.NaN;
            check(!transfer.CommitImportedPackage(trial, false, false) && transfer.UndoLastImport() && state.Settings.DockOpacity == prior,
                "An invalid second import retains the prior undo and leaves the original settings recoverable");

            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-audit-backups-dark.png"));
            settings.ShowSection("Icons");
            UiProbe.Pump();
            static bool HasColoredPixels(object? resource)
            {
                if (resource is not BitmapSource src) return false;
                var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                var stride = bgra.PixelWidth * 4;
                var buf = new byte[stride * bgra.PixelHeight];
                bgra.CopyPixels(buf, stride, 0);
                for (var i = 0; i < buf.Length; i += 4)
                    if (buf[i + 3] > 20 && (buf[i] != buf[i + 1] || buf[i + 1] != buf[i + 2])) return true;
                return false;
            }
            var iconStyle = UiProbe.Find<SegmentedControl>(settings, c => AutomationProperties.GetName(c) == "Icon style");
            var glassSave = Application.Current.Resources["IconImage.Save"];
            check(!state.Settings.UseMonochromeIcons && iconStyle.Options.Count == 2 && HasColoredPixels(glassSave),
                "Icons default to the colored glass pack while chrome stays neutral monochrome");
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-audit-icons-glass.png"));
            iconStyle.SelectIndex(1);
            UiProbe.Pump();
            var monoSave = Application.Current.Resources["IconImage.Save"];
            check(state.Settings.UseMonochromeIcons && !ReferenceEquals(glassSave, monoSave) && !HasColoredPixels(monoSave),
                "Icon style switches live to optional monochrome line icons");
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-audit-icons-line.png"));
            iconStyle.SelectIndex(0);
            UiProbe.Pump();
            check(!state.Settings.UseMonochromeIcons && ReferenceEquals(glassSave, Application.Current.Resources["IconImage.Save"]),
                "Icon style restores the cached colored glass icons cleanly");
            settings.ShowSection("Dock");
            UiProbe.Pump();
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-audit-dock-dark.png"));
            settings.ShowSection("Appearance");
            UiProbe.Pump();
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-audit-dark.png"));
        }
        finally
        {
            settings.Close();
            library.Close();
        }
    }
}
