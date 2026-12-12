using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Settings46Probe
{
    public static void Run(string root, string output, Action<bool, string> check, Action<FrameworkElement, string>? render = null)
    {
        var store = new StateStore(Path.Combine(root, "settings46-ui"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        using var session = new ShelfSession(store, state);
        var window = new SettingsWindow(state.Settings, session.ChangeSettings, session.TrySave, session.Report, store.Root);
        try
        {
            window.Show();
            window.Activate();
            UiProbe.Pump();
            check(window.SelectedSection == "Capture", "New settings profiles start at Capture");
            foreach (var name in new[] { "Capture", "Naming & Routing", "Hotkeys", "Appearance", "Export & Import" })
            {
                var button = UiProbe.Find<Button>(window, b => AutomationProperties.GetName(b) == "Settings: " + name);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiProbe.Pump();
                check(window.SelectedSection == name && AutomationProperties.GetItemStatus(button) == "Current section",
                    "Settings sidebar opens " + name);
            }
            window.ShowSection("Backups");
            var mode = UiProbe.Find<SegmentedControl>(window, c => AutomationProperties.GetName(c) == "Import mode");
            var transfer = UiProbe.Find<SettingsTransferSection>(window, _ => true);
            check(window.SelectedSection == "Export & Import" && mode.SelectedValue == "Merge",
                "Legacy Backups opens the snapshot page and defaults to Merge");
            mode.SelectIndex(1);
            var incoming = SettingsBundle.Clone(state.Settings);
            incoming.SiteRoutes.Add(new SiteRoute("example.com", @"C:\Examples", "{name}"));
            incoming.RoutingSinceUtc = DateTimeOffset.UtcNow;
            var package = SettingsBundle.Decode(SettingsBundle.Export(incoming, store.Root));
            check(mode.SelectedValue == "Replace" && transfer.CommitImportedPackage(package, false, false) &&
                state.Settings.SiteRoutes.Count == 1 && state.Settings.RoutingSinceUtc is null,
                "Full replacement commits imported rules paused");
            check(transfer.UndoLastImport() && state.Settings.SiteRoutes.Count == 0,
                "Undo restores pre-import routing state");
            check(transfer.CommitImportedPackage(package, true, false), "Merge accepts a reviewed full snapshot");
            state.Settings.StartHidden = !state.Settings.StartHidden;
            check(!transfer.UndoLastImport() && state.Settings.SiteRoutes.Count == 1 && !transfer.UndoButton.IsVisible,
                "Undo refuses to overwrite a newer local preference edit");
            window.Width = 500;
            window.Height = 460;
            window.ShowSection("Hotkeys");
            UiProbe.Pump();
            var compact = UiProbe.Find<ComboBox>(window, c => AutomationProperties.GetName(c) == "Settings destination");
            check(compact.IsVisible && compact.Items.Cast<string>().Contains("Naming & Routing"),
                "Narrow settings retain access to all workflow destinations");
            var shotPath = Path.Combine(output, "settings46-hotkeys-narrow.png");
            if (render is not null) render((FrameworkElement)window.Content, shotPath);
            else UiProbe.CaptureWindow(window, shotPath);
            var (find, _, results) = window.FindSearchControls;
            find.Focus();
            find.Text = "домен";
            UiProbe.Pump();
            check(results.Items.Cast<object>().Any(item => item.ToString() == "Site rules"),
                "Settings search resolves a Russian domain keyword");
            find.Clear();
        }
        finally { window.Close(); }
    }
}
