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

internal static class QuickActionProbe
{
    // Tests use local controls and synthetic data only. No global input or clipboard writes.
    public static void Run(string root, string output, Action<bool, string> check, Action<FrameworkElement, string> render)
    {
        foreach (var (extension, label) in new[] {
            (".PNG", "PNG"), (".jpeg", "JPG"), (".JfIf", "JPG"), (".WeBp", "WebP"),
            (".psd", "Photoshop"), (".psb", "Photoshop"), (".fig", "Figma"), (".jam", "Figma")
        })
        {
            var item = new ShelfItem { Kind = ItemKind.File, FilePath = "Пример" + extension };
            check(ClipBadge.For(item) == label, "Semantic badge for " + extension);
        }
        check(ClipBadge.For(new ShelfItem { Kind = ItemKind.Folder, FilePath = "folder.PNG" }) == "Folder" &&
            ClipBadge.For(ShelfItem.FromText("not-an-image.webp")) == "" &&
            ClipBadge.For(new ShelfItem { Kind = ItemKind.File, FilePath = "draft.jpg.txt" }) == "",
            "No false badges on folders, text or double extensions");
        var badge = new ClipBadge();
        var palette = new System.Collections.Generic.HashSet<Color>();
        foreach (var label in new[] { "PNG", "JPG", "WebP", "Figma", "Photoshop", "Folder", "Missing" })
        {
            badge.Label = label;
            var bg = ((SolidColorBrush)badge.Background).Color;
            var fg = ((SolidColorBrush)((TextBlock)badge.Child).Foreground).Color;
            check((bg.R != bg.G || bg.G != bg.B) && palette.Add(bg) && Appearance.Contrast(bg, fg) >= 4.5 &&
                AutomationProperties.GetName(badge) == label,
                label + " has a distinct fill, accessible name and readable foreground");
        }
        badge.Label = "";
        check(badge.Visibility == Visibility.Collapsed && badge.Background is null, "Recycled badges clear the previous highlight");

        var store = new StateStore(Path.Combine(root, "row-actions"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        state.Settings.LibraryFollowsDock = false;
        state.Settings.Width = 320; state.Settings.Height = 520;
        var pixels = new byte[] { 221, 130, 23, 255, 31, 90, 233, 255 };
        var fixture = Path.Combine(root, "Кадр-образец-в-натуральных-цветах-001.png");
        File.WriteAllBytes(fixture, ImageFiles.Encode(BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8)));
        var photo = ShelfItem.FromPath(fixture);
        var note = ShelfItem.FromText("Second item");
        state.Items.AddRange([photo, note]);
        using var session = new ShelfSession(store, state);
        var library = new MainWindow(session);
        var list = library.ItemList;
        ListBoxItem PhotoRow() => UiProbe.Find<ListBoxItem>(list, b => b.DataContext is ItemRow row && row.Item == photo);
        Button Scope() => UiProbe.Find<Button>(PhotoRow(), b => b.Name == "QuickScope");
        try
        {
            library.Show(); library.Activate(); UiProbe.Pump();
            var row = PhotoRow();
            var thumb = UiProbe.Find<Image>(row, b => b.Name == "Thumbnail");
            check(UiProbe.Until(() => thumb.Source is BitmapSource) && thumb.Opacity == 1, "Library loads an unfiltered image");
            var converted = new FormatConvertedBitmap((BitmapSource)thumb.Source!, PixelFormats.Bgra32, null, 0);
            var actual = new byte[pixels.Length];
            converted.CopyPixels(actual, 8, 0);
            check(actual.SequenceEqual(pixels), "The displayed PNG retains both source colors");

            var name = UiProbe.Find<FileNameText>(row, _ => true);
            var width = name.ActualWidth;
            check(row.Focus(), "Keyboard can reach the clip");
            library.UpdateLayout();
            var copy = UiProbe.Find<Button>(row, b => b.Name == "QuickCopy");
            var more = UiProbe.Find<Button>(row, b => b.Name == "QuickMore");
            check(new[] { copy, Scope(), more }.All(b => b.IsVisible && b.ActualHeight >= 24 && b.ActualWidth >= 24 &&
                AutomationProperties.GetName(b).Contains(photo.Title, StringComparison.Ordinal)) &&
                name.ActualWidth == width && name.FullText == photo.Title,
                "Focus reveals named actions without losing title width or canonical name");
            check(library.HandleQuickActionKey(Key.Right, ModifierKeys.Alt) && copy.IsKeyboardFocused &&
                library.HandleQuickActionKey(Key.Left, ModifierKeys.None) && more.IsKeyboardFocused &&
                library.HandleQuickActionKey(Key.Left, ModifierKeys.None) && Scope().IsKeyboardFocused,
                "Alt+Right enters the row actions and Left wraps to the previous action");
            list.SelectAll();
            Scope().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(photo.KeepAfterUse && !note.KeepAfterUse && list.SelectedItems.Count == 2 &&
                AutomationProperties.GetName(Scope()).StartsWith("Use this clip once", StringComparison.Ordinal),
                "One quick action changes only its own clip and preserves the batch selection");
            check(library.HandleQuickActionKey(Key.Escape, ModifierKeys.None) && row.IsKeyboardFocused && library.IsVisible,
                "Escape leaves row actions before closing the Library");
            render((FrameworkElement)library.Content, Path.Combine(output, "library-focused-row.png"));

            session.Remove([photo]);
            library.SwitchFilter("Trash"); UiProbe.Pump();
            var removed = PhotoRow();
            removed.Focus(); library.UpdateLayout();
            check(AutomationProperties.GetName(Scope()).StartsWith("Restore", StringComparison.Ordinal),
                "Quick action follows the current scope in recycled Trash rows");
            Scope().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(state.Items.Contains(photo) && !state.Trash.Any(t => t.Item == photo),
                "A Trash row restores its original, leaving the file intact");
            library.SwitchFilter("History"); UiProbe.Pump();
            PhotoRow().Focus(); library.UpdateLayout();
            Scope().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(session.Pins().Contains(photo) && photo.InHistory && File.Exists(fixture),
                "History action pins only the chosen clip and preserves its history");
        }
        finally { library.Hide(); }
    }
}
