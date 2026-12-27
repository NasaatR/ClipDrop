using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Interaction24Probe
{
    public static void Run(string root, string output, Action<bool, string> check)
    {
        var store = new StateStore(Path.Combine(root, "interaction24-native")); var state = store.Load();
        using var session = new ShelfSession(store, state);
        var reveals = 0;
        using var desktop = new DesktopIntegration(() => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, shakeShow: () => reveals++);
        var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root, desktop: desktop);
        try
        {
            settings.Show(); settings.ShowSection("Dock"); settings.Activate(); UiProbe.Pump();
            var field = UiProbe.Find<NumberField>(settings, f => f.Label == "Opacity");
            state.Settings.DockOpacity = 23.25; field.Sync(); field.BringIntoView(); UiProbe.Pump();
            check(field.ResetButton.Content is System.Windows.Shapes.Path && field.ResetButton.ActualWidth == 32 && field.ResetButton.ActualHeight == 32 && AutomationProperties.GetName(field.ResetButton) == "Reset Opacity",
                "Reset is an actual32-DIP square Lucide icon with a precise accessible name");
            UiProbe.ClickAt(field.Input.PointToScreen(new Point(3, field.Input.ActualHeight / 2)));
            check(field.Input.IsKeyboardFocusWithin && field.Input.SelectionLength == field.Input.Text.Length,
                "Clicking numeric-field padding focuses and selects the whole value across its visible hit area");
            field.Input.Text = "0"; UiProbe.PressKey(0x0D);
            check(state.Settings.DockOpacity == 0, "Full-surface numeric entry still commits exact zero rather than replacing it with a fallback");
            UiProbe.PressKey(0x26, System.Windows.Input.ModifierKeys.Shift);
            check(state.Settings.DockOpacity == .1, "Shift plus Up provides a fine tenth step in the real numeric editor");
            field.Input.Text = "42"; UiProbe.PressKey(0x28);
            check(state.Settings.DockOpacity == 41 && field.Input.Text == "41",
                "CD2 Down steps from a typed draft even before the field has lost focus");
            field.Input.Text = "bad"; UiProbe.PressKey(0x26);
            check(state.Settings.DockOpacity == 41 && field.Input.Text == "bad",
                "CD2 Up leaves an invalid numeric draft intact for correction");
            field.Input.Text = "0.1"; UiProbe.PressKey(0x0D);
            field.Rail.Focus(); UiProbe.PressKey(0x27, System.Windows.Input.ModifierKeys.Shift);
            check(state.Settings.DockOpacity == .2, "Shift plus Right makes the same precise change from the native slider");
            UiProbe.Click(field.ResetButton); check(state.Settings.DockOpacity == 100, "The icon button performs canonical scoped reset");
            settings.Width = 500; settings.Height = 540; UiProbe.Pump();
            var navigation = UiProbe.Find<ComboBox>(settings, c => AutomationProperties.GetName(c) == "Settings destination");
            check(navigation.IsVisible && navigation.SelectedItem as string == "Dock", "Narrow settings use one destination picker rather than wrapping tabs into duplicate rows");
            var find = UiProbe.Find<TextBox>(settings, c => AutomationProperties.GetName(c) == "Find settings");
            find.Focus(); find.Text = "text zoom"; UiProbe.Pump(); UiProbe.PressKey(0x0D); UiProbe.Pump();
            check(settings.SelectedSection == "Downloads" && UiProbe.Find<NumberField>(settings, f => f.Label == "Text zoom").Input.IsKeyboardFocusWithin ||
                settings.SelectedSection == "Downloads" && UiProbe.Find<NumberField>(settings, f => f.Label == "Text zoom").Rail.IsKeyboardFocused,
                "Searching from another destination jumps to the real setting and keeps a keyboard-reachable control");
            var zoom = UiProbe.Find<NumberField>(settings, f => f.Label == "Text zoom"); zoom.Input.Focus(); zoom.Input.Text = "invalid";
            find.Focus(); find.Text = "sensitivity"; UiProbe.PressKey(0x0D); UiProbe.Pump();
            settings.ShowSection("Downloads"); zoom.BringIntoView(); UiProbe.Pump();
            check(zoom.Input.Text == "invalid", "Search navigation retains an invalid numeric draft without rebuilding the controls");
            UiProbe.CaptureWindow(settings, Path.Combine(output, "interaction24-navigation-narrow.png"));
            settings.Width = 820; settings.Height = 720; settings.ShowSection("Appearance"); UiProbe.Pump();
            var color = UiProbe.Find<ColorFieldControl>(settings, f => UiProbe.Find<Button>(f, b => AutomationProperties.GetName(b).EndsWith("color picker", StringComparison.Ordinal)) is { } b && AutomationProperties.GetName(b) == "Shared background color picker");
            UiProbe.Click(UiProbe.Find<Button>(color, b => AutomationProperties.GetName(b) == "Shared background color picker"));
            var view = UiProbe.Find<ColorPickerView>(color.ColorPopup!.Child, _ => true);
            var brightness = view.BrightnessField; brightness.Rail.Value = 1; brightness.Flush(); UiProbe.Pump();
            check(Math.Abs(brightness.Rail.Position - .1) < .0001 && brightness.Rail.ScaleExponent == 2 && brightness.Input.ActualWidth >= 80,
                "The open brightness slider gives one percent ten percent of its travel and exposes a generous exact-value field");
            check(UiProbe.Find<Border>(color.ColorPopup.Child, b => b.Child is ScrollViewer).ActualWidth is >= 350 and <= 372 && view.ColorArea.ActualHeight == 132,
                "The compact picker keeps the visual plane, exact fields and work-area-limited scrolling");
            UiProbe.CaptureWindow(settings, Path.Combine(output, "interaction24-color-precision.png")); color.ColorPopup.IsOpen = false;
            settings.ShowSection("Downloads"); state.Settings.HoverIconScale = 0; state.Settings.HoverTextScale = 0; state.Settings.DimmingDuration = 0; state.Settings.InactiveVisibility = 20; state.Settings.DimInactiveLabels = false;
            session.ChangeSettings(); settings.DownloadPreview.Apply(state.Settings); UiProbe.Pump();
            check(Motion.IconScale == 0 && Motion.TextScale == 0 && Motion.DimmingMs == 0 && (double)settings.DownloadPreview.FindResource("DownloadsIconDimOpacity") == .2 && (double)settings.DownloadPreview.FindResource("DownloadsDimOpacity") == 1,
                "Zero zoom, instant dimming and independent readable-label visibility reach the actual native rendering resources");
            state.Settings.ShakeToShow = true; state.Settings.ShakeIgnoreFullscreen = false; state.Settings.ShakeSensitivity = 50; desktop.ConfigureShake(state.Settings);
            var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(settings).Handle).WorkingArea;
            var x = screen.Left + screen.Width / 2d; var y = screen.Top + screen.Height / 2d;
            UiProbe.MoveTo(new Point(x, y));
            void ShakePointer()
            {
                var strokeStep = 60 * WindowPlacement.Scale(settings);
                foreach (var direction in new[] { 1, -1, 1, -1 })
                    for (var i = 0; i < 3; i++) { x += direction * strokeStep; UiProbe.MoveTo(new Point(x, y), 35); }
            }
            // Keep input queued throughout one burst. Background-priority sampling
            // would miss entire strokes under continuous pointer traffic.
            var feedingInput = true;
            void QueueInput()
            {
                if (!feedingInput) return;
                System.Threading.Thread.Sleep(1);
                settings.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, (Action)QueueInput);
            }
            QueueInput();
            try { ShakePointer(); }
            finally { feedingInput = false; }
            check(UiProbe.Until(() => reveals == 1, 300), "The 20 ms Windows cursor timer recognizes a shake under sustained input without holding a mouse button");
            state.Settings.ShakeToShow = false; desktop.ConfigureShake(state.Settings);
            settings.ShowSection("Dock");
            var trial = UiProbe.Find<Button>(settings, b => b.Content as string == "Test gesture");
            trial.BringIntoView(); UiProbe.Pump(); UiProbe.Click(trial);
            UiProbe.MoveTo(new Point(x, y), 400); ShakePointer();
            check(UiProbe.Until(() => trial.Content as string == "Test again") &&
                UiProbe.Find<TextBlock>(settings, t => t.Text == "Gesture detected").IsVisible && reveals == 1,
                "Testing uses the real sampler while disabled and reports the result without moving Dock");
        }
        finally { settings.Close(); }
    }
}
