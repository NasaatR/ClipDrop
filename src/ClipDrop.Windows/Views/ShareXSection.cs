using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed class ShareXSection : StackPanel, IDisposable
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(2) };
    public ShareXSection(ShelfSettings settings, string root, Action changed, Func<bool> save, Action<string>? copyPreferenceText = null)
    {
        var path = Environment.ProcessPath ?? "ClipDrop.exe";
        var guide = new StackPanel();
        Children.Add(new Expander { Header = "Setup guide", Content = guide, Margin = new Thickness(0, 6, 0, 6) });
        Children.Add(new TextBlock { Text = "Connect a screenshots folder", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 5) });
        guide.Children.Add(new TextBlock { Text = "1. In ShareX → After capture tasks, enable Save image to file.\n2. Connect that screenshots folder below. Monthly subfolders are included.\n3. Take a new screenshot with ClipDrop running.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        var actions = new WrapPanel(); Children.Add(actions);
        var choose = new Button { Content = "Connect screenshots folder…" }; actions.Children.Add(choose);
        var detect = new Button { Content = "Use detected folder" }; actions.Children.Add(detect);
        var disconnect = new Button { Content = "Disconnect folder" }; actions.Children.Add(disconnect);
        var selected = new TextBox { IsReadOnly = true, Margin = new Thickness(0, 4, 0, 3) };
        System.Windows.Automation.AutomationProperties.SetName(selected, "Connected ShareX screenshots folder"); Children.Add(selected);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 4) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(status);
        string? detected = null; string? localNotice = null; long noticeUntil = 0;
        var refreshingStatus = false;
        void SetNotice(string text) { localNotice = text; noticeUntil = Environment.TickCount64 + 6000; }
        async void Update()
        {
            if (!IsVisible) return;
            selected.Text = settings.ShareXWatchFolder.Length == 0 ? "No folder connected" : settings.ShareXWatchFolder;
            disconnect.IsEnabled = settings.ShareXWatchFolder.Length > 0;
            detect.IsEnabled = detected is not null;
            if (localNotice is not null && Environment.TickCount64 < noticeUntil) { status.Text = localNotice; return; }
            localNotice = null;
            if (!settings.ShareXEnabled) { status.Text = "Receiving is paused · turn on Receive ShareX screenshots above"; return; }
            if (refreshingStatus) return;
            refreshingStatus = true;
            try
            {
                var liveStatus = await Task.Run(() => ShareXFolderMonitor.Status(root) + "\n" + ShareXIntake.Status(root));
                if (IsVisible && localNotice is null && settings.ShareXEnabled) status.Text = liveStatus;
            }
            finally { refreshingStatus = false; }
        }
        void Connect(string folder)
        {
            try
            {
                folder = Path.GetFullPath(folder);
                if (!Directory.Exists(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal)) throw new IOException("Choose an existing local screenshots folder.");
                settings.ShareXWatchFolder = folder; settings.ShareXWatchSinceUtc = DateTimeOffset.UtcNow;
                settings.ShareXEnabled = true; changed();
                SetNotice(save() ? "Folder connected · take a new screenshot. Existing older files are not imported." : "Connection not saved · retry Save now before capturing");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { SetNotice("Could not connect folder · " + ex.Message); }
            Update();
        }
        choose.Click += (_, _) => {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the ShareX screenshots root · monthly folders are included", Multiselect = false };
            if (settings.ShareXWatchFolder.Length > 0 && Directory.Exists(settings.ShareXWatchFolder)) picker.InitialDirectory = settings.ShareXWatchFolder;
            else if (detected is not null) picker.InitialDirectory = detected;
            if (picker.ShowDialog(Window.GetWindow(this)) == true) Connect(picker.FolderName);
        };
        detect.Click += (_, _) => { if (detected is not null) Connect(detected); };
        disconnect.Click += (_, _) => {
            settings.ShareXWatchFolder = ""; settings.ShareXWatchSinceUtc = null; changed();
            SetNotice(save() ? "Folder disconnected · direct ShareX Actions still work when receiving is enabled" : "Disconnect remains open · save failed"); Update();
        };
        guide.Children.Add(new TextBlock { Text = "Only images saved after connection are accepted. Original files stay in place. Captures saved while ClipDrop is closed are picked up at its next start. This watches files, so no uploader or clipboard setup is needed.", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 3, 0, 8) });
        var advanced = new StackPanel();
        Children.Add(new Expander { Header = "Direct action · advanced", Content = advanced, Margin = new Thickness(0, 4, 0, 6) });
        advanced.Children.Add(new TextBlock { Text = "An alternative that can start ClipDrop in the background. In ShareX → Task settings → Actions → Add:", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) });
        void Field(string label, string value)
        {
            advanced.Children.Add(new TextBlock { Text = label, FontSize = 11, Margin = new Thickness(0, 5, 0, 2) });
            var row = new DockPanel();
            var copy = new Button { Content = "Copy", ToolTip = "Copy " + label, MinWidth = 48 };
            System.Windows.Automation.AutomationProperties.SetName(copy, "Copy ShareX " + label);
            DockPanel.SetDock(copy, Dock.Right); row.Children.Add(copy);
            var text = new TextBox { Text = value, IsReadOnly = true, VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(text, "ShareX " + label); row.Children.Add(text); advanced.Children.Add(row);
            copy.Click += (_, _) => {
                try { (copyPreferenceText ?? Clipboard.SetText)(value); copy.Content = "Copied"; }
                catch (System.Runtime.InteropServices.ExternalException) { copy.Content = "Retry"; text.Focus(); text.SelectAll(); }
            };
        }
        Field("Application path", path); Field("Arguments", ShareXIntake.Arguments);
        advanced.Children.Add(new TextBlock { Text = "Hidden window: ON · Output extension: empty · Delete input: OFF. Extensions: png,jpg,jpeg,webp,bmp,gif,avif,heif. Enable the action checkbox. In After capture tasks enable Save image to file AND Perform actions. For a custom hotkey, also check its own task overrides. Put ClipDrop after any image processors. The folder bridge and direct Action share one capture identity.", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 8, 0, 6) });
        var test = new Button { Content = "Test with a saved screenshot…", HorizontalAlignment = HorizontalAlignment.Left }; Children.Add(test);
        test.Click += async (_, _) => {
            if (!settings.ShareXEnabled) { SetNotice("Enable Receive ShareX screenshots first"); Update(); return; }
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Test the ClipDrop receiver with one saved screenshot", Filter = "Screenshot image|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.avif;*.heif", CheckFileExists = true };
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            if (!save()) { SetNotice("Settings could not be saved · retry Save now"); Update(); return; }
            test.IsEnabled = false;
            try
            {
                var code = await Task.Run(() => ShareXIntake.Receive(new[] { "--import-sharex", picker.FileName }, root, () => { }));
                SetNotice(code == 0 ? "Test screenshot queued · check the dock or ShareX History" : await Task.Run(() => ShareXIntake.Status(root)));
            }
            finally { test.IsEnabled = true; Update(); }
        };
        _refresh.Tick += (_, _) => Update();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { Update(); _refresh.Start(); }
            else _refresh.Stop();
        };
        Loaded += async (_, _) => {
            if (IsVisible) { Update(); _refresh.Start(); }
            detected = await Task.Run(DetectFolder);
            if (IsLoaded) { detect.ToolTip = detected ?? "No standard ShareX screenshots folder found · use Connect screenshots folder"; Update(); }
        };
        Unloaded += (_, _) => _refresh.Stop();
    }
    private static string? DetectFolder()
    {
        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ShareX");
        try
        {
            var config = Path.Combine(home, "ApplicationConfig.json");
            if (File.Exists(config) && new FileInfo(config).Length < 4 * 1024 * 1024)
            {
                using var document = JsonDocument.Parse(File.ReadAllBytes(config));
                if (document.RootElement.TryGetProperty("UseCustomScreenshotsPath", out var enabled) && enabled.ValueKind == JsonValueKind.True &&
                    document.RootElement.TryGetProperty("CustomScreenshotsPath", out var path) && path.ValueKind == JsonValueKind.String)
                {
                    var folder = Environment.ExpandEnvironmentVariables(path.GetString()!);
                    if (Path.IsPathFullyQualified(folder) && Directory.Exists(folder) && !folder.StartsWith(@"\\", StringComparison.Ordinal)) return folder;
                }
            }
            var standard = Path.Combine(home, "Screenshots"); return Directory.Exists(standard) ? standard : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return null; }
    }
    public void Dispose() => _refresh.Stop();
}
