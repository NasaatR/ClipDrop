using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

// All interactions are property changes or routed events on our own controls.
// No system input, real clipboard, desktop capture or foreground target.
internal static class Round2Probe
{
    private sealed class TestButton : Button
    {
        public void Press(bool pressed) => IsPressed = pressed;
    }

    private static int NonGray(BitmapSource source)
    {
        var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
            if (pixels[i + 3] != 0 && (pixels[i] != pixels[i + 1] || pixels[i] != pixels[i + 2])) count++;
        return count;
    }

    public static void Run(string root, string output, Action<bool, string> check, Action<FrameworkElement, string> render)
    {
        var store = new StateStore(Path.Combine(root, "round2"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        state.Settings.LibraryFollowsDock = false;
        state.Settings.AlwaysOnTop = false;
        state.Settings.Width = 320;
        state.Settings.Height = 490;
        var alpha = ShelfItem.FromText("Alpha"); alpha.IsPinned = true; alpha.Group = "Studio";
        var beta = ShelfItem.FromText("Бета"); beta.Group = "Archive";
        var auto = ShelfItem.FromText("Auto"); auto.HistoryOnly = true; auto.CaptureOrigin = "ShareX";
        state.Items.AddRange([alpha, beta, auto]);
        using var session = new ShelfSession(store, state);
        var originalMotion = Motion.Enabled;
        var library = new MainWindow(session) { ShowActivated = false };
        try
        {
            library.Show();
            UiProbe.Pump();
            var label = library.CountLabel;
            var originalCount = label.Text;
            label.Text = "100000 / 100000";
            library.UpdateLayout();
            var header = (Grid)label.Parent;
            check(label.ActualWidth > 0 && label.TranslatePoint(new Point(label.ActualWidth, 0), header).X <= header.ActualWidth + 1,
                "The count fits the narrow Library header without covering the panel button");
            label.Text = originalCount;
            var list = library.ItemList;
            var search = library.SearchBox;
            var groups = library.GroupFilter;
            var oldGroups = groups.ItemsSource;
            var first = list.Items.Cast<ItemRow>().Single(r => r.Item == alpha);
            list.SelectedItem = first;
            search.Text = "Бе"; search.Text = "alpha";
            library.FlushSearch();
            check(list.Items.Count == 1 && list.SelectedItem == first && library.CountLabel.Text == "1 / 2",
                "Pending Library search flushes the latest term and retains a visible selection");
            check(ReferenceEquals(oldGroups, groups.ItemsSource), "Typing reuses group choices");
            search.Text = "no such clip";
            library.FlushSearch();
            check(list.Items.Count == 0 && list.SelectedItems.Count == 0 && !library.PasteButton.IsEnabled &&
                library.EmptyTitle.Text == "No matching items", "No-result filter clears hidden actions immediately");
            library.ClearSearchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(list.Items.Count == 2 && ReferenceEquals(list.Items[0], first) && search.Text == "",
                "Clear restores cached objects without waiting for a timer");
            search.Text = "БЕТ";
            check(UiProbe.Until(() => list.Items.Count == 1 && ((ItemRow)list.Items[0]).Item == beta),
                "Dispatcher debounce matches the Cyrillic term");
            library.SwitchFilter("Pinned");
            check(list.Items.Count == 0 && library.CountLabel.Text == "0 / 1", "Pinned scope carries a live query");
            search.Clear();
            groups.SelectedItem = "Archive";
            check(list.Items.Count == 0 && !library.ActiveActions.IsVisible, "Group filter also restricts pins");
            groups.SelectedIndex = 0;
            library.SwitchFilter("History");
            library.HistorySource.SelectedIndex = 1;
            check(list.Items.Count == 1 && ((ItemRow)list.Items[0]).Item == auto && library.ClearHistoryButton.IsEnabled,
                "ShareX source narrows History with no real clipboard monitor");
            library.SwitchFilter("All");
            list.SelectedItem = first;
            var replacement = ShelfItem.FromText("Replacement");
            replacement.Id = alpha.Id;
            replacement.IsPinned = true;
            state.Items[0] = replacement;
            session.Change();
            check(list.SelectedItem is ItemRow row && row.Item == replacement && row != first,
                "Restored same-ID clips rebind to current data and keep their selection");
            check(!groups.Items.Contains("Studio"), "A metadata change retires the old group");
            search.Text = "new title";
            library.Hide();
            beta.Title = "New title";
            session.Change();
            library.Show();
            UiProbe.Pump();
            check(list.Items.Count == 1 && ((ItemRow)list.Items[0]).Item == beta, "Reopen reindexes hidden changes and pending search text");
            search.Clear();
            // Default colored glass icons render non-gray pixels; switching to the optional monochrome icon set
            // verifies that window chrome remains strictly neutral R=G=B even with a saturated custom AccentColor.
            state.Settings.UseMonochromeIcons = true;
            foreach (var theme in new[] { "Dark", "Light", "Midnight" })
            {
                state.Settings.Theme = theme;
                state.Settings.AccentColor = "#1878F9";
                session.ChangeSettings();
                UiProbe.Pump();
                var path = Path.Combine(output, $"library-round2-{theme}.png");
                render((FrameworkElement)library.Content, path);
                using var input = File.OpenRead(path);
                var frame = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var count = NonGray(frame);
                check(count == 0 && frame.PixelWidth > 200 && frame.PixelHeight > 200,
                    $"{theme} text-only Library capture (monochrome icon set) has {count} non-gray pixels");
            }
            state.Settings.UseMonochromeIcons = false;
            session.ChangeSettings();
            TestMotion(check);
        }
        finally { library.Hide(); Motion.Enabled = originalMotion; }
    }

    private static void TestMotion(Action<bool, string> check)
    {
        var button = new TestButton { Content = "Press", Style = (Style)Application.Current.FindResource(typeof(Button)) };
        var toggle = new CheckBox { Content = "Toggle" };
        var other = new CheckBox { Content = "Settings", Style = (Style)Application.Current.FindResource("SettingsToggleStyle") };
        var body = new StackPanel { Children = { button, toggle, other } };
        var window = new Window { Content = body, Width = 260, Height = 185, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            UiProbe.Pump();
            var width = button.ActualWidth;
            Motion.Enabled = true;
            button.Press(true);
            foreach (var item in new[] { toggle, other }) item.IsChecked = true;
            var scale = (ScaleTransform)button.RenderTransform;
            check(Motion.Allowed ? UiProbe.Until(() => scale.ScaleX < 1 && scale.ScaleX > .94, 750) : scale.ScaleX == 1,
                "Button press uses a bounded transform or stays still under system reduced motion");
            button.Press(false);
            toggle.IsChecked = false;
            Motion.FilterChanged(body);
            Motion.Enabled = false;
            check(!body.HasAnimatedProperties && body.Opacity == 1 && !scale.HasAnimatedProperties &&
                scale.ScaleX == 1 && scale.ScaleY == 1 && button.ActualWidth == width,
                "Disabling motion while reversing settles clocks without changing layout");
            var left = (Border)toggle.Template.FindName("Knob", toggle);
            var right = (Border)other.Template.FindName("Knob", other);
            check(left.RenderTransform.Value.OffsetX == 0 && right.RenderTransform.Value.OffsetX == 14 &&
                !left.RenderTransform.HasAnimatedProperties && !right.RenderTransform.HasAnimatedProperties,
                "Library and Settings switches settle at their own logical endpoint");
            toggle.IsChecked = true;
            check(left.RenderTransform.Value.OffsetX == 14 && !left.RenderTransform.HasAnimatedProperties,
                "A reduced-motion switch snaps directly into place");
            Motion.SetFeedback(button, false);
            Motion.SetFeedback(button, true);
            button.Press(true); button.Press(false);
            check(button.RenderTransform.Value.IsIdentity, "Reapplying press feedback while disabled stays neutral");
            body.Opacity = .7;
            Motion.Enabled = true;
            Motion.Reveal(body);
            Motion.Enabled = false;
            check(body.Opacity == .7 && !body.HasAnimatedProperties, "An interrupted reveal preserves the owner's base opacity");
        }
        finally { window.Close(); }
    }
}
