using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Settings23Probe
{
    public static void Run(string root, string output, Action<bool, string> check)
    {
        var store = new StateStore(Path.Combine(root, "settings23-native")); var state = store.Load();
        state.Settings.AnimationsEnabled = false; state.Settings.CollapseWhenIdle = false;
        using var session = new ShelfSession(store, state);
        session.Add(new[] { ShelfItem.FromText("Native settings clip — Пример") });
        var library = new MainWindow(session); library.Show();
        using var coordinator = new DockCoordinator(session, library);
        var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root, coordinator, session.BackupSnapshot, session.CopyPreferenceText, session);
        try
        {
            settings.Show(); settings.ShowSection("Dock"); settings.Activate(); UiProbe.Pump();
            state.Settings.DockOpacity = 63; session.ChangeSettings(); settings.ShowSection("Appearance"); settings.ShowSection("Dock");
            var opacity = UiProbe.Find<NumberField>(settings, f => f.Label == "Opacity"); opacity.Sync();
            check(opacity.Input is Wpf.Ui.Controls.NumberBox, "Settings use the actual WPF UI numeric control with the ClipDrop theme adapter");
            UiProbe.DoubleClickAt(opacity.Rail.PointToScreen(new Point(opacity.Rail.ActualWidth * .35, opacity.Rail.ActualHeight / 2))); UiProbe.Pump(100);
            check(state.Settings.DockOpacity == 100 && !opacity.Rail.IsScrubbing,
                "Real slider double-click cancels capture and resets the parameter without a late drag overwrite");
            opacity.Input.Focus(); opacity.Input.Text = "28.5"; UiProbe.PressKey(0x0D);
            check(state.Settings.DockOpacity == 28.5, "Exact numeric entry preserves useful fractional settings");
            UiProbe.Click(opacity.ResetButton); check(state.Settings.DockOpacity == 100, "A visible keyboard-accessible Reset button uses the canonical default");
            state.Settings.DockSpacing = 18; session.ChangeSettings();
            var spacing = UiProbe.Find<NumberField>(settings, f => f.Label == "Spacing"); spacing.Sync(); spacing.Rail.Value = 12;
            spacing.ResetToDefault(); UiProbe.Pump(100);
            check(state.Settings.DockSpacing == 4 && session.TrySave() && new StateStore(store.Root).Load().Settings.DockSpacing == 4,
                "Reset wins over an earlier queued slider preview and survives store acknowledgement and reload");
            settings.Width = 500; settings.Height = 540; UiProbe.Pump();
            check(opacity.Rail.ActualWidth >= 48 && !opacity.Rail.TransformToAncestor(opacity).TransformBounds(new Rect(opacity.Rail.RenderSize)).IntersectsWith(
                opacity.Input.TransformToAncestor(opacity).TransformBounds(new Rect(opacity.Input.RenderSize))),
                "Narrow real-content settings keep sliders and exact values in separate non-overlapping columns");
            UiProbe.CaptureWindow(settings, Path.Combine(output, "settings23-dock-narrow.png"));
            settings.Width = 820; settings.Height = 720; settings.ShowSection("Appearance"); UiProbe.Pump();
            check(settings.SelectedSection == "Appearance", "Style, icons and Library typography share one appearance destination");
            var field = UiProbe.Find<ColorFieldControl>(settings, f => UiProbe.Find<Button>(f, b => AutomationProperties.GetName(b).EndsWith("color picker", StringComparison.Ordinal)) is { } b && AutomationProperties.GetName(b) == "Shared background color picker");
            UiProbe.Click(UiProbe.Find<Button>(field, b => AutomationProperties.GetName(b) == "Shared background color picker"));
            var view = UiProbe.Find<ColorPickerView>(field.ColorPopup!.Child, _ => true);
            check(view.SaturationField.IsVisible && view.BrightnessField.IsVisible && view.HueSlider.IsVisible,
                "The open color editor exposes hue, saturation and brightness with exact numeric values");
            view.HueSlider.Value = 220; view.SaturationField.Rail.Value = 65; view.BrightnessField.Rail.Value = 45;
            field.Flush();
            var expected = ColorValues.FromHsv(new(220, .65, .45)).Hex;
            check(state.Settings.SharedBackgroundColor == expected, "Flushing all color channels commits the latest complete HSV preview");
            UiProbe.Find<Button>(settings, b => b.Content as string == "Copy appearance").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(UiProbe.Until(() => Clipboard.ContainsText() && Clipboard.GetText().Contains("ResolvedColors"), 5000) &&
                JsonSerializer.Deserialize<AppearancePackage>(Clipboard.GetText())!.Style.SharedBackgroundColor == expected,
                "Copy appearance captures current HSV controls rather than an older delayed preview");
            view.SaturationField.Input.Focus(); view.SaturationField.Input.Text = "invalid"; view.HueSlider.Focus(); UiProbe.Pump();
            check(view.SaturationField.Input.Text == "invalid" && state.Settings.SharedBackgroundColor == expected,
                "WPF UI integration retains invalid channel drafts without silently replacing them with zero");
            UiProbe.CaptureWindow(settings, Path.Combine(output, "settings23-appearance-dark.png"));
            field.ColorPopup.IsOpen = false; state.Settings.SetSharedTheme("Light"); session.ChangeSettings();
            UiProbe.Click(UiProbe.Find<Button>(field, b => AutomationProperties.GetName(b) == "Shared background color picker"));
            UiProbe.CaptureWindow(settings, Path.Combine(output, "settings23-appearance-light.png")); field.ColorPopup!.IsOpen = false;
            settings.ShowSection("Capture"); settings.Close();
            var reopened = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root);
            try { reopened.Show(); check(reopened.SelectedSection == "Capture", "Reopening Settings restores its last destination without putting navigation state in appearance values"); }
            finally { reopened.Close(); }

            var dock = coordinator.Views.First(); var display = dock.Assignment!.Display; var scale = WindowPlacement.Scale(dock);
            dock.Assignment.Layout.AnchorX = display.Width / scale - 42; dock.Assignment.Layout.OffsetY = 120;
            coordinator.Reconcile(false); UiProbe.Pump();
            check(dock.OpensLeft, "Auto expansion places Save on the right when the dock is near the screen's right edge");
            var before = dock.QuickSave.PointToScreen(new Point(dock.QuickSave.ActualWidth / 2, dock.QuickSave.ActualHeight / 2));
            session.Add(new[] { ShelfItem.FromText("Second native clip") }); UiProbe.Pump(100);
            var after = dock.QuickSave.PointToScreen(new Point(dock.QuickSave.ActualWidth / 2, dock.QuickSave.ActualHeight / 2));
            check(Math.Abs(before.X - after.X) <= 1 && Math.Abs(before.Y - after.Y) <= 1,
                "Appending a clip grows the dock leftward while retaining the physical Save anchor");
            var strip = (DockStrip)dock.FindName("Strip"); strip.SetCompact(true); UiProbe.Pump(100);
            var painted = CompactProbe.PaintedBounds(strip); var faceCenter = strip.PointToScreen(new Point(painted.X + painted.Width / 2d, painted.Y + painted.Height / 2d));
            check(Math.Abs(faceCenter.X - after.X) <= 1, "Left-opening compact surface remains centered around Save on the right");
            UiProbe.CaptureWindow(dock, Path.Combine(output, "dock23-left-compact.png")); strip.SetCompact(false);
            UiProbe.CaptureWindow(dock, Path.Combine(output, "dock23-left-expanded.png"));
            state.Settings.DockDirection = "Right"; session.ChangeSettings(); UiProbe.Pump();
            check(!dock.OpensLeft, "Explicit right expansion applies to live dock windows");
        }
        finally { settings.Close(); library.Hide(); }
    }
}
