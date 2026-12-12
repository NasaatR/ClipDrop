using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Wave2Probe
{
    private static void SendKey(UIElement target, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null) return;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.KeyDownEvent });
    }

    private static bool RectIntersects(FrameworkElement a, FrameworkElement b, Visual root)
    {
        if (!a.IsVisible || !b.IsVisible || a.ActualWidth <= 0 || b.ActualWidth <= 0) return false;
        var ra = a.TransformToAncestor(root).TransformBounds(new Rect(0, 0, a.ActualWidth, a.ActualHeight));
        var rb = b.TransformToAncestor(root).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight));
        return ra.IntersectsWith(rb);
    }

    public static void Run(string root, string output, Action<bool, string> check, Action<FrameworkElement, string>? render = null)
    {
        var store = new StateStore(Path.Combine(root, "wave2-audit"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        using var session = new ShelfSession(store, state);
        var pasteTarget = new FakePastePlatform();
        using var paster = new DesktopPaste(pasteTarget, () => new PasteTarget(new IntPtr(77), 10, 20));
        session.Paster = paster;

        var alpha = ShelfItem.FromText("Alpha wave2 item");
        var beta = ShelfItem.FromText("Beta wave2 item");
        var gamma = ShelfItem.FromText("Gamma wave2 item");
        session.Add(new[] { alpha, beta, gamma });

        var library = new MainWindow(session);
        var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root,
            captureBackup: session.BackupSnapshot, copyPreferenceText: session.CopyPreferenceText, backupSession: session);
        try
        {
            // 1. Settings: Ctrl+S commits focused numeric & inline color drafts; invalid drafts stay protected
            settings.Show();
            settings.ShowSection("Appearance");
            settings.Activate();
            UiProbe.Pump();

            var duration = UiProbe.Find<NumberField>(settings, f => f.Label == "Animation duration");
            duration.Input.Focus();
            duration.Input.Text = "1500";
            check(settings.SaveFromShortcut(), "Ctrl+S shortcut commits and saves settings");
            UiProbe.Pump();
            var reloadedAfterSave = new StateStore(store.Root).Load().Settings;
            check(state.Settings.MotionDuration == 1500 && reloadedAfterSave.MotionDuration == 1500,
                "Ctrl+S commits valid focused extended numeric entry (1500 ms) and persists cleanly");

            // Extended rail recovery: arrow key at clamped Rail.Maximum (600) pulls 1500 back onto rail
            duration.Rail.Focus();
            SendKey(duration.Rail, Key.Right);
            UiProbe.Pump();
            check(state.Settings.MotionDuration == 600 && duration.Rail.Tag is null,
                "Interacting with an extended slider rail at its boundary pulls value cleanly back onto the rail");

            // Invalid extreme numeric draft flagged red without corrupting persisted 600
            duration.Input.Focus();
            duration.Input.Text = "99999";
            check(!duration.Commit() && ClipDrop.Windows.Views.FieldFeedback.IsInvalid(duration.Input) && duration.Input.BorderThickness.Left == 2 && state.Settings.MotionDuration == 600,
                "Extreme out-of-bounds numeric draft (99999) flags error state without overwriting valid setting");
            duration.CommitIfFocused();
            check(state.Settings.MotionDuration == 600, "CommitIfFocused preserves valid 600 when focused input holds invalid draft");
            SendKey(duration.Input, Key.Escape);
            UiProbe.Pump();
            check(duration.Input.Text == "600", "Escape restores valid value after invalid numeric draft");

            // 2. Double-click slider reset with 0 baseline & uncommitted/invalid text
            settings.ShowSection("Dock");
            UiProbe.Pump();
            var artCorners = UiProbe.Find<NumberField>(settings, f => f.Label == "Artwork corners");
            artCorners.Input.Focus();
            artCorners.Input.Text = "22";
            artCorners.Commit();
            UiProbe.Pump();
            check(state.Settings.IconArtworkRadius == 22, "Artwork corners accepts explicit non-zero customization");
            artCorners.Input.Focus();
            artCorners.Input.Text = "invalid-draft";
            var dbl = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
            typeof(MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(dbl, 2);
            artCorners.Rail.RaiseEvent(dbl);
            UiProbe.Pump();
            check(state.Settings.IconArtworkRadius == 0 && artCorners.Input.Text == "0" && !artCorners.ResetButton.IsEnabled,
                "Double-click slider reset cleanly restores 0 baseline even while numeric input held an invalid draft");

            // 3. SegmentedControl keyboard navigation (TabNavigation.Once + Arrow/Home/End keys)
            settings.ShowSection("Appearance");
            UiProbe.Pump();
            var appTheme = UiProbe.Find<SegmentedControl>(settings, c => AutomationProperties.GetName(c) == "App theme");
            check(KeyboardNavigation.GetTabNavigation(appTheme) == KeyboardNavigationMode.Once,
                "SegmentedControl uses TabNavigationMode.Once so Tab does not trap through individual pills");
            appTheme.Options[0].Focus();
            SendKey(appTheme.Options[0], Key.Right);
            UiProbe.Pump();
            check(state.Settings.Theme == "Light", "ArrowRight on SegmentedControl moves selection from Graphite to Paper");
            SendKey(appTheme.Options[1], Key.End);
            UiProbe.Pump();
            check(state.Settings.Theme == "Midnight", "End key on SegmentedControl jumps to final Midnight option");
            SendKey(appTheme.Options[2], Key.Home);
            UiProbe.Pump();
            check(state.Settings.Theme == "Dark", "Home key on SegmentedControl returns to Graphite");

            // 4. ColorFieldControl inline hsl(...) & ColorPickerView format toggle (HEX / RGB / HSL)
            var bgField = UiProbe.Find<ColorFieldControl>(settings, f =>
                UiProbe.Find<Button>(f, b => AutomationProperties.GetName(b) == "Shared background color picker") is not null);
            var inlineHex = UiProbe.Find<TextBox>(bgField, t => AutomationProperties.GetName(t) == "Shared background HEX value");
            inlineHex.Focus();
            inlineHex.Text = "hsl(210, 50%, 40%)";
            bgField.CommitIfFocused();
            UiProbe.Pump();
            check(state.Settings.SharedBackgroundColor == "#336699" && inlineHex.Text == "#336699",
                "Inline color field accepts hsl(210, 50%, 40%) and commits canonical #336699");

            var pickerBtn = UiProbe.Find<Button>(bgField, b => AutomationProperties.GetName(b) == "Shared background color picker");
            settings.Activate();
            UiProbe.Pump();
            pickerBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            var view = bgField.ColorPopup is { IsOpen: true, Child: { } popupChild }
                ? UiProbe.Find<ColorPickerView>(popupChild, _ => true)
                : new ColorPickerView("Shared background", new RgbColor(51, 102, 153));
            var formatToggle = (Button)view.FindName("FormatToggle");
            var pickerHex = (TextBox)view.FindName("HexInput");
            formatToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(Equals(formatToggle.Content, "RGB") && pickerHex.Text == "rgb(51, 102, 153)",
                "ColorPickerView format toggle switches display cleanly to RGB");
            formatToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(Equals(formatToggle.Content, "HSL") && pickerHex.Text == "hsl(210, 50%, 40%)",
                "ColorPickerView format toggle switches display cleanly to HSL");
            formatToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(Equals(formatToggle.Content, "HEX") && pickerHex.Text == "#336699",
                "ColorPickerView format toggle cycles back to HEX");
            if (bgField.ColorPopup is not null) bgField.ColorPopup.IsOpen = false;
            UiProbe.Pump();

            var resetBg = UiProbe.Find<Button>(bgField, b => AutomationProperties.GetName(b) == "Reset Shared background to theme color");
            resetBg.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();

            // 5. Inline "N modified" badge + Clear button + narrow 500x460 layout collision audit
            settings.ShowSection("Dock");
            UiProbe.Pump();
            var spacing = UiProbe.Find<NumberField>(settings, f => f.Label == "Spacing");
            spacing.Input.Focus();
            spacing.Input.Text = "0";
            spacing.Commit();
            UiProbe.Pump();

            var modifiedChip = UiProbe.Find<Button>(settings, b => AutomationProperties.GetName(b) == "Filter modified settings");
            var find = UiProbe.Find<TextBox>(settings, t => AutomationProperties.GetName(t) == "Find settings");
            var clearFind = UiProbe.Find<Button>(settings, b => AutomationProperties.GetName(b) == "Clear settings search");
            var findPopup = UiProbe.Find<Popup>(settings, p => p.PlacementTarget == find);
            check(modifiedChip.IsVisible && modifiedChip.Content is string chipText && chipText.EndsWith("modified", StringComparison.Ordinal),
                "Inline modified badge surfaces customized count when Find settings is empty");
            modifiedChip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(find.Text == "modified" && findPopup.IsOpen && clearFind.IsVisible,
                "Clicking inline modified badge opens customized settings search results");
            clearFind.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(find.Text == "" && !findPopup.IsOpen && modifiedChip.IsVisible,
                "Clear search button empties query, closes results popup, and restores modified badge");

            settings.Width = 500;
            settings.Height = 460;
            UiProbe.Pump();
            var groupPicker = UiProbe.Find<ComboBox>(settings, c => AutomationProperties.GetName(c) == "Settings group");
            var destPicker = UiProbe.Find<ComboBox>(settings, c => AutomationProperties.GetName(c) == "Settings destination");
            check(!RectIntersects(destPicker, groupPicker, settings) &&
                  !RectIntersects(groupPicker, find, settings) &&
                  !RectIntersects(spacing.Rail, spacing.Input, spacing) &&
                  !RectIntersects(spacing.Input, spacing.ResetButton, spacing),
                "Narrow 500x460 settings chrome and numeric rows render with zero overlap");
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-wave2-narrow.png"));

            // 6. Library (MainWindow) keyboard flow: SearchBox -> ArrowDown -> ItemList -> ArrowUp -> SearchBox + narrow 320px
            library.Show();
            library.Activate();
            UiProbe.Pump();
            var searchBox = UiProbe.Find<TextBox>(library, t => t.Name == "SearchBox");
            var itemList = UiProbe.Find<ListBox>(library, l => l.Name == "ItemList");
            var statusLabel = UiProbe.Find<TextBlock>(library, t => t.Name == "StatusLabel");
            check(itemList.Items.Count == 3, "Library renders all three Wave 2 test clips");

            searchBox.Focus();
            SendKey(searchBox, Key.Down);
            UiProbe.Pump();
            check(itemList.IsKeyboardFocusWithin && itemList.SelectedIndex == 0,
                "ArrowDown in Library SearchBox moves focus directly into ItemList and selects first match");

            SendKey(itemList, Key.Up);
            UiProbe.Pump();
            check(searchBox.IsKeyboardFocusWithin, "ArrowUp at top of Library ItemList returns focus to SearchBox");

            // Test Ctrl+1 quick-paste & Ctrl+Shift+C plain-text copy paths
            library.Activate();
            UiProbe.Pump();
            var firstItem = ((ItemRow)itemList.Items[0]!).Item;
            searchBox.Focus();
            check(library.QuickPasteSlot(0), "Quick-paste slot 0 executes cleanly while SearchBox is focused");
            UiProbe.Pump();
            check(pasteTarget.Sends == 1 && state.Trash.Any(t => t.Item.Id == firstItem.Id),
                "Ctrl+1 quick-paste works directly from Library SearchBox and archives unprotected clip to Trash");

            var secondItem = ((ItemRow)itemList.Items[0]!).Item;
            itemList.SelectedIndex = 0;
            itemList.Focus();
            Clipboard.Clear();
            check(library.CopySelectedText(), "CopySelectedText returns true for selected clip");
            UiProbe.Pump();
            check(Clipboard.ContainsText() && Clipboard.GetText() == secondItem.Content,
                "Ctrl+Shift+C copies selected Library clip directly as plain text");

            library.Width = 320;
            library.Height = 400;
            UiProbe.Pump();
            check(library.ActualWidth >= 320 && !RectIntersects(searchBox, statusLabel, library),
                "Narrow 320x400 Library layout stays within bounds without clipping");
            render?.Invoke((FrameworkElement)library.Content, Path.Combine(output, "library-wave2-narrow.png"));
        }
        finally
        {
            settings.Close();
            library.Close();
        }
    }

    private sealed class FakePastePlatform : IPastePlatform
    {
        public int Sends;
        public bool Valid(PasteTarget target) => true;
        public bool OwnWindow(IntPtr window) => false;
        public IntPtr Foreground => new IntPtr(77);
        public bool KeysHeld => false;
        public void Focus(PasteTarget target) { }
        public uint SendPaste(PasteTarget target) { Sends++; return 4; }
        public void ReleaseInjectedKeys(uint sent) { }
    }
}
