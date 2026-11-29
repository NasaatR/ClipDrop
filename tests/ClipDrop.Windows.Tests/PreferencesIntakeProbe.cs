using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class PreferencesIntakeProbe
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    private static void MiddleClick(FrameworkElement element)
    {
        var point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        SetCursorPos((int)point.X, (int)point.Y); UiProbe.Pump(50);
        mouse_event(0x20, 0, 0, 0, UIntPtr.Zero); mouse_event(0x40, 0, 0, 0, UIntPtr.Zero); UiProbe.Pump();
    }
    public static void Run(MainWindow previous, DockWindow previousDock, string root, string output, Action<bool, string> check, Action<FrameworkElement, string> render)
    {
        previous.Hide(); previousDock.HideDock();
        var folder = Path.Combine(root, "preferences-intake"); var store = new StateStore(folder); var state = store.Load();
        state.Settings.CollapseWhenIdle = false; state.Settings.AnimationsEnabled = false;
        state.Settings.LibraryFollowsDock = false; state.Settings.DockLeft = 40; state.Settings.DockTop = 30;
        using var session = new ShelfSession(store, state);
        var first = ShelfItem.FromText("Delete only pointed clip"); var other = ShelfItem.FromText("Keep the other clip");
        session.Add(new[] { first, other });
        var library = new MainWindow(session); var dock = new DockWindow(session, library.ShowShelf, library.OpenSettings); dock.ShowDock(); UiProbe.Pump();
        try
        {
            Clipboard.SetText("Middle-click must not paste or copy");
            var button = UiProbe.Find<Button>(dock, b => b.DataContext is ItemRow r && r.Item.Id == first.Id && b.Name == "ClipButton");
            MiddleClick(button);
            check(state.Trash.Any(t => t.Item.Id == first.Id) && state.Items.Any(i => i.Id == other.Id) && Clipboard.GetText() == "Middle-click must not paste or copy",
                "Native middle-click removes only the pointed dock clip without touching the clipboard");
            session.UndoRemove(); UiProbe.Pump();
            state.Settings.MiddleClickDeletes = false; session.ChangeSettings();
            MiddleClick(UiProbe.Find<Button>(dock, b => b.DataContext is ItemRow r && r.Item.Id == first.Id && b.Name == "ClipButton"));
            check(state.Items.Any(i => i.Id == first.Id), "Disabling quick deletion makes middle-click leave the clip intact");
            state.Settings.MiddleClickDeletes = true; session.ChangeSettings();
            library.ShowShelf(); UiProbe.Pump();
            var list = (ListBox)library.FindName("ItemList");
            var row = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == first.Id);
            list.ScrollIntoView(row); UiProbe.Pump();
            MiddleClick((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(row));
            check(state.Trash.Any(t => t.Item.Id == first.Id) && state.Items.Any(i => i.Id == other.Id), "Native middle-click in Library targets the pointed row only");
            var image = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255, 0, 255, 0, 255 }, 8);
            var png = ImageFiles.Encode(image); var source = Path.Combine(folder, "Снимок с пробелами.png"); File.WriteAllBytes(source, png);
            state.Settings.ShareXEnabled = true; session.ChangeSettings(); check(session.TrySave(), "ShareX setup preferences are durable before receiver use");
            using var monitor = new ShareXMonitor(session);
            var launched = 0; var clock = Stopwatch.StartNew();
            var code = ShareXIntake.Receive(new[] { "--import-sharex", source }, folder, () => launched++);
            check(code == 0 && launched == 1 && clock.Elapsed < TimeSpan.FromSeconds(3), "ShareX receiver returns promptly after durable intake without waiting for the main window");
            File.Delete(source);
            var inbox = new ShareXInbox(folder); var id = inbox.PendingIds().Single();
            var drain = monitor.Drain(); while (!drain.IsCompleted) UiProbe.Pump(20); drain.GetAwaiter().GetResult();
            check(state.Items.Single(i => i.CaptureReceiptId == id).IsPinned && inbox.PendingIds().Length == 0 &&
                new StateStore(folder).Load().Items.Any(i => i.CaptureReceiptId == id), "ShareX handoff reaches the single writer, persists dock and History, then acknowledges");
            check(File.ReadAllBytes(state.Items.Single(i => i.CaptureReceiptId == id).FilePath!).SequenceEqual(png), "Removing the ShareX original leaves the exact owned screenshot bytes available");
            state.Settings.ShareXEnabled = false; session.ChangeSettings();
            check(ShareXIntake.Receive(new[] { "--import-sharex", source }, folder, () => launched++) == 3 && inbox.PendingIds().Length == 0,
                "Pausing rejects a handoff before reading even a missing screenshot source");
            var settings = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, () => "test", folder, captureBackup: session.BackupSnapshot);
            settings.Show(); settings.ShowSection("Backups"); UiProbe.Pump(); render((FrameworkElement)settings.Content, Path.Combine(output, "settings-transfer-dark.png"));
            settings.ShowSection("ShareX"); UiProbe.Pump(); render((FrameworkElement)settings.Content, Path.Combine(output, "settings-sharex-dark.png"));
            state.Settings.Theme = "Light"; session.ChangeSettings(); settings.ShowSection("Backups"); UiProbe.Pump(); render((FrameworkElement)settings.Content, Path.Combine(output, "settings-transfer-light.png")); settings.Close();
            UiProbe.Click((Button)library.FindName("HistoryFilter"));
            var sources = (ComboBox)library.FindName("HistorySource"); sources.SelectedIndex = 1; UiProbe.Pump();
            check(list.Items.Cast<ItemRow>().All(r => r.Item.CaptureOrigin == "ShareX") && list.Items.Count == 1, "ShareX History source filter uses typed origin instead of editable groups");
            sources.IsDropDownOpen = true; UiProbe.Pump(); render((FrameworkElement)((Popup)sources.Template.FindName("PART_Popup", sources)).Child, Path.Combine(output, "history-source-menu.png")); sources.IsDropDownOpen = false;
        }
        finally { dock.DisposeView(); library.Hide(); previous.ShowShelf(); previousDock.ShowDock(); }
    }
}
