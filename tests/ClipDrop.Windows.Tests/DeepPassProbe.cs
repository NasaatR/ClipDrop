using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class DeepPassProbe
{
    public static void Run(string root, Action<bool, string> check)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "cd2")).FullName;
        Images(folder, check);
        Transfers(folder, check);
        ClipboardReads(folder, check);
        Library(folder, check);
    }

    private static void Images(string root, Action<bool, string> check)
    {
        var path = Path.Combine(root, "кадр.bmp");
        var pixels = new byte[1024 * 1536 * 4];
        var bmp = new BmpBitmapEncoder();
        bmp.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1024, 1536, 96, 96, PixelFormats.Bgr32, null, pixels, 4096)));
        using (var output = File.Create(path)) bmp.Save(output);
        var thumb = ImageFiles.LoadFile(path, 160);
        check(thumb.IsFrozen && thumb.PixelHeight == 160 && thumb.PixelWidth is > 100 and < 110,
            "CD2 file-backed portrait thumbnail bounds the long side and freezes the result");
        var icon = Task.Run(() => IconAssets.PrepareFile(@"\\?\" + path)).GetAwaiter().GetResult();
        check(icon.IsFrozen && icon.PixelHeight == 512, "CD2 icon input accepts a local shell path and returns a bounded frozen image from a worker");
        var deep = root;
        while (deep.Length + 181 < 4300) deep = Path.Combine(deep, new string('я', 180));
        Directory.CreateDirectory(deep);
        var longPath = Path.Combine(deep, new string('д', 4309 - deep.Length - 5) + ".bmp");
        foreach (var local in new[] { longPath, Path.Combine(root, "значок\u0085синий.bmp") })
        {
            File.Copy(path, local);
            var prepared = Task.Run(() => IconAssets.PrepareFile(@"\\?\" + local)).GetAwaiter().GetResult();
            using var exclusive = File.Open(local, FileMode.Open, FileAccess.Read, FileShare.None);
            check(!BrowserDownloads.IsLocalWindowsPath(local) && prepared.IsFrozen && prepared.PixelHeight == 512 &&
                exclusive.Length == new FileInfo(path).Length,
                "Local icon imports accept and release valid extended paths outside the Chrome policy (" +
                (local == longPath ? local.Length + " characters" : "U+0085") + ")");
        }
        foreach (var invalid in new[] { @"\\?\GLOBALROOT\Device\test.bmp", @"\\?\UNC\server\folder\file.bmp",
            @"\\?\C:\a\..\b.bmp", @"\\?\C:\a:stream", @"\\?\C:\a\NUL.bmp", @"\\?\C:\a.\b.bmp",
            @"\\?\C:\a/b.bmp", @"\\?\C:\a\" + "\u0001.bmp", @"\\?\C:\a\" + "\ud800.bmp" })
        {
            var unsafeFile = false;
            try { IconAssets.PrepareFile(invalid); }
            catch (InvalidDataException) { unsafeFile = true; }
            check(unsafeFile, "CD2 icon input rejects device paths and ambiguous extended names");
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        var full = ImageFiles.LoadFile(path);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        using (var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            check(allocated < pixels.Length / 2 && full.PixelHeight == 1536 && full.IsFrozen,
                "CD2 full decode avoids file-sized managed staging arrays and releases the file for exclusive access");
        var source = new byte[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120 };
        var image = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr24, null, source, 6);
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
        var detached = ImageFiles.Detach(converted);
        var restored = new byte[source.Length];
        new FormatConvertedBitmap(detached, PixelFormats.Bgr24, null, 0).CopyPixels(restored, 6, 0);
        check(detached.IsFrozen && detached is not FormatConvertedBitmap && restored.SequenceEqual(source),
            "CD2 shell conversions are detached from their source with the original colors intact");
        var webp = Path.Combine(root, "деталь.webp");
        File.WriteAllBytes(webp, Convert.FromBase64String("UklGRjYAAABXRUJQVlA4TCkAAAAvAkAAEBcwMgKBJLb9EYYRCCTRDTa5gKDouuUC3jsoBBAARRRNRP9jAAA="));
        var decoded = ImageFiles.LoadFile(webp, 2);
        using (var exclusive = File.Open(webp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            check(decoded.IsFrozen && decoded.PixelWidth <= 2, "CD2 WebP uses the same bounded file lifetime as WIC");
        var large = Path.Combine(root, "oversize.bmp");
        using (var file = File.Create(large)) file.SetLength(ImageFiles.MaximumBytes + 1L);
        var rejected = false;
        try { ImageFiles.LoadFile(large, 160); } catch (InvalidDataException) { rejected = true; }
        check(rejected, "CD2 streaming decode enforces the encoded size limit before decoding");
    }

    private static void Transfers(string root, Action<bool, string> check)
    {
        var store = new StateStore(Path.Combine(root, "batch"));
        var state = store.Load();
        using var session = new ShelfSession(store, state);
        var folder = Directory.CreateDirectory(Path.Combine(root, new string('я', 116), new string('ф', 117))).FullName;
        var path = Path.Combine(folder, "И\u0306 — кадр 🎨.txt");
        var second = Path.Combine(folder, "Й — кадр 🎨.txt");
        File.WriteAllText(path, "first");
        File.WriteAllText(second, "second");
        var rejectedDirectory = false;
        try { ShelfItem.FromPath(folder, allowDirectory: false); } catch (FileNotFoundException) { rejectedDirectory = true; }
        check(rejectedDirectory && ShelfItem.FromPath(folder).Kind == ItemKind.Folder &&
            ShelfItem.FromPath(path, allowDirectory: false).FilePath == path,
            "CD2 Downloads validates one file at a time without accepting a substituted directory");
        var drop = new DataObject();
        drop.SetData(DataFormats.FileDrop, new[] { @"\\?\" + path, second }, false);
        var files = session.Transfer.Import(drop);
        check(path.Length > 260 && files.Select(x => x.FilePath).SequenceEqual([path, second]),
            "CD2 shell drops preserve distinct decomposed and precomposed Cyrillic paths beyond MAX_PATH");
        foreach (var invalid in new[] { @"\\?\UNC\server\path\f", @"\\?\C:\a\..\b", @"\\?\C:\a:stream", @"\\?\GLOBALROOT\Device\test" })
        {
            drop.SetData(DataFormats.FileDrop, new[] { invalid }, false);
            var refused = false;
            try { session.Transfer.Import(drop); } catch (InvalidDataException) { refused = true; }
            check(refused, "CD2 ambiguous or device-prefixed shell paths stay blocked");
        }
        var duplicate = new ShelfItem { Kind = ItemKind.File, FilePath = path.ToUpperInvariant(), PrivacyRestricted = true };
        var batch = new[] { files[0], duplicate, files[1] }.Concat(Enumerable.Repeat(duplicate, 12)).ToArray();
        check(session.Add(batch, false) == 2 && files[0].PrivacyRestricted &&
            session.Accepted(batch, out var complete).SequenceEqual(files) && complete,
            "CD2 indexed batches preserve first occurrence, privacy, case folding and input order");
        var dragData = session.Transfer.BuildDrag(files);
        check(dragData.GetFileDropList().Cast<string>().SequenceEqual([path, second]) &&
            dragData.GetData("Preferred DropEffect", false) is Stream effect && BitConverter.ToInt32(ImageFiles.ReadStream(effect)) == 1,
            "CD2 drag offers the complete validated file list in copy mode");
        var image = ShelfItem.FromPath(Path.Combine(root, "кадр.bmp"));
        image.OwnedAsset = true;
        var asDrag = session.Transfer.BuildDrag([image]);
        check(asDrag.GetFileDropList().Count == 1 && asDrag.ContainsImage() && !session.Transfer.Build([image]).ContainsFileDropList(),
            "CD2 single owned image retains original path on drag and image-only clipboard copy");
        var protectedItem = files[1];
        protectedItem.KeepAfterUse = true;
        using (var drag = session.BeginDrag(files))
        {
            var reentered = false;
            void LateCopy(string _) { if (reentered) return; reentered = true; session.CompleteDrag(drag, DragDropEffects.Copy); }
            session.Notification += LateCopy;
            session.CompleteDrag(drag, DragDropEffects.None);
            session.Notification -= LateCopy;
            check(reentered && state.Trash.Count == 0 && session.OwnDrag(drag.Data) is null,
                "CD2 reentrant late Copy after cancellation cannot archive a drag");
        }
        using (var drag = session.BeginDrag(files))
        {
            drag.InternalHandled = true;
            session.CompleteDrag(drag, DragDropEffects.Copy);
            check(state.Trash.Count == 0, "CD2 internal copy keeps both original clips");
        }
        using (var drag = session.BeginDrag(files))
        {
            var status = session.Status;
            session.PasteAsync(files).GetAwaiter().GetResult();
            check(session.Status == status && !session.IsPasting, "CD2 a nested paste cannot overwrite the clipboard during OLE");
            session.CompleteDrag(drag, DragDropEffects.Copy);
        }
        var saved = new StateStore(store.Root).Load();
        check(saved.Trash.Single().Item.Id == files[0].Id && saved.Items.Single().Id == protectedItem.Id &&
            File.ReadAllText(path) == "first" && File.ReadAllText(second) == "second",
            "CD2 accepted Copy archives once, respects KeepAfterUse and leaves originals intact");
        check(session.Add(batch, pin: false, historyOnly: true) == 0 && state.Trash.Count == 1 && state.Items.Count == 1,
            "CD2 indexed history lookup finds both live and trashed batch entries without resurrection");
        var link = ShelfItem.FromText("https://example.org/a.png");
        link.SourceUrl = link.Content;
        files[1].SourceUrl = link.SourceUrl;
        check(session.Accepted(Enumerable.Repeat(link, 10).Append(files[1]).ToArray(), out complete).Single() == files[1] && complete,
            "CD2 matching still recognizes a fetched link across kinds by source URL");
    }

    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();

    private static void ClipboardReads(string root, Action<bool, string> check)
    {
        var assets = new AssetStore(Path.Combine(root, "clipboard"));
        var transfer = new TransferService(assets);
        var data = new DelayedData();
        check(transfer.Import(data).Single().Content == "Строка" && data.Reads == 1,
            "CD2 delayed Unicode text is requested just once from the original STA provider");
        data.Busy = true;
        var retry = false;
        try { transfer.Import(data); } catch (COMException ex) when (ex.HResult == NativeClipboard.CannotOpen) { retry = true; }
        check(retry && data.Reads == 1, "CD2 a busy PNG propagates for retry instead of consuming the text fallback");
        using var native = new NativeClipboard(assets);
        var textBytes = System.Text.Encoding.Unicode.GetBytes("CD2\0");
        var snapshot = new ClipboardSnapshot();
        snapshot.Formats.Add(new ClipboardFormatBlob { StandardId = 13, Length = textBytes.Length, Hash = assets.WriteBlob(textBytes) });
        using var ready = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var locker = Task.Run(() => {
            // A listener from the preceding test may still be reading. Keep
            // trying until the STA's setup deadline or explicit cancellation.
            while (!OpenClipboard(IntPtr.Zero))
                if (release.Wait(15)) return;
            try { ready.Set(); release.Wait(3000); }
            finally { CloseClipboard(); }
        });
        static bool Busy(Action operation)
        {
            try { operation(); return false; }
            catch (ExternalException ex) when (ex.HResult == NativeClipboard.CannotOpen) { return true; }
        }
        try
        {
            if (!UiProbe.Until(() => ready.IsSet, 2000)) throw new TimeoutException("Cannot acquire clipboard for contention test");
            check(Busy(() => native.HasPrivacyRestriction()), "CD2 a busy clipboard never masquerades as an unrestricted file drop");
            check(Busy(() => native.ExcludedFromHistory(0)) && Busy(() => native.Capture(automatic: true)) &&
                Busy(() => native.Restore(snapshot)), "CD2 history, capture and replay all report CLIPBRD_E_CANT_OPEN under real contention");
        }
        finally { release.Set(); locker.GetAwaiter().GetResult(); }
        native.Restore(snapshot);
        check(UiProbe.ClipboardMatches(() => Clipboard.GetText() == "CD2"), "CD2 replay recovers once the clipboard is released");
        var thread = Environment.CurrentManagedThreadId;
        var attempts = 0;
        void Contended(string text)
        {
            if (Environment.CurrentManagedThreadId != thread || text != "snapshot") throw new InvalidOperationException();
            if (++attempts == 1) throw new COMException("busy", NativeClipboard.CannotOpen);
        }
        var copy = NativeClipboard.CopyTextIfCurrent(NativeClipboard.GetClipboardSequenceNumber(), () => true, Contended, "snapshot");
        check(UiProbe.Until(() => copy.IsCompleted) && copy.GetAwaiter().GetResult() && attempts == 2,
            "CD2 a contended settings copy retries on the original STA");
        attempts = 0;
        copy = NativeClipboard.CopyTextIfCurrent(NativeClipboard.GetClipboardSequenceNumber(), () => true, Contended, "snapshot");
        Clipboard.SetText("newer value");
        check(UiProbe.Until(() => copy.IsCompleted) && !copy.GetAwaiter().GetResult() && attempts == 1 && Clipboard.GetText() == "newer value",
            "CD2 retrying an export cannot overwrite newer clipboard contents");
        attempts = 0;
        var active = true;
        copy = NativeClipboard.CopyTextIfCurrent(NativeClipboard.GetClipboardSequenceNumber(), () => active, Contended, "snapshot");
        active = false;
        check(UiProbe.Until(() => copy.IsCompleted) && !copy.GetAwaiter().GetResult() && attempts == 1,
            "CD2 a closed settings view cancels its pending clipboard retry");
    }

    private sealed class DelayedData : IDataObject
    {
        private readonly int _owner = Environment.CurrentManagedThreadId;
        public int Reads;
        public bool Busy;
        public object? GetData(string format)
        {
            if (Environment.CurrentManagedThreadId != _owner || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("Foreign data touched off its STA");
            if (Busy && format == "PNG") throw new COMException("busy", NativeClipboard.CannotOpen);
            return format == DataFormats.UnicodeText && ++Reads == 1 ? "Строка" : null;
        }
        public object? GetData(Type type) => null;
        public object? GetData(string format, bool autoConvert) => GetData(format);
        public bool GetDataPresent(string format) => format == DataFormats.UnicodeText || Busy && format == "PNG";
        public bool GetDataPresent(Type type) => false;
        public bool GetDataPresent(string format, bool autoConvert) => GetDataPresent(format);
        public string[] GetFormats() => [DataFormats.UnicodeText];
        public string[] GetFormats(bool autoConvert) => GetFormats();
        public void SetData(object value) => throw new NotSupportedException();
        public void SetData(string format, object value) => throw new NotSupportedException();
        public void SetData(Type type, object value) => throw new NotSupportedException();
        public void SetData(string format, object value, bool autoConvert) => throw new NotSupportedException();
    }

    private static void Library(string root, Action<bool, string> check)
    {
        var store = new StateStore(Path.Combine(root, "library"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        state.Items.AddRange(Enumerable.Range(0, 1000).Select(i => ShelfItem.FromText("Запись " + i)));
        using var session = new ShelfSession(store, state);
        var window = new MainWindow(session);
        var detached = new ShelfItem { Id = state.Items[0].Id };
        var unknown = ShelfItem.FromText("outside");
        session.ToggleKeep(state.Items);
        check(state.Items.All(item => item.KeepAfterUse), "CD2 bulk Keep protects every selected Library item");
        session.ToggleKeep([detached, detached, unknown]);
        check(!state.Items[0].KeepAfterUse && state.Items.Skip(1).All(item => item.KeepAfterUse) &&
            !detached.KeepAfterUse && !unknown.KeepAfterUse, "CD2 Keep matches live IDs once and ignores stale selections");
        var latest = ShelfItem.FromText("Новая запись");
        session.Add([latest], false);
        check(window.ItemList.Items.Count == 0, "CD2 hidden startup and captures defer all Library rows");
        try
        {
            window.ShowShelf();
            UiProbe.Pump();
            check(window.ItemList.Items.Count == 1001 && ((ItemRow)window.ItemList.Items[0]).Item == latest,
                "CD2 first Library reveal includes edits made while hidden");
            KeyEventArgs KeyPress(Key key, string? mark = null, params object[] args)
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
                    { RoutedEvent = UIElement.PreviewKeyDownEvent };
                if (mark != null) typeof(KeyEventArgs).GetMethod(mark, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(e, args);
                return e;
            }
            check(Shortcuts.Read(KeyPress(Key.C, "MarkImeProcessed")) == Key.None &&
                Shortcuts.Read(KeyPress(Key.V, "MarkDeadCharProcessed")) == Key.None &&
                Shortcuts.Read(KeyPress(Key.D2, "MarkSystem")) == Key.D2 &&
                new[] { Key.C, Key.V, Key.X, Key.A, Key.Z, Key.K, Key.S }.All(key => Shortcuts.Read(KeyPress(key)) == key),
                "CD2 IME and dead keys remain with the editor while physical letter and Alt keys stay usable");
            window.EditItem(latest);
            window.NameEditor.Text = "Новое имя";
            window.NameEditor.RaiseEvent(KeyPress(Key.Enter, "MarkImeProcessed"));
            check(window.EditPanel.IsVisible && latest.Title != "Новое имя", "CD2 IME confirmation cannot commit a rename");
            window.NameEditor.RaiseEvent(KeyPress(Key.Enter));
            check(latest.Title == "Новое имя" && window.ItemList.IsKeyboardFocusWithin, "CD2 rename returns focus to the selected clip");
            window.SearchBox.Text = "новое";
            window.FlushSearch();
            window.ItemList.RaiseEvent(KeyPress(Key.F2));
            window.NameEditor.Text = "Другое имя";
            window.NameEditor.RaiseEvent(KeyPress(Key.Enter));
            check(window.ItemList.Items.Count == 0 && window.SearchBox.IsKeyboardFocused,
                "CD2 renaming the last match restores focus to the filter when its row disappears");
            window.SearchBox.RaiseEvent(KeyPress(Key.Escape));
            window.SearchBox.RaiseEvent(KeyPress(Key.Escape, "SetRepeat", true));
            check(window.SearchBox.Text == "" && window.IsVisible, "CD2 holding Escape clears search without also hiding Library");
            using var feed = new DownloadsFeed(store.Root, window.Dispatcher, chrome: false);
            var downloads = new DownloadsWindow(session, feed, () => { }, () => { });
            try
            {
                var repeat = KeyPress(Key.Enter, "SetRepeat", true);
                downloads.RaiseEvent(repeat);
                check(repeat.Handled, "CD2 Downloads consumes repeated Enter before launching another file");
            }
            finally { downloads.DisposeView(); }
        }
        finally { window.Hide(); }
    }
}
