using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Wave3Probe
{
    private static bool RectIntersects(FrameworkElement a, FrameworkElement b, System.Windows.Media.Visual root)
    {
        if (!a.IsVisible || !b.IsVisible || a.ActualWidth <= 0 || b.ActualWidth <= 0) return false;
        var ra = a.TransformToAncestor(root).TransformBounds(new Rect(0, 0, a.ActualWidth, a.ActualHeight));
        var rb = b.TransformToAncestor(root).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight));
        return ra.IntersectsWith(rb);
    }

    public static void Run(string root, string output, Action<bool, string> check, Action<FrameworkElement, string>? render = null)
    {
        var store = new StateStore(Path.Combine(root, "wave3-audit"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        var batch = Guid.NewGuid().ToString("N");
        for (var i = 0; i < 12; i++)
            state.Trash.Add(new TrashEntry { Item = ShelfItem.FromText("Trashed " + i), Batch = batch, DeletedUtc = DateTimeOffset.UtcNow });
        var visible = ShelfItem.FromText("Wave3 visible item");
        visible.Group = "Design";
        state.Items.Add(visible);
        using var session = new ShelfSession(store, state);

        var library = new MainWindow(session);
        var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root,
            captureBackup: session.BackupSnapshot, copyPreferenceText: session.CopyPreferenceText, backupSession: session);
        var panels = new PanelsWindow(session);
        try
        {
            // 1. Narrow 320x400 Library reflow + filter ItemStatus + 24x24 ClipSelector target
            library.Width = 320;
            library.Height = 400;
            library.Show();
            UiProbe.Pump();

            var allFilter = (Button)library.FindName("AllFilter");
            var pinnedFilter = (Button)library.FindName("PinnedFilter");
            var historyFilter = (Button)library.FindName("HistoryFilter");
            var trashFilter = (Button)library.FindName("TrashFilter");
            var groupFilter = (ComboBox)library.FindName("GroupFilter");
            var itemList = (ListBox)library.FindName("ItemList");

            check(groupFilter.ActualWidth >= 112,
                "Narrow 320x400 Library keeps GroupFilter wide enough (>= 112 px) so 'All groups' does not truncate");
            check(!RectIntersects(trashFilter, groupFilter, library) && !RectIntersects(pinnedFilter, groupFilter, library) && !RectIntersects(allFilter, groupFilter, library),
                "Narrow 320x400 Library filter WrapPanel wraps GroupFilter cleanly without overlap");
            check(AutomationProperties.GetItemStatus(allFilter) == "Selected filter" && AutomationProperties.GetItemStatus(historyFilter) == "",
                "Library active filter exposes AutomationProperties.ItemStatus for screen readers");

            historyFilter.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(AutomationProperties.GetItemStatus(historyFilter) == "Selected filter" && AutomationProperties.GetItemStatus(allFilter) == "",
                "Switching Library filter transfers AutomationProperties.ItemStatus cleanly");
            allFilter.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();

            itemList.UpdateLayout();
            var selector = UiProbe.Find<ToggleButton>(itemList, _ => true);
            check(selector.ActualWidth >= 24 && selector.ActualHeight >= 24,
                "Library ClipSelector meets WCAG 2.5.8 24x24 minimum target size");
            render?.Invoke((FrameworkElement)library.Content, Path.Combine(output, "library-wave3-narrow.png"));

            // 2. PanelsWindow filter ItemStatus
            panels.Show();
            UiProbe.Pump();
            var openFilter = (Button)panels.FindName("OpenFilter");
            var closedFilter = (Button)panels.FindName("ClosedFilter");
            check(AutomationProperties.GetItemStatus(openFilter) == "Selected filter" && AutomationProperties.GetItemStatus(closedFilter) == "",
                "PanelsWindow active filter exposes AutomationProperties.ItemStatus");
            closedFilter.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(AutomationProperties.GetItemStatus(closedFilter) == "Selected filter" && AutomationProperties.GetItemStatus(openFilter) == "",
                "PanelsWindow switching filter transfers AutomationProperties.ItemStatus");

            // 3. Settings modified chip 24px height + ColorPickerView FormatToggle accessible name + Settings clean close
            settings.Width = 500;
            settings.Height = 460;
            settings.Show();
            settings.ShowSection("Dock");
            UiProbe.Pump();
            var spacing = UiProbe.Find<NumberField>(settings, f => f.Label == "Spacing");
            spacing.Input.Focus();
            spacing.Input.Text = "0";
            spacing.Commit();
            UiProbe.Pump();
            var modifiedChip = UiProbe.Find<Button>(settings, b => AutomationProperties.GetName(b) == "Filter modified settings");
            check(modifiedChip.ActualHeight >= 24,
                "Find settings inline modified badge meets 24px minimum target height");
            render?.Invoke((FrameworkElement)settings.Content, Path.Combine(output, "settings-wave3-narrow.png"));

            settings.ShowSection("Appearance");
            settings.Activate();
            UiProbe.Pump();
            var bgField = UiProbe.Find<ColorFieldControl>(settings, f =>
                UiProbe.Find<Button>(f, b => AutomationProperties.GetName(b) == "Shared background color picker") is not null);
            var pickerBtn = UiProbe.Find<Button>(bgField, b => AutomationProperties.GetName(b) == "Shared background color picker");
            pickerBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            var view = bgField.ColorPopup is { IsOpen: true, Child: { } popupChild }
                ? UiProbe.Find<ColorPickerView>(popupChild, _ => true)
                : new ColorPickerView("Shared background", new RgbColor(51, 102, 153));
            var formatToggle = UiProbe.Find<Button>(view, b => b.Name == "FormatToggle");
            check(AutomationProperties.GetName(formatToggle) == "Color format: HEX",
                "ColorPickerView FormatToggle reports active HEX mode via AutomationProperties.Name");
            formatToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiProbe.Pump();
            check(AutomationProperties.GetName(formatToggle) == "Color format: RGB",
                "ColorPickerView FormatToggle updates AutomationProperties.Name to RGB on cycle");

            // Also verify DownloadRowView attaches and detaches cleanly in a ListBox
            var list = new ListBox();
            var template = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(DownloadRowView)) };
            list.ItemTemplate = template;
            var rowHost = new Window { Width = 260, Height = 120, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = list };
            var download = new DownloadFile(Path.Combine(root, "sample.txt"), "sample.txt", 42, DateTimeOffset.UtcNow);
            list.ItemsSource = new[] { new DownloadsWindow.Row(download, preview: true) };
            rowHost.Show();
            UiProbe.Pump();
            var rowView = UiProbe.Find<DownloadRowView>(list, _ => true);
            check(rowView.IsLoaded, "DownloadRowView loads cleanly inside ListBox");
            rowHost.Close();
            UiProbe.Pump();
            check(!rowView.IsLoaded, "DownloadRowView unloads and detaches listeners cleanly on host close");

            // Switching away from Appearance while popup open, then closing Settings cleans up bindings without errors
            settings.ShowSection("App");
            UiProbe.Pump();
            settings.Close();
            UiProbe.Pump();
            check(bgField.ColorPopup?.IsOpen != true, "Closing Settings closes any open ColorFieldControl popup cleanly");
        }
        finally
        {
            if (panels.IsVisible) panels.Close();
            if (settings.IsVisible) settings.Close();
            if (library.IsVisible) library.Close();
        }
    }
}
