using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Views;
using ClipDrop.Windows.Services;

internal static class ColorSettingsProbe
{
    private static void CapturePopup(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(element.ActualWidth)), Math.Max(1, (int)Math.Ceiling(element.ActualHeight)), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
    public static void Run(MainWindow library, string output, Action<bool, string> check)
    {
        var state = library.Session.State.Settings; var saved = state.Snapshot();
        var settings = new SettingsWindow(state, library.Session.ChangeSettings, library.Session.TrySave, library.Session.Report, library.Session.Root, copyPreferenceText: library.Session.CopyPreferenceText) { Owner = library };
        try
        {
            state.DockPalette = "Light"; state.DockColor = "#F5F5F7"; state.LibraryPalette = "Midnight"; library.Session.ChangeSettings();
            settings.Show(); settings.ShowSection("Appearance"); settings.Activate(); UiProbe.Pump();
            check(state.HasColorOverrides, "Opening Style preserves existing individual color overrides");
            var field = UiProbe.Find<ColorFieldControl>(settings, f => AutomationProperties.GetName(UiProbe.Find<Button>(f, b => AutomationProperties.GetName(b).EndsWith("color picker", StringComparison.Ordinal))) == "Shared background color picker");
            var pick = UiProbe.Find<Button>(field, b => AutomationProperties.GetName(b) == "Shared background color picker");
            UiProbe.ClickAt(pick.PointToScreen(new Point(pick.ActualWidth / 2, pick.ActualHeight / 2)));
            check(field.ColorPopup is { IsOpen: true }, "One click opens the actual custom color plane instead of an intermediary palette or Windows dialog");
            var view = UiProbe.Find<ColorPickerView>(field.ColorPopup!.Child, _ => true);
            check(view.ColorArea.IsVisible && !UiProbe.Find<Expander>(view, e => e.Name == "ExactValues").IsExpanded,
                "Visual selection and HEX are directly visible while optional RGB channels stay collapsed");
            var tone = UiProbe.Find<Button>(view, b => AutomationProperties.GetName(b) == "Use #606060"); UiProbe.Click(tone); UiProbe.Pump();
            check(state.SharedBackgroundColor == "#606060" && !state.HasColorOverrides && settings.Background is SolidColorBrush bg && bg.Color == (Color)ColorConverter.ConvertFromString("#606060"),
                "Choosing a shared color links Dock, Downloads, Library and menus and updates live appearance");
            UiProbe.Find<Button>(view, b => b.Name == "PreviousButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.SharedBackgroundColor == saved.SharedBackgroundColor && state.DockColor == "#F5F5F7" && state.LibraryPalette == "Midnight", "The comparison swatch restores the opening shared color and its surface overrides");
            UiProbe.Click(tone); field.ColorPopup.IsOpen = false; UiProbe.Pump(); UiProbe.Click(pick);
            view = UiProbe.Find<ColorPickerView>(field.ColorPopup.Child, _ => true);
            check(UiProbe.Find<Button>(view, b => AutomationProperties.GetName(b) == "Reuse #606060").IsVisible,
                "The final applied color is available in the recent strip on the next opening");
            var exact = UiProbe.Find<Expander>(view, e => e.Name == "ExactValues"); exact.IsExpanded = true; UiProbe.Pump();
            var input = UiProbe.Find<TextBox>(view, t => t.Name == "HexInput"); input.Focus(); input.Text = "#GG0000"; UiProbe.PressKey(0x0D);
            check(state.SharedBackgroundColor == "#606060" && ClipDrop.Windows.Views.FieldFeedback.IsInvalid(input) && input.BorderThickness.Left == 2, "Invalid exact input stays a draft without changing the valid preview");
            field.ColorPopup.IsOpen = false; UiProbe.Pump();
            UiProbe.Click(pick); view = UiProbe.Find<ColorPickerView>(field.ColorPopup.Child, _ => true); input = UiProbe.Find<TextBox>(view, t => t.Name == "HexInput");
            check(input.Text == "#GG0000", "Closing and reopening the color popup retains an unfinished exact draft");
            input.Focus(); UiProbe.Escape(); check(input.Text == "#606060" && field.ColorPopup.IsOpen, "First Escape discards invalid text while preserving the preview");
            input.Focus(); input.Text = "123456"; UiProbe.PressKey(0x0D);
            check(state.SharedBackgroundColor == "#123456" && settings.Background is SolidColorBrush custom && custom.Color.R == custom.Color.G && custom.Color.G == custom.Color.B, "Exact HEX without a hash commits through the native keyboard route");
            view.HueSlider.Value = 210; UiProbe.Pump(30);
            var area = view.ColorArea;
            UiProbe.ClickAt(area.PointToScreen(new Point(area.ActualWidth * .65, area.ActualHeight * .25))); UiProbe.Pump(80);
            ColorValues.TryParse(state.SharedBackgroundColor, out var selected); var hsv = ColorValues.ToHsv(selected);
            check(Math.Abs(hsv.Hue - 210) < 2 && Math.Abs(hsv.Saturation - .65) < .03 && Math.Abs(hsv.Value - .75) < .03,
                "A real pointer gesture selects saturation and brightness with the current hue");
            UiProbe.CaptureWindow(settings, Path.Combine(output, "settings21-shared-colors-dark.png"));
            CapturePopup((FrameworkElement)field.ColorPopup.Child, Path.Combine(output, "settings21-color-picker-dark.png"));
            view.HueSlider.Value = 60;
            var currentPreview = ColorValues.FromHsv(view.ColorArea.Value with { Hue = 60 }).Hex;
            Clipboard.SetText("Before copying the latest color preview");
            UiProbe.Find<Button>(settings, b => b.Content as string == "Copy appearance").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(UiProbe.Until(() => Clipboard.ContainsText() && Clipboard.GetText().Contains("ResolvedColors", StringComparison.Ordinal), 5000) &&
                JsonSerializer.Deserialize<AppearancePackage>(Clipboard.GetText())!.Style.SharedBackgroundColor == currentPreview,
                "Copy appearance flushes the latest coalesced color preview even before the pointer leaves its picker");
            var appTheme = UiProbe.Find<SegmentedControl>(settings, c => AutomationProperties.GetName(c) == "App theme");
            view.HueSlider.Value = 80; appTheme.SelectIndex(1); UiProbe.Pump(100);
            check(state.Theme == "Light" && state.SharedBackgroundColor == "" && !state.HasColorOverrides,
                "A queued color gesture cannot overwrite a later app-theme change");
            field.ColorPopup.IsOpen = false; UiProbe.Pump();
            Clipboard.SetText("#ABC");
            UiProbe.Find<Button>(field, b => AutomationProperties.GetName(b) == "Paste Shared background color").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.SharedBackgroundColor == "#AABBCC", "The square paste button applies a clipboard color directly without activating the editor");
            Clipboard.SetText("not a color");
            UiProbe.Find<Button>(field, b => AutomationProperties.GetName(b) == "Paste Shared background color").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.SharedBackgroundColor == "#AABBCC", "Unrelated clipboard text preserves the current appearance");
            Clipboard.SetText("#777777");
            UiProbe.Find<Button>(field, b => AutomationProperties.GetName(b) == "Paste Shared background color").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var opacity = (double)settings.FindResource("DownloadsDimOpacity");
            var raised = ((SolidColorBrush)settings.FindResource("Raised")).Color;
            var muted = ((SolidColorBrush)settings.FindResource("Muted")).Color;
            check(Appearance.Contrast(Appearance.Mix(raised, muted, opacity), raised) >= 4.5,
                "Inactive-row opacity adapts to a medium-gray custom palette instead of reducing text below the contrast floor");
            Clipboard.SetText("#ABC");
            UiProbe.Find<Button>(field, b => AutomationProperties.GetName(b) == "Paste Shared background color").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            state.DockColor = "#224466"; state.LibraryPalette = "Midnight"; library.Session.ChangeSettings();
            var overrides = UiProbe.Find<Expander>(settings, e => (e.Header as string)?.StartsWith("Per-surface colors", StringComparison.Ordinal) == true);
            overrides.IsExpanded = true; UiProbe.Pump();
            UiProbe.Find<Button>(settings, b => b.Content as string == "Use shared colors everywhere").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var sharedBrush = ((SolidColorBrush)settings.FindResource("Surface")).Color;
            var dockMatches = ((SolidColorBrush)settings.Preview.FindResource("Surface")).Color == sharedBrush;
            settings.ShowSection("Downloads"); UiProbe.Pump();
            check(!state.HasColorOverrides && dockMatches && ((SolidColorBrush)settings.DownloadPreview.FindResource("Surface")).Color == sharedBrush,
                "The shared action synchronizes the real dock and Downloads preview resources");
            settings.ShowSection("Appearance"); UiProbe.Pump();
            var menu = ClipMenu.Create(library.Session, new[] { ShelfItem.FromText("Shared-color probe") }, settings, true);
            menu.PlacementTarget = pick; menu.IsOpen = true; UiProbe.Pump();
            check(((SolidColorBrush)menu.FindResource("Surface")).Color == ((SolidColorBrush)settings.FindResource("Surface")).Color,
                "An opened dock menu inherits the same shared base palette");
            CapturePopup(menu, Path.Combine(output, "settings21-shared-menu.png")); menu.IsOpen = false;
            UiProbe.Find<Button>(settings, b => b.Content as string == "Copy appearance").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(UiProbe.Until(() => Clipboard.ContainsText() && Clipboard.GetText().Contains("ResolvedColors", StringComparison.Ordinal), 5000), "Copy appearance includes the effective shared colors");
            var package = JsonSerializer.Deserialize<AppearancePackage>(Clipboard.GetText())!;
            check(package.Style.SharedBackgroundColor == "#AABBCC" && package.ResolvedColors["SharedBackground"] == ThemeColors.Neutral("#AABBCC") && package.ResolvedColors["DownloadsBackground"] == ThemeColors.Neutral("#AABBCC") && package.Style.DockPalette == "Shared", "Copied appearance preserves both inheritance and actual surface colors");
            UiProbe.Click(pick); UiProbe.Pump(); view = UiProbe.Find<ColorPickerView>(field.ColorPopup.Child, _ => true);
            check(((SolidColorBrush)((Border)field.ColorPopup.Child).Background).Color == ((SolidColorBrush)settings.FindResource("Raised")).Color,
                "The open visual picker follows the current light theme");
            CapturePopup((FrameworkElement)field.ColorPopup.Child, Path.Combine(output, "settings21-color-picker-light.png"));
            UiProbe.Escape(); UiProbe.Pump(); check(!field.ColorPopup.IsOpen, "Escape dismisses the active visual picker without reverting live values");
            settings.Width = 500; settings.Height = 540; settings.ShowSection("Dock"); UiProbe.Pump();
            var spacing = UiProbe.Find<NumberField>(settings, n => n.Label == "Spacing");
            check(spacing.ActualWidth >= 230 && spacing.IsVisible && settings.Preview.IsVisible, "Narrow settings keep full-width sliders and the combined appearance preview");
            settings.ShowSection("Style");
            UiProbe.Find<Button>(settings, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Reset shared colors").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.SharedBackgroundColor == "" && state.AccentColor == "" && state.Theme == "Light" && !state.HasColorOverrides, "Shared reset restores linked defaults without changing the selected theme");
        }
        finally { settings.Close(); saved.CopyTo(state); library.Session.ChangeSettings(); }
    }
}
