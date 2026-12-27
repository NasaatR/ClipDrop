using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class Program
{
    private static int _passed;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); _passed++; }
    [STAThread]
    public static int Main(string[] args) => args.Contains("--round2-only")
        ? RunWithContext(args)
        : ClientAnimationProbe.RunProgram(() => RunWithContext(args));

    private static int RunWithContext(string[] args)
    {
        // Programmatic routed clicks must capture the same WPF context as real UI input.
        var oldContext = System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(
            new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try { return Run(args); }
        finally { System.Threading.SynchronizationContext.SetSynchronizationContext(oldContext); }
    }
    private static int Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "--paste-target") return PasteProbe.RunTarget(args[1]);
        using var watchdog = new System.Threading.Timer(_ => { Console.Error.WriteLine("Windows UI/clipboard checks stalled for 300 seconds."); Environment.Exit(2); }, null, TimeSpan.FromSeconds(300), System.Threading.Timeout.InfiniteTimeSpan);
        if (!args.Contains("--round2-only")) PasteProbe.PolicyChecks(Check);
        var root = Path.Combine(Path.GetTempPath(), "clipdrop-windows-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "artifacts/qa");
        Directory.CreateDirectory(output);
        try
        {
            var app = new ComponentApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ClipDrop;component/Theme.xaml", UriKind.Relative) });
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ClipDrop;component/Icons.xaml", UriKind.Relative) });
            if (args.Contains("--round2-only"))
            {
                try { Round2Probe.Run(root, output, Check, (element, path) => RenderElement(element, path)); }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} Round 2 UI checks passed."); return 0;
            }
            if (args.Contains("--ui-audit-only"))
            {
                try
                {
                    UiAuditProbe.Run(root, output, Check, (element, path) => RenderElement(element, path));
                    Wave2Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
                    Wave3Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
                    Wave4Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
                    Capture46Probe.Run(root, Check);
                    Settings46Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
                    QuickActionProbe.Run(root, output, Check, (element, path) => RenderElement(element, path));
                    Round2Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
                }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} focused UI audit checks passed."); return 0;
            }
            if (args.Contains("--interaction24-only"))
            {
                try { Interaction24Probe.Run(root, output, Check); }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} focused interaction2.4 checks passed."); return 0;
            }
            if (args.Contains("--settings23-only"))
            {
                try { Settings23Probe.Run(root, output, Check); }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} focused settings/dock checks passed."); return 0;
            }
            if (args.Contains("--restore-only"))
            {
                try { RestoreProbe.Run(root, output, Check); }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} focused restoration checks passed."); return 0;
            }
            if (args.Contains("--colors-only"))
            {
                var colorStore = new StateStore(root); using var colorSession = new ShelfSession(colorStore, colorStore.Load());
                var colorLibrary = new MainWindow(colorSession); colorLibrary.Show();
                try { ColorSettingsProbe.Run(colorLibrary, output, Check); }
                finally { colorLibrary.Hide(); app.Shutdown(); }
                Console.WriteLine($"{_passed} focused color checks passed."); return 0;
            }
            if (args.Contains("--iteration20-only"))
            {
                try { Iteration20Probe.Run(root, output, Check); }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} iteration 2.0 native checks passed."); return 0;
            }
            if (args.Contains("--preferences-only"))
            {
                var focusStore = new StateStore(Path.Combine(root, "focus")); using var focusSession = new ShelfSession(focusStore, focusStore.Load());
                var focusLibrary = new MainWindow(focusSession); var focusDock = new DockWindow(focusSession, focusLibrary.ShowShelf, focusLibrary.OpenSettings); focusDock.ShowDock();
                try { PreferencesIntakeProbe.Run(focusLibrary, focusDock, root, output, Check, (element, path) => RenderElement(element, path)); }
                finally { focusDock.DisposeView(); focusLibrary.Hide(); app.Shutdown(); }
                Console.WriteLine($"{_passed} focused preference/intake checks passed."); return 0;
            }
            if (args.Contains("--deep-pass-only"))
            {
                try { DeepPassProbe.Run(root, Check); }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} focused deep pass checks passed."); return 0;
            }
            if (args.Contains("--audit-fixes-only"))
            {
                try { AuditFixProbe.Run(root, Check); }
                finally { app.Shutdown(); }
                Console.WriteLine($"{_passed} focused audit-fix checks passed."); return 0;
            }
            if (args.Contains("--downloads-only"))
            {
                var focusedStore = new StateStore(root); using var focusedSession = new ShelfSession(focusedStore, focusedStore.Load());
                var focusedLibrary = new MainWindow(focusedSession); focusedLibrary.Show();
                var focusedDock = new DockWindow(focusedSession, focusedLibrary.ShowShelf, focusedLibrary.OpenSettings); focusedDock.ShowDock();
                try { DownloadsProbe.Run(focusedLibrary, focusedDock, root, output, Check); DownloadsProbe.Chrome(focusedLibrary, focusedDock, root, output, Check); BackupProbe.Run(focusedLibrary, focusedDock, root, output, Check); }
                finally { focusedDock.DisposeView(); focusedLibrary.Hide(); app.Shutdown(); }
                Console.WriteLine($"{_passed} focused Downloads/backup checks passed. UI captures: {output}"); return 0;
            }
            FileNameProbe.Run(output, Check);
            Iteration20Probe.Run(root, output, Check);
            RestoreProbe.Run(root, output, Check);
            Settings23Probe.Run(root, output, Check);
            UiAuditProbe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            Wave2Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            Wave3Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            Wave4Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            Capture46Probe.Run(root, Check);
            Settings46Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            QuickActionProbe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            Round2Probe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            Interaction24Probe.Run(root, output, Check);
            StabilityProbe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            DeepPassProbe.Run(root, Check);
            AuditFixProbe.Run(root, Check);
            var assets = new AssetStore(Path.Combine(root, "assets"));
            var transfers = new TransferService(assets);
            var note = ShelfItem.FromText("Hello\r\nПривет — Bonjour 👋");
            var textData = transfers.Build(new[] { note });
            Check(textData.GetText() == note.Content && !textData.GetDataPresent(DataFormats.FileDrop), "A text card stays Unicode text without a generated file");
            var textDrag = transfers.BuildDrag(new[] { note });
            Check(textDrag.GetText() == note.Content && !textDrag.GetDataPresent(DataFormats.FileDrop) && !Directory.Exists(Path.Combine(assets.Root, "exports")), "Dragging text never creates or advertises a TXT file");
            var linkData = transfers.Build(new[] { ShelfItem.FromText("https://example.com") });
            Check(linkData.GetDataPresent("UniformResourceLocatorW") && linkData.GetText() == "https://example.com", "Links expose URL and Unicode representations");
            var pixels = new byte[] { 0, 0, 255, 128, 0, 255, 0, 255 };
            var bitmap = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
            var png = ImageFiles.Encode(bitmap);
            var incoming = new DataObject(); incoming.SetData("PNG", new MemoryStream(png), false); incoming.SetText("https://example.com/image.png");
            var image = transfers.Import(incoming).Single();
            Check(image.Kind == ItemKind.Image && image.OwnedAsset, "Browser PNG wins over its accompanying URL");
            var exportedImage = transfers.Build(new[] { image });
            var pngStream = exportedImage.GetData("PNG", false) as Stream
                ?? throw new Exception("PNG stream missing from image output");
            var returned = ImageFiles.ReadStream(pngStream);
            Check(returned.SequenceEqual(png), "Original PNG bytes survive import and export unchanged");
            var decoded = new PngBitmapDecoder(new MemoryStream(returned), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var converted = new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0); var actual = new byte[8]; converted.CopyPixels(actual, 8, 0);
            Check(actual[3] == 128 && actual[7] == 255, "PNG alpha survives the transfer pipeline");
            var source = Path.Combine(root, "source.txt"); File.WriteAllText(source, "kept");
            var file = ShelfItem.FromPath(source);
            var mixed = transfers.Build(new[] { file, image, note });
            Check(mixed.GetFileDropList().Count == 2 && mixed.GetText() == note.Content, "Mixed selection offers original files and text without manufacturing a TXT file");
            Check(File.ReadAllText(source) == "kept", "Transfer preparation preserves original files");
            try { transfers.Build(new[] { new ShelfItem { Kind = ItemKind.File, FilePath = Path.Combine(root, "missing") } }); throw new Exception("Missing path was accepted"); }
            catch (FileNotFoundException) { Check(true, "Missing originals fail explicitly before drag begins"); }
            // A real OLE clipboard roundtrip on the Windows runner; no external app automation is implied.
            Clipboard.SetDataObject(textData, true);
            Check(UiProbe.ClipboardMatches(() => Clipboard.GetText() == note.Content && !Clipboard.ContainsFileDropList()), "System clipboard roundtrip preserves plain text without file formats");
            Check(transfers.Import(Clipboard.GetDataObject() ?? throw new Exception("Clipboard unavailable")).Single().Content == note.Content,
                "Copying and pasting a ClipDrop text card keeps it a text card");
            Clipboard.Clear();
            var store = new StateStore(root); var state = store.Load(); state.Settings.CollapseWhenIdle = false;
            state.Items.AddRange(new[] { note, image, file, ShelfItem.FromText("A long Cyrillic reference: Проверка очень длинного названия изображения для рабочего проекта") });
            state.Items[0].IsPinned = true;
            Console.WriteLine("CHECKPOINT Library creation");
            var window = new MainWindow(store, state, false);
            Console.WriteLine("CHECKPOINT Library constructed");
            window.Show(); Console.WriteLine("CHECKPOINT Library shown");
            ClipboardProbe.Run(root, Check); Console.WriteLine("CHECKPOINT native probe returned");
            Render(window, Path.Combine(output, "shelf-dark.png"));
            Console.WriteLine("CHECKPOINT dock creation");
            var dock = new DockWindow(window.Session, window.ShowShelf, window.OpenSettings);
            dock.ShowDock();
            Render(dock, Path.Combine(output, "dock-dark.png"));
            Check(dock.ActualHeight < 90, "The floating dock stays compact with real pins");
            PasteProbe.Run(dock, root, note.Content, Check);
            UiProbe.Placement(window, dock, Check);
            UiProbe.Library(window, Check);
            UiProbe.ContextActions(window, dock, output, Check, (element, path) => RenderElement(element, path));
            var clipboardNote = ShelfItem.FromText("Shared session checkpoint");
            window.Session.Add(new[] { clipboardNote });
            Check(state.Items.Any(i => i.Id == clipboardNote.Id && i.IsPinned), "Dock and Library share one collection and pin new saves");
            window.Session.Remove(new System.Collections.Generic.List<ShelfItem> { clipboardNote });
            window.Session.UndoRemove();
            Check(state.Items.Any(i => i.Id == clipboardNote.Id), "Library removal remains undoable through the shared session");
            window.Width = 320; window.Height = 360;
            Render(window, Path.Combine(output, "shelf-narrow.png"));
            state.Settings.Theme = "Light"; window.Session.Change();
            Render(dock, Path.Combine(output, "dock-light.png"));
            Render(window, Path.Combine(output, "shelf-light.png"));
            Console.WriteLine("CHECKPOINT Settings creation");
            var settings = new SettingsWindow(state.Settings, () => window.Session.Change(), () => true, () => "test report", root) { Owner = window };
            settings.Show(); Render(settings, Path.Combine(output, "settings-open.png"));
            UiProbe.Styles(settings, window, dock, Check);
            Check(settings.Preview is DockStrip && ((SolidColorBrush)settings.Preview.FindResource("DockBackground")).Color.A == 255,
                "Settings renders the actual dock component with current appearance");
            UiProbe.Pump(250);
            Render(dock, Path.Combine(output, "dock-independent.png"));
            Render(window, Path.Combine(output, "library-midnight.png"));
            Render(settings, Path.Combine(output, "settings-styles.png"));
            var stylePicker = UiProbe.Find<ComboBox>(settings, c => AutomationProperties.GetName(c) == "Style preset");
            stylePicker.IsDropDownOpen = true; UiProbe.Pump();
            var popup = (Popup)stylePicker.Template.FindName("PART_Popup", stylePicker);
            RenderElement((FrameworkElement)popup.Child, Path.Combine(output, "settings-preset-menu.png"));
            stylePicker.IsDropDownOpen = false;
            settings.Close();
            ColorSettingsProbe.Run(window, output, Check);
            HistoryProbe.Run(window, dock, root, output, Check);
            PreferencesIntakeProbe.Run(window, dock, root, output, Check, (element, path) => RenderElement(element, path));
            PanelProbe.Run(window, dock, root, output, Check, (element, path) => RenderElement(element, path));
            MultiMonitorProbe.Run(window, dock, root, output, Check);
            InteractionProbe.Run(window, dock, root, output, Check);
            SmoothProbe.Run(window, dock, root, output, Check);
            DownloadUiProbe.Run(window, dock, root, output, Check);
            DownloadsAnchorProbe.Run(window, dock, root, output, Check);
            HoverProbe.Run(window, dock, root, output, Check);
            UsageProbe.Run(window, dock, root, output, Check, (element, path) => RenderElement(element, path));
            PresenceProbe.Run(window, dock, root, output, Check, (element, path) => RenderElement(element, path));
            PanelsProbe.Run(root, output, Check, (element, path) => RenderElement(element, path));
            CollectProbe.Run(window, dock, root, output, Check, (element, path) => RenderElement(element, path));
            CompactProbe.Run(window, dock, root, output, Check);
            IndependentProbe.Run(window, dock, root, output, Check);
            DownloadsProbe.Run(window, dock, root, output, Check);
            DownloadsProbe.Chrome(window, dock, root, output, Check);
            BackupProbe.Run(window, dock, root, output, Check);
            ImageStackProbe.Run(window, dock, root, output, Check, (element, path) => RenderElement(element, path));
            MediaProbe.Run(window, dock, root, output, Check, (element, path) => RenderElement(element, path));
            Render(dock, Path.Combine(output, "dock-video.png"));
            Render(window, Path.Combine(output, "library-video.png"));
            Check(window.ActualWidth >= 320 && window.ActualHeight >= 300, "Real WPF surface renders at its minimum supported size");
            dock.Hide();
            window.Session.TrySave(); window.Session.Dispose();
            app.Shutdown();
            Console.WriteLine($"{_passed} Windows checks passed. UI captures: {output}");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    // Component checks own their windows and data. Test the real startup separately
    // with the published executable; Application otherwise queues it implicitly.
    private sealed class ComponentApp : App
    { protected override void OnStartup(StartupEventArgs e) { } }

    private static void Render(Window window, string path)
    {
        UiProbe.Pump(100);
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        RenderElement(content, path, window.Background);
    }
    private static void RenderElement(FrameworkElement content, string path, Brush? background = null)
    {
        if (background is null && content.Parent is Window host)
        {
            host.UpdateLayout();
            background = host.Background;
        }
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var surface = new DrawingVisual();
        using (var drawing = surface.RenderOpen())
        {
            var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
            drawing.DrawRectangle(background, null, bounds);
            drawing.DrawRectangle(new VisualBrush(content), null, bounds);
        }
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
