using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class InteractionProbe
{
    public static void Run(MainWindow oldLibrary, DockWindow oldDock, string root, string output, Action<bool, string> check)
    {
        oldLibrary.Hide(); oldDock.HideDock();
        var store = new StateStore(Path.Combine(root, "interaction")); var state = store.Load();
        state.Settings.AnimationsEnabled = false; state.Settings.CollapseWhenIdle = false; state.Settings.MirrorDownloads = false; state.Settings.MatchDownloadsDockSize = false;
        using var session = new ShelfSession(store, state); var library = new MainWindow(session);
        using var coordinator = new DockCoordinator(session, library);
        var dock = coordinator.Views.Single();
        try
        {
            var area = WindowPlacement.WorkArea(dock);
            WindowPlacement.MovePixels(dock, area.Left + 80, area.Top + 100); UiProbe.Pump();
            Clipboard.SetText("Only save on release — not while dragging");
            var before = WindowPlacement.PixelBounds(dock);
            var point = dock.QuickSave.PointToScreen(new Point(dock.QuickSave.ActualWidth / 2, dock.QuickSave.ActualHeight / 2));
            UiProbe.DragTo(dock.QuickSave, point + new Vector(70, 45));
            var moved = WindowPlacement.PixelBounds(dock);
            check(moved.Left > before.Left + 40 && moved.Top > before.Top + 20 && state.Items.Count == 0,
                "Dragging the Save button moves the main panel without saving clipboard contents");
            UiProbe.Click(dock.QuickSave);
            check(state.Items.Count == 1 && state.Items[0].Content.Contains("Only save on release"),
                "A normal Save click still captures the clipboard exactly once after a button drag");
            Clipboard.SetText("A small pointer jitter is still one click");
            point = dock.QuickSave.PointToScreen(new Point(dock.QuickSave.ActualWidth / 2, dock.QuickSave.ActualHeight / 2));
            before = WindowPlacement.PixelBounds(dock);
            UiProbe.DragFrom(point, point + new Vector(1, 1));
            check(state.Items.Count == 2 && WindowPlacement.PixelBounds(dock).Location == before.Location,
                "Sub-threshold movement on Save remains a click rather than a panel move");
            Clipboard.SetText("Do not save the next dragged press");
            point = dock.QuickSave.PointToScreen(new Point(dock.QuickSave.ActualWidth / 2, dock.QuickSave.ActualHeight / 2));
            UiProbe.DragTo(dock.QuickSave, point + new Vector(40, 25));
            check(state.Items.Count == 2, "A repeated Save-button drag cannot accidentally dispatch another capture");
            state.Settings.MiddleClickDeletes = false;
            UiProbe.MiddleClick(dock.QuickSave);
            check(dock.Pins.Items.Count == 0 && state.Items.Count == 2 && state.Trash.Count == 0,
                "One middle click on Save clears the dock independently of the individual clip removal preference");
            UiProbe.RightClick(dock.QuickSave, ModifierKeys.Shift);
            var undoClear = dock.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "UndoClearDock"));
            UiProbe.Click(undoClear);
            check(dock.Pins.Items.Count == 2 && state.Items.Count == 2, "The dock menu restores the cleared clips");
            var folder = Path.Combine(root, "interaction-downloads"); Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "A long useful downloaded file name — reference.fig"), "original bytes");
            state.Settings.DownloadsSource = "Folder"; state.Settings.DownloadsFolder = folder; coordinator.OpenDownloads();
            var stack = coordinator.DownloadsView!;
            // A native HWND has whole-pixel bounds. At 125% a 310 DIP request
            // lands on a half pixel, while the stored setting must stay exact.
            bool FitsWidth(double dips) => Math.Abs(WindowPlacement.PixelBounds(stack).Width - dips * WindowPlacement.Scale(stack)) <= .500001;
            bool FitsHeight(double dips) => Math.Abs(WindowPlacement.PixelBounds(stack).Height - dips * WindowPlacement.Scale(stack)) <= .500001;
            check(UiProbe.Until(() => stack.DownloadList.Items.Count == 1, 5000), "The compact redesigned Downloads view receives the shared file catalog");
            UiProbe.Hover(stack.StackButton);
            var shell = (Border)stack.FindName("CapsuleShell");
            check(stack.Width == 272 && stack.StackButton.ActualWidth == 44 && stack.StackButton.ActualHeight == 44 && shell.Padding == new Thickness(0) && shell.BorderThickness == new Thickness(0) && shell.Background is null,
                "Downloads has one 44-DIP icon surface and a compact 272-DIP list without an outer box");
            var clicks = 0; stack.StackButton.Click += (_, _) => clicks++;
            before = WindowPlacement.PixelBounds(stack);
            point = stack.StackButton.PointToScreen(new Point(22, 22));
            UiProbe.DragTo(stack.StackButton, point + new Vector(-70, -45));
            moved = WindowPlacement.PixelBounds(stack);
            check(moved.Left < before.Left - 40 && moved.Top < before.Top - 20 && clicks == 0,
                "Dragging directly on the Downloads icon moves the window and cancels its click action");
            UiProbe.Click(stack.StackButton);
            check(clicks == 1 && !stack.IsCompact, "The Downloads icon still opens its list with one normal click");
            var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root, coordinator);
            settings.Show(); UiProbe.Pump();
            try
            {
                TestIconSettings(settings, state.Settings, check);
                var nav = UiProbe.Find<Button>(settings, b => AutomationProperties.GetName(b) == "Settings: Downloads");
                UiProbe.Click(nav); UiProbe.Pump();
                check(settings.SelectedSection == "Downloads" && !settings.Preview.IsVisible,
                    "Settings navigation shows only the selected section instead of a long scrolling page");
                var width = UiProbe.Find<NumberField>(settings, f => f.Label == "Downloads width");
                UiProbe.Click(width.Input); width.Input.Text = "248"; UiProbe.PressKey(0x0D);
                check(state.Settings.DownloadsWidth == 248 && stack.Width == 248,
                    "Typing an exact width and pressing Enter updates the actual Downloads window");
                UiProbe.PressKey(0x26);
                check(state.Settings.DownloadsWidth == 258 && width.Input.Text == "258" && FitsWidth(258), "Exact entry retains keyboard adjustment alongside the smooth slider");
                UiProbe.Click(width.Input); width.Input.Text = "invalid"; UiProbe.PressKey(0x0D);
                check(state.Settings.DownloadsWidth == 258 && ClipDrop.Windows.Views.FieldFeedback.IsInvalid(width.Input) && width.Input.BorderThickness.Left == 2,
                    "An invalid numeric draft stays visible without writing corrupt settings");
                UiProbe.PressKey(0x1B);
                check(width.Input.Text == "258", "Escape restores the stored number without closing Settings");
                width.Input.Text = "300"; UiProbe.PressKey(0x26);
                check(state.Settings.DownloadsWidth == 310 && width.Input.Text == "310" && FitsWidth(310), "Keyboard steps continue from a valid typed draft instead of discarding it");
                var rows = UiProbe.Find<NumberField>(settings, f => f.Label == "Visible rows"); rows.Input.Text = "6"; rows.Commit();
                var height = UiProbe.Find<NumberField>(settings, f => f.Label == "Download row height"); height.Input.Text = "28"; height.Commit();
                var icon = UiProbe.Find<NumberField>(settings, f => f.Label == "Downloads button size"); icon.Input.Text = "36"; icon.Commit(); UiProbe.Pump();
                check(stack.StackButton.ActualWidth == 36 && UiProbe.Find<ListBoxItem>(stack.DownloadList, _ => true).ActualHeight == 28 && FitsHeight(294),
                    "Row density, row count and icon size update live with coherent native geometry");
                var gap = UiProbe.Find<NumberField>(settings, f => f.Label == "Space between rows"); gap.Input.Text = "8"; gap.Commit(); UiProbe.Pump();
                check(FitsHeight(342) && ((Thickness)settings.DownloadPreview.FindResource("DownloadsRowMargin")).Bottom == 8 && UiProbe.Find<ListBoxItem>(stack.DownloadList, _ => true).Margin.Bottom == 8,
                    "Row spacing updates fitted native geometry and the persistent preview together");
                UiProbe.CaptureWindow(settings, Path.Combine(output, "settings-downloads-precise.png"));
                settings.Width = 560; settings.Height = 540; state.Settings.Theme = "Light"; session.Change(); UiProbe.Pump();
                UiProbe.CaptureWindow(settings, Path.Combine(output, "settings-downloads-narrow-light.png"));
                check(width.Input.ActualWidth >= 60 && settings.SelectedSection == "Downloads", "Precise settings remain usable in the narrow light-theme window");
                var zoom = UiProbe.Find<NumberField>(settings, f => f.Label == "Icon zoom");
                zoom.Input.Text = "175"; zoom.Commit(); UiProbe.Pump();
                check(zoom.Rail.Maximum == 50 && state.Settings.HoverIconScale == 175 && zoom.Input.Text == "175" && Motion.IconScale == 1.75,
                    "Typed zoom stays intact above the slider range and reaches the native render transform");
                zoom.ResetToDefault();
                var reset = UiProbe.Find<Button>(settings, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Reset Downloads layout");
                reset.BringIntoView(); UiProbe.Pump(); UiProbe.Click(reset); UiProbe.Pump();
                check(stack.Width == 272 && state.Settings.DownloadsRows == 5 && stack.StackButton.ActualWidth == SurfaceSizing.DownloadsButton(state.Settings),
                    "Reset Downloads restores compact defaults without changing source or duplication mode");
                settings.ShowSection("Style"); settings.Width = 820; settings.Height = 700; UiProbe.Pump();
                UiProbe.CaptureWindow(settings, Path.Combine(output, "settings-style-motion.png"));
            }
            finally { settings.Close(); }
            ClientAnimationProbe.Run(() => {
            state.Settings.AnimationsEnabled = true; state.Settings.MotionDuration = 300; session.Change();
            if (Environment.GetEnvironmentVariable("CI") == "true") check(Motion.Allowed, "CI exercises enabled disclosure motion rather than skipping positive checks");
            var details = (Border)stack.FindName("Details");
            UiProbe.MoveTo(new Point(area.Left + 5, area.Top + 5));
            check(UiProbe.Until(() => stack.IsCompact && !details.IsVisible, 1800), "The icon completes conceal before the fresh hover reveal");
            before = WindowPlacement.PixelBounds(stack);
            UiProbe.Hover(stack.StackButton);
            check(!stack.IsCompact && WindowPlacement.PixelBounds(stack) == before, "Hover reveal leaves native window geometry and its drag anchor stable");
            if (Motion.Allowed)
            {
                check(details.RenderTransform is TransformGroup group && group.Children.OfType<ScaleTransform>().Any(t => t.HasAnimatedProperties),
                    "Hover reveal uses the configured scale-and-rise motion instead of an opacity-only appearance");
                UiProbe.CaptureWindow(stack, Path.Combine(output, "downloads-motion-in-progress.png"));
                UiProbe.Pump(380);
                check(details.Opacity == 1 && details.RenderTransform is TransformGroup settled && settled.Children.OfType<ScaleTransform>().All(t => t.ScaleX == 1 && t.ScaleY == 1) && settled.Children.OfType<TranslateTransform>().All(t => t.Y == 0),
                    "The spring reveal settles at exact full size and position within its configured duration");
                state.Settings.MotionStyle = "Soft"; session.Change();
                UiProbe.MoveTo(new Point(area.Left + 5, area.Top + 5));
                check(UiProbe.Until(() => stack.IsCompact && !details.IsVisible, 1800), "Soft replay starts only after the first conceal completes");
                UiProbe.Hover(stack.StackButton); UiProbe.Pump(350);
                UiProbe.MoveTo(new Point(area.Left + 5, area.Top + 5));
                check(UiProbe.Until(() => stack.IsCompact && !details.IsVisible, 1800), "Repeated Soft replay waits for completed conceal rather than interrupting it");
                UiProbe.Hover(stack.StackButton);
                check(details.Opacity < .999 && details.RenderTransform is TransformGroup repeated && repeated.Children.OfType<ScaleTransform>().Any(t => t.ScaleX < 1),
                    "Soft motion replays after a completed reveal instead of mistaking stopped clocks for an interrupted animation");
            }
            state.Settings.AnimationsEnabled = false; session.Change(); UiProbe.Pump();
            check(details.Opacity == 1 && details.RenderTransform is TransformGroup stopped && stopped.Children.All(t => !t.HasAnimatedProperties),
                "Turning motion off immediately stops active reveal transforms and leaves content readable");
            UiProbe.CaptureWindow(stack, Path.Combine(output, "downloads-single-icon-narrow.png"));
            }, check);
            session.TrySave(); var reloaded = new StateStore(store.Root).Load();
            check(reloaded.Settings.DownloadsWidth == 272 && reloaded.Settings.DownloadsRowHeight == 45 && reloaded.Settings.MotionDuration == 300,
                "Layout reset and custom motion duration survive storage restart");
        }
        finally { library.Hide(); IconAssets.Initialize(root); oldDock.ShowDock(); oldLibrary.ShowShelf(); }
    }
    private static void TestIconSettings(SettingsWindow window, ShelfSettings settings, Action<bool, string> check)
    {
        UiProbe.Click(UiProbe.Find<Button>(window, b => AutomationProperties.GetName(b) == "Settings: Icons"));
        var groupPicker = UiProbe.Find<ComboBox>(window, b => AutomationProperties.GetName(b) == "Settings group");
        check(!groupPicker.IsVisible, "Icons uses the gallery directly with no group dropdown");
        var width = window.Width;
        window.Width = window.MinWidth;
        window.ShowSection("Dock"); UiProbe.Pump();
        check(groupPicker.IsVisible && groupPicker.Items.Cast<object>().All(item => item is string) && groupPicker.SelectedItem is string,
            "Compact group navigation exposes plain labels instead of internal search records");
        window.ShowSection("Icons"); UiProbe.Pump();
        check(!groupPicker.IsVisible, "Narrow Icons view also omits the group dropdown");
        window.Width = width; UiProbe.Pump();
        var gallery = UiProbe.Find<ListBox>(window, b => AutomationProperties.GetName(b) == "Customizable icons");
        var items = gallery.Items.Cast<ListBoxItem>().ToArray();
        var left = items[0].TranslatePoint(new Point(), gallery);
        var right = items[1].TranslatePoint(new Point(), gallery);
        check(window.SelectedSection == "Icons" && items.Length == AppIcon.Roles.Count && left.Y == right.Y && right.X > left.X,
            "The Icons section displays multiple live icon tiles per row");
        var floppy = UiProbe.Find<Button>(window, b => AutomationProperties.GetName(b) == "Floppy disk");
        var bookmark = UiProbe.Find<Button>(window, b => AutomationProperties.GetName(b) == "Bookmark");
        var iconStyle = UiProbe.Find<SegmentedControl>(window, c => AutomationProperties.GetName(c) == "Icon style");
        var originalSave = Application.Current.Resources["IconImage.Save"];
        check(floppy.IsVisible && bookmark.IsVisible && iconStyle.IsVisible && !settings.UseMonochromeIcons,
            "Save variants and Color glass default icon style are immediately available in Icons");
        static bool HasColoredPixels(object? resource)
        {
            if (resource is not System.Windows.Media.Imaging.BitmapSource src) return false;
            var bgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            var stride = bgra.PixelWidth * 4;
            var buf = new byte[stride * bgra.PixelHeight];
            bgra.CopyPixels(buf, stride, 0);
            for (var i = 0; i < buf.Length; i += 4)
                if (buf[i + 3] > 20 && (buf[i] != buf[i + 1] || buf[i + 1] != buf[i + 2])) return true;
            return false;
        }
        check(HasColoredPixels(originalSave), "Default Save icon renders the colored frosted-glass artwork");
        iconStyle.SelectIndex(1); UiProbe.Pump();
        var monochromeSave = Application.Current.Resources["IconImage.Save"];
        check(settings.UseMonochromeIcons && !ReferenceEquals(originalSave, monochromeSave) && !HasColoredPixels(monochromeSave),
            "Selecting Line (monochrome) switches live icons to monochrome line artwork");
        iconStyle.SelectIndex(0); UiProbe.Pump();
        check(!settings.UseMonochromeIcons && ReferenceEquals(originalSave, Application.Current.Resources["IconImage.Save"]),
            "Selecting Color glass restores the cached colored glass artwork");
        UiProbe.Click(bookmark);
        check(settings.UseSaveBookmarkIcon && !ReferenceEquals(originalSave, Application.Current.Resources["IconImage.Save"]) &&
            AutomationProperties.GetItemStatus(bookmark) == "Current style", "Bookmark selection switches the live Save artwork");
        UiProbe.Click(floppy);
        check(!settings.UseSaveBookmarkIcon && ReferenceEquals(originalSave, Application.Current.Resources["IconImage.Save"]),
            "Switching back restores the original cached Save artwork");
        gallery.SelectedIndex = 1; UiProbe.Pump();
        var chosen = (string)items[1].Tag;
        var arrow = UiProbe.Find<Button>(window, b => AutomationProperties.GetName(b) == "Down arrow");
        var folder = UiProbe.Find<Button>(window, b => AutomationProperties.GetName(b) == "Folder + arrow");
        var defaultIcon = Application.Current.Resources["IconImage.Downloads"];
        folder.BringIntoView(); UiProbe.Pump();
        UiProbe.Click(folder);
        check(settings.UseDownloadsFolderIcon && !ReferenceEquals(defaultIcon, Application.Current.Resources["IconImage.Downloads"]) &&
              AutomationProperties.GetItemStatus(folder) == "Current style", "Choosing the folder switches the live Downloads artwork");
        UiProbe.Click(arrow);
        check(!settings.UseDownloadsFolderIcon && ReferenceEquals(defaultIcon, Application.Current.Resources["IconImage.Downloads"]),
            "Switching back restores the original cached Downloads arrow");
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 10, 20, 30, 255, 30, 20, 10, 0 }, 8);
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        png.Save(stream);
        var clipboard = new DataObject();
        clipboard.SetData("PNG", new MemoryStream(stream.ToArray()), false);
        Clipboard.SetDataObject(clipboard, true);
        Button Action(string label)
        {
            var button = UiProbe.Find<Button>(window, b => b.IsVisible && Equals(b.Content, label));
            button.BringIntoView(); UiProbe.Pump();
            return button;
        }
        UiProbe.Click(Action("Paste image"));
        check(UiProbe.Until(() => settings.PngIcons.ContainsKey(chosen)) && !settings.PngIcons.ContainsKey("Save"),
            "Pasting an image replaces only the selected icon");
        UiProbe.Click(Action("Copy pack"));
        check(UiProbe.Until(() => Clipboard.ContainsText() && Clipboard.GetText().Contains("ClipDrop.Appearance")),
            "Copy pack puts a restorable portable appearance in the clipboard");
        UiProbe.Click(Action("Use default"));
        UiProbe.Click(Action("Paste pack"));
        check(UiProbe.Until(() => settings.PngIcons.ContainsKey(chosen)), "Paste pack restores the original icon");
        UiProbe.Click(Action("Use as my default"));
        UiProbe.Click(Action("Use default"));
        UiProbe.Click(Action("Restore my default"));
        check(settings.PngIcons.ContainsKey(chosen) && settings.SavedStyles.Any(style => style.IsDefault),
            "Restore my default re-applies the saved icon pack");
    }

}
