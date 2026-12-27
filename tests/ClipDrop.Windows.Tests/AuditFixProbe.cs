using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipDrop.Core;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using ClipDrop.Windows.Views;

internal static class AuditFixProbe
{
    private sealed class FakePastePlatform : IPastePlatform
    {
        public IntPtr Foreground { get; set; } = new(1);
        public int Sends;
        public bool Valid(PasteTarget _) => true;
        public bool OwnWindow(IntPtr _) => false;
        public bool KeysHeld => false;
        public void Focus(PasteTarget _) { }
        public uint SendPaste(PasteTarget _) { Sends++; return 4; }
        public void ReleaseInjectedKeys(uint _) { }
    }

    private static T AwaitTask<T>(Task<T> task, int ms = 10000)
    {
        if (!UiProbe.Until(() => task.IsCompleted, ms)) throw new TimeoutException("Audit probe task timed out.");
        return task.GetAwaiter().GetResult();
    }

    private static void AwaitTask(Task task, int ms = 10000)
    {
        if (!UiProbe.Until(() => task.IsCompleted, ms)) throw new TimeoutException("Audit probe task timed out.");
        task.GetAwaiter().GetResult();
    }

    public static void Run(string root, Action<bool, string> check)
    {
        var probeRoot = Path.Combine(root, "audit-fix-probe");
        Directory.CreateDirectory(probeRoot);

        VerifyCd01DownloadsDuplicateId(probeRoot, check);
        VerifyCd02SafeOpen(probeRoot, check);
        VerifyCd03LnkNtlmProtection(probeRoot, check);
        VerifyCd04RevealInExplorer(probeRoot, check);
        VerifyCd05ClosedPanelSaveDock(probeRoot, check);
        VerifyCd06KeyboardScanCodes(check);
        VerifyCd07ThumbnailMemoryDetachment(probeRoot, check);
        VerifyCd08ClipboardImageDedupAndNoOrphans(probeRoot, check);
        VerifyCd09MixedClipboardSelection(probeRoot, check);
        VerifyCd10TransferClipboardFormatFilter(probeRoot, check);
        VerifyCd11ShareXCapacityRace(probeRoot, check);
        VerifyCd12DragLeaveEscReset(probeRoot, check);
        VerifyCd13MainWindowGeometryAndBackupUndo(probeRoot, check);
        VerifyCd14FullscreenClassifier(check);
        VerifyRound3AstraFixes(probeRoot, check);
    }

    private static void VerifyCd01DownloadsDuplicateId(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd01");
        var dlFolder = Path.Combine(dir, "downloads");
        Directory.CreateDirectory(dlFolder);
        var file = Path.Combine(dlFolder, "sample.txt");
        File.WriteAllText(file, "download content");

        var store = new StateStore(Path.Combine(dir, "state"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        state.Settings.DownloadsFolder = dlFolder;
        using var session = new ShelfSession(store, state);
        using var feed = new DownloadsFeed(dlFolder, Application.Current.Dispatcher);
        var stack = new DownloadsWindow(session, feed, () => { }, () => { }) { Left = 40, Top = 40 };
        try
        {
            stack.ShowStack();
            check(UiProbe.Until(() => stack.DownloadList.Items.Count == 1, 6000), "CD-01: Downloads fixture loads sample file");
            var row = (DownloadsWindow.Row)stack.DownloadList.Items[0];
            var saveMethod = typeof(DownloadsWindow).GetMethod("Save", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Save -> Remove -> Save from the exact same Row instance -> two saves -> reload
            saveMethod.Invoke(stack, new object[] { new[] { row.RowItem.Item } });
            check(state.Items.Count == 1, "CD-01: First Downloads save adds item to Library");
            var firstId = state.Items[0].Id;
            session.Remove(state.Items.ToList());
            check(state.Items.Count == 0 && state.Trash.Count == 1, "CD-01: Removing item moves it to Trash");
            saveMethod.Invoke(stack, new object[] { new[] { row.RowItem.Item } });
            check(state.Items.Count == 1 && state.Trash.Count == 1 && state.Items[0].Id != firstId,
                "CD-01: Saving the same Downloads row after removal creates a fresh distinct ShelfItem Id");
            session.Change();
            check(session.TrySave(), "CD-01: Second save rotating shelf.json -> shelf.json.bak succeeds");
            session.Change();
            check(session.TrySave(), "CD-01: Third save completes cleanly");
            var reloaded = new StateStore(store.Root).Load();
            check(reloaded.Items.Count == 1 && reloaded.Trash.Count == 1 && reloaded.Items[0].Id != reloaded.Trash[0].Item.Id,
                "CD-01: StateStore.Load succeeds after Downloads Save->Remove->Save->two saves");

            // Also test ShelfSession.Add directly receiving a Trash-aliased ShelfItem reference
            var aliased = state.Trash[0].Item;
            var trashOriginalId = aliased.Id;
            session.Remove(state.Items.ToList()); // now Items empty, Trash has 2 items
            session.Add(new[] { aliased }, pin: false);
            check(state.Items.Count == 1 && aliased.Id == trashOriginalId && state.Items[0].Id != trashOriginalId &&
                  !ReferenceEquals(state.Items[0], aliased) && session.TrySave(),
                "CD-01: ShelfSession.Add clones colliding Trash-aliased references without mutating Trash");
            _ = new StateStore(store.Root).Load();
            check(true, "CD-01: Reload after aliased ShelfSession.Add succeeds");
        }
        finally { stack.DisposeView(); }
    }

    private static void VerifyCd02SafeOpen(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd02");
        Directory.CreateDirectory(dir);
        var launches = new List<ProcessStartInfo>();
        var prompted = new List<string>();

        // 1. Crafted File item with null FilePath & command Content MUST NOT execute
        var crafted = new ShelfItem { Kind = ItemKind.File, FilePath = null, Content = "calc.exe" };
        var blockedNullPath = false;
        try { FileNavigation.OpenSafe(crafted, null, confirmExecutable: _ => true, launch: launches.Add); }
        catch (InvalidOperationException) { blockedNullPath = true; }
        check(blockedNullPath && launches.Count == 0, "CD-02: File item with null FilePath never falls back to Content");

        // 2. UNC path, forward-slash UNC, ADS rejected
        foreach (var bad in new[] { @"\\192.0.2.1\share\evil.txt", "//192.0.2.1/share/evil.txt", Path.Combine(dir, "ok.txt:evil.exe") })
        {
            var blocked = false;
            try { FileNavigation.OpenSafe(new ShelfItem { Kind = ItemKind.File, FilePath = bad }, null, confirmExecutable: _ => true, launch: launches.Add); }
            catch (InvalidOperationException) { blocked = true; }
            check(blocked && launches.Count == 0, $"CD-02: Unsafe path blocked: {bad}");
        }

        // 3. Dangerous URI schemes blocked; https allowed without prompt
        foreach (var badLink in new[] { "javascript:alert(1)", "file:///C:/Windows/notepad.exe", "ms-msdt:/id", "https://example.com\r\ncalc" })
        {
            var opened = FileNavigation.OpenSafe(new ShelfItem { Kind = ItemKind.Link, Content = badLink }, null, confirmExecutable: _ => true, launch: launches.Add);
            check(!opened && launches.Count == 0, $"CD-02: Unsafe link rejected: {badLink.Replace("\r", "").Replace("\n", " ")}");
        }
        check(FileNavigation.OpenSafe(new ShelfItem { Kind = ItemKind.Link, Content = "https://example.com/ok" }, null,
            confirmExecutable: p => { prompted.Add(p); return false; }, launch: launches.Add) &&
            launches.Count == 1 && launches[0].FileName == "https://example.com/ok" && prompted.Count == 0,
            "CD-02: Valid https link opens without executable prompt");

        // 4. Executable / script / shortcut files require confirmation (including .py, .pyw, .application, and trailing \.)
        launches.Clear(); prompted.Clear();
        var dangerousExts = new[] { ".bat", ".lnk", ".exe", ".ps1", ".cmd", ".vbs", ".hta", ".msi", ".scr", ".url", ".py", ".pyw", ".application" };
        foreach (var ext in dangerousExts)
        {
            var script = Path.Combine(dir, "test" + ext);
            File.WriteAllText(script, "echo test");
            var item = new ShelfItem { Kind = ItemKind.File, FilePath = script };
            var declined = FileNavigation.OpenSafe(item, null, confirmExecutable: p => { prompted.Add(p); return false; }, launch: launches.Add);
            check(!declined && launches.Count == 0, $"CD-02: Declining confirmation blocks opening {ext}");
            var accepted = FileNavigation.OpenSafe(item, null, confirmExecutable: _ => true, launch: launches.Add);
            check(accepted && launches.Count == 1 && launches[0].FileName == script, $"CD-02: Confirming allows opening {ext}");
            launches.Clear();
        }
        check(prompted.Count == dangerousExts.Length, $"CD-02: All {dangerousExts.Length} dangerous executable/script/shortcut types prompted confirmation");

        // Trailing "\." on an executable path must still normalize and prompt confirmation
        var batPath = Path.Combine(dir, "test.bat");
        var trailingDotPrompted = false;
        var trailingDotDeclined = FileNavigation.OpenSafe(new ShelfItem { Kind = ItemKind.File, FilePath = batPath + @"\." }, null,
            confirmExecutable: _ => { trailingDotPrompted = true; return false; }, launch: launches.Add);
        check(trailingDotPrompted && !trailingDotDeclined && launches.Count == 0,
            "CD-02: Trailing \\. path suffix cannot bypass executable confirmation");

        // 5. Benign local text file and folder open without prompt
        prompted.Clear(); launches.Clear();
        var note = Path.Combine(dir, "readme.txt"); File.WriteAllText(note, "hello");
        check(FileNavigation.OpenSafe(ShelfItem.FromPath(note), null, confirmExecutable: p => { prompted.Add(p); return false; }, launch: launches.Add) &&
            FileNavigation.OpenSafe(ShelfItem.FromPath(dir), null, confirmExecutable: p => { prompted.Add(p); return false; }, launch: launches.Add) &&
            prompted.Count == 0 && launches.Count == 2,
            "CD-02: Regular files and folders open cleanly without executable warning");
    }

    private static void VerifyCd03LnkNtlmProtection(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd03");
        Directory.CreateDirectory(dir);
        var lnkPath = Path.Combine(dir, "remote-icon.lnk");
        WriteUncIconLnk(lnkPath, @"\\192.0.2.1\share\evil.ico");

        check(!ShellFileIcons.ShouldUsePerFile(lnkPath, false) &&
              !ShellFileIcons.ShouldUsePerFile(@"\\192.0.2.1\share\app.exe", false) &&
              !ShellFileIcons.ShouldUsePerFile("//192.0.2.1/share/app.exe", false) &&
              !ShellFileIcons.ShouldUsePerFile(Path.Combine(dir, "a.exe:stream"), false),
            "CD-03: ShellFileIcons never uses per-file Shell extraction for .lnk, UNC, or ADS paths");

        var sw = Stopwatch.StartNew();
        var lnkIcon = AwaitTask(ShellFileIcons.Get(lnkPath, false), 4000);
        sw.Stop();
        var typeIcon = AwaitTask(ShellFileIcons.Get("synthetic.lnk", true), 4000);
        check(lnkIcon is { Image.IsFrozen: true } && ReferenceEquals(lnkIcon, typeIcon) && sw.ElapsedMilliseconds < 2500,
            $"CD-03: .lnk with remote UNC IconLocation loads cached extension icon immediately ({sw.ElapsedMilliseconds} ms, zero SMB stall)");

        // Astra #4: Root-to-leaf guard blocks UNC and local junctions/reparse points in ThumbnailCache & ItemRow
        var uncImg = @"\\192.0.2.1\share\photo.png";
        check(!LocalPathGuard.TryCheckSafeLocalEntry(uncImg, true, out _, out _),
            "CD-03: LocalPathGuard blocks UNC paths before any filesystem lookup");
        var uncThumb = AwaitTask(ThumbnailCache.Shared.Get(uncImg), 2000);
        check(uncThumb is null, "CD-03: ThumbnailCache refuses UNC paths immediately without SMB traffic");
        var uncRow = new ItemRow(new ShelfItem { Kind = ItemKind.Image, FilePath = uncImg, Title = "UNC" });
        AwaitTask(uncRow.CheckAvailability(), 2000);
        check(uncRow.Missing, "CD-03: ItemRow.CheckAvailability marks UNC paths unavailable without hitting SMB");

        // Astra R2-3: Local NTFS junction is refused by LocalPathGuard, FileNavigation.TryPrepareOpen, and ContainingFolder
        var realTargetDir = Path.Combine(dir, "real-target");
        Directory.CreateDirectory(realTargetDir);
        var realFile = Path.Combine(realTargetDir, "doc.txt");
        File.WriteAllText(realFile, "target");
        var junctionDir = Path.Combine(dir, "junction-dir");
        using (var mk = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{realTargetDir}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        }))
        {
            mk?.WaitForExit(5000);
        }
        if (Directory.Exists(junctionDir))
        {
            try
            {
                var junctionFile = Path.Combine(junctionDir, "doc.txt");
                check(LocalPathGuard.CheckSafeLocalEntry(junctionFile, allowDirectory: false, out _, out _) == LocalPathStatus.Unsafe,
                    "CD-03: LocalPathGuard flags files behind a local NTFS junction as Unsafe");
                var openBlocked = false;
                try { FileNavigation.TryPrepareOpen(new ShelfItem { Kind = ItemKind.File, FilePath = junctionFile }, out _, out _); }
                catch (InvalidOperationException) { openBlocked = true; }
                var revealBlocked = false;
                try { _ = FileNavigation.ContainingFolder(junctionFile, false); }
                catch (InvalidOperationException) { revealBlocked = true; }
                check(openBlocked && revealBlocked,
                    "CD-03: FileNavigation.TryPrepareOpen and ContainingFolder refuse redirected NTFS junction paths");
            }
            finally { Directory.Delete(junctionDir, false); }
        }
    }

    // Minimal valid MS-SHLLINK binary with HasIconLocation flag (0x40) + IsUnicode (0x80) pointing to UNC path.
    private static void WriteUncIconLnk(string path, string uncIconLocation)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.Unicode, leaveOpen: true);
        bw.Write(0x0000004Cu); // HeaderSize
        bw.Write(new Guid("00021401-0000-0000-C000-000000000046").ToByteArray()); // LinkCLSID
        bw.Write(0x000000C0u); // LinkFlags: HasIconLocation (0x40) | IsUnicode (0x80)
        bw.Write(0u); // FileAttributes
        bw.Write(0L); bw.Write(0L); bw.Write(0L); // Creation/Access/Write times
        bw.Write(0u); // FileSize
        bw.Write(0);  // IconIndex
        bw.Write(1u); // ShowCommand
        bw.Write((ushort)0); // HotKey
        bw.Write((ushort)0); bw.Write(0u); bw.Write(0u); // Reserved
        bw.Write((ushort)uncIconLocation.Length);
        bw.Write(Encoding.Unicode.GetBytes(uncIconLocation));
        bw.Write(0u); // TerminalBlock
        bw.Flush();
        File.WriteAllBytes(path, ms.ToArray());
    }

    private static void VerifyCd04RevealInExplorer(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd04, folder — пример");
        Directory.CreateDirectory(dir);
        var commaFile = Path.Combine(dir, "a,b,c.png");
        File.WriteAllBytes(commaFile, new byte[] { 1, 2, 3 });
        var subDir = Path.Combine(dir, "sub,dir — папка");
        Directory.CreateDirectory(subDir);
        var expectedExplorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        var expFile = FileNavigation.ContainingFolder(commaFile, windowsExplorer: true);
        check(!expFile.UseShellExecute &&
              string.Equals(expFile.FileName, expectedExplorer, StringComparison.OrdinalIgnoreCase) &&
              expFile.Arguments == $"/select,\"{commaFile}\"" && expFile.ArgumentList.Count == 0,
            "CD-04: WindowsExplorer reveal uses absolute explorer.exe and quotes comma-containing file paths");

        var defFile = FileNavigation.ContainingFolder(commaFile, windowsExplorer: false);
        check(defFile.UseShellExecute && defFile.FileName == dir,
            "CD-04: Default reveal mode delegates parent folder to system default file manager");

        // Astra #1: Path ending in "\." must normalize to file first so Default reveal opens parent dir, never the file!
        var dotSuffixReveal = FileNavigation.ContainingFolder(commaFile + @"\.", windowsExplorer: false);
        check(dotSuffixReveal.UseShellExecute && dotSuffixReveal.FileName == dir && Directory.Exists(dotSuffixReveal.FileName),
            "CD-04: Trailing \\. on a file path still opens its parent directory, never executing the file");

        var expDir = FileNavigation.ContainingFolder(subDir + Path.DirectorySeparatorChar, windowsExplorer: true);
        check(!expDir.UseShellExecute &&
              string.Equals(expDir.FileName, expectedExplorer, StringComparison.OrdinalIgnoreCase) &&
              expDir.Arguments == $"/select,\"{subDir}\"",
            "CD-04: WindowsExplorer reveal supports directories and trims trailing slashes before quoting");

        var defDir = FileNavigation.ContainingFolder(subDir, windowsExplorer: false);
        check(defDir.UseShellExecute && defDir.FileName == dir,
            "CD-04: Default reveal mode supports directories by opening their parent folder");

        var badQuote = false;
        try { FileNavigation.ContainingFolder(Path.Combine(dir, "bad\"quote.txt"), true); }
        catch (InvalidDataException) { badQuote = true; }
        var badCtrl = false;
        try { FileNavigation.ContainingFolder(Path.Combine(dir, "bad\nline.txt"), true); }
        catch (InvalidDataException) { badCtrl = true; }
        check(badQuote && badCtrl, "CD-04: Reveal rejects quotes and control characters before building Explorer arguments");
    }

    private static void VerifyCd05ClosedPanelSaveDock(string root, Action<bool, string> check)
    {
        var store = new StateStore(Path.Combine(root, "cd05"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        using var session = new ShelfSession(store, state);
        var clip = ShelfItem.FromText("Panel clip");
        session.Add(new[] { clip });
        var mainId = state.ActivePanelId;
        var extra = PanelSets.Create(state, "TempPanel", new[] { clip.Id });
        PanelSets.Activate(state, mainId);
        session.Change();

        var manager = new PanelsWindow(session);
        try
        {
            manager.SetSource(extra.Id);
            manager.Show();
            UiProbe.Pump();
            var saveDockButton = (Button)manager.FindName("SnapshotButton");
            check(saveDockButton.IsEnabled, "CD-05: Save dock is enabled while source panel is open");

            // Close the source panel while PanelsWindow remains open
            PanelSets.Close(state, new[] { extra.Id });
            session.Change();
            UiProbe.Pump();
            check(!saveDockButton.IsEnabled, "CD-05: Save dock disables automatically when source panel is closed");

            // Programmatically invoke OnSnapshot to verify defense-in-depth never crashes
            var countBefore = state.Panels.Count;
            var onSnapshot = typeof(PanelsWindow).GetMethod("OnSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!;
            onSnapshot.Invoke(manager, new object[] { saveDockButton, new RoutedEventArgs() });
            check(state.Panels.Count == countBefore, "CD-05: Invoking OnSnapshot after closing source panel does not crash or create a panel");
        }
        finally { manager.Close(); }
    }

    private static void VerifyCd06KeyboardScanCodes(Action<bool, string> check)
    {
        var paste = NativePastePlatform.PasteInputs();
        check(paste.Length == 4 &&
              paste[0] == (0x11, 0x1D, 0u) &&
              paste[1] == (0x56, 0x2F, 0u) &&
              paste[2] == (0x56, 0x2F, 2u) &&
              paste[3] == (0x11, 0x1D, 2u),
            "CD-06: SendPaste populates US-QWERTY Set-1 hardware scan codes (LCtrl=0x1D, KeyV=0x2F) alongside wVk");

        var figma = NativePastePlatform.FigmaPngInputs();
        check(figma.Length == 6 &&
              figma[0] == (0x11, 0x1D, 0u) &&
              figma[1] == (0x10, 0x2A, 0u) &&
              figma[2] == (0x43, 0x2E, 0u) &&
              figma[3] == (0x43, 0x2E, 2u) &&
              figma[4] == (0x10, 0x2A, 2u) &&
              figma[5] == (0x11, 0x1D, 2u),
            "CD-06: RequestFigmaPng populates US-QWERTY Set-1 hardware scan codes (LCtrl=0x1D, LShift=0x2A, KeyC=0x2E) alongside wVk");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (BitmapSource Thumb, WeakReference SourceBytes) DecodeLargeImageDetached()
    {
        // Build a large valid PNG (>1 MB on LOH) so GC WeakReference proves zero retention.
        var pixels = new byte[512 * 512 * 4];
        new Random(42).NextBytes(pixels);
        var bmp = BitmapSource.Create(512, 512, 96, 96, PixelFormats.Bgra32, null, pixels, 512 * 4);
        var bytes = ImageFiles.Encode(bmp);
        var thumb = ImageFiles.Load(bytes, 160);
        return (thumb, new WeakReference(bytes));
    }

    private static void VerifyCd07ThumbnailMemoryDetachment(string root, Action<bool, string> check)
    {
        var (thumb, weakBytes) = DecodeLargeImageDetached();
        for (var i = 0; i < 4 && weakBytes.IsAlive; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        check(!weakBytes.IsAlive && thumb.IsFrozen && thumb.PixelWidth == 160 && thumb.PixelHeight == 160,
            "CD-07: Decoded WPF thumbnails detach pixels and release full source byte[] for GC");

        // Also verify ThumbnailCache closes the FileStream before returning so the file is immediately deletable
        var path = Path.Combine(root, "cd07-deletable.png");
        File.WriteAllBytes(path, ImageFiles.Encode(BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, new byte[64], 16)));
        var cached = AwaitTask(ThumbnailCache.Shared.Get(path));
        File.Delete(path);
        check(cached is { IsFrozen: true } && !File.Exists(path),
            "CD-07: ThumbnailCache closes the source FileStream cleanly before decoding and caching");
    }

    private static void VerifyCd08ClipboardImageDedupAndNoOrphans(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd08");
        var store = new StateStore(dir);
        var state = store.Load();
        using var session = new ShelfSession(store, state);

        var png1 = ImageFiles.Encode(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 10, 20, 30, 255, 40, 50, 60, 255, 70, 80, 90, 255, 100, 110, 120, 255 }, 8));
        var data1 = new DataObject();
        data1.SetData("PNG", new MemoryStream(png1, false), false);
        Clipboard.SetDataObject(data1, true);

        session.SaveClipboard();
        session.SaveClipboard();
        var assetDir = Path.Combine(dir, "assets");
        var imgs = Directory.Exists(assetDir) ? Directory.GetFiles(assetDir, "img-*.png") : Array.Empty<string>();
        check(state.Items.Count == 1 && imgs.Length == 1,
            "CD-08: Repeated clipboard image saves deduplicate to one card and one content-addressed PNG");

        // Fill library to 5000 items, copy a brand-new image, save -> must leave 0 orphan PNGs
        for (var i = state.Items.Count; i < 5000; i++)
            state.Items.Add(ShelfItem.FromText("Fill " + i));
        var png2 = ImageFiles.Encode(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 200, 100, 50, 255, 10, 20, 30, 255, 90, 80, 70, 255, 1, 2, 3, 255 }, 8));
        var data2 = new DataObject();
        data2.SetData("PNG", new MemoryStream(png2, false), false);
        Clipboard.SetDataObject(data2, true);
        session.SaveClipboard();
        var imgsAfterFull = Directory.GetFiles(assetDir, "img-*.png");
        var clipboardDir = Path.Combine(assetDir, "clipboard");
        var blobsAfterFullImage = Directory.Exists(clipboardDir) ? Directory.GetFiles(clipboardDir, "*.bin").Length : 0;
        check(state.Items.Count == 5000 && imgsAfterFull.Length == 1,
            "CD-08: Rejected clipboard image save at capacity cleans up uncommitted PNG with zero orphans");

        // Astra #9 & R2-5: Rejected text clip at capacity leaves zero new orphan .bin blobs AND never shows false "Saved" status
        Clipboard.SetText("Rejected text clip at 5000 capacity " + Guid.NewGuid().ToString("N"));
        session.SaveClipboard();
        var blobsAfterFullText = Directory.Exists(clipboardDir) ? Directory.GetFiles(clipboardDir, "*.bin").Length : 0;
        check(state.Items.Count == 5000 && blobsAfterFullText == blobsAfterFullImage &&
              session.Status.Contains("Library limit reached", StringComparison.Ordinal) &&
              !session.Status.Contains("Saved to", StringComparison.Ordinal),
            "CD-08: Rejected clip at 5000 capacity cleans up .bin blobs and preserves capacity warning without false Saved toast");
        Clipboard.Clear();
    }

    private static void VerifyCd09MixedClipboardSelection(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd09");
        var store = new StateStore(dir);
        var state = store.Load();
        using var session = new ShelfSession(store, state);

        var assets = new AssetStore(Path.Combine(dir, "assets"));
        var raw = Encoding.UTF8.GetBytes("opaque-app-format");
        var hash = assets.WriteBlob(raw);
        var clipItem = new ShelfItem
        {
            Kind = ItemKind.Clipboard,
            Title = "Opaque app clip",
            Clipboard = new ClipboardSnapshot
            {
                Identity = "opaque-1",
                Formats = { new ClipboardFormatBlob { StandardId = 0, Name = "ClipDrop.Test.AppFormat", Hash = hash, Length = raw.Length } }
            }
        };
        var textItem = ShelfItem.FromText("Plain text clip");
        var filePath = Path.Combine(dir, "doc.txt"); File.WriteAllText(filePath, "hello");
        var fileItem = ShelfItem.FromPath(filePath);
        session.Add(new[] { clipItem, textItem, fileItem });

        // Copy & Paste mixed selections must fail without archiving or pasting
        var fake = new FakePastePlatform();
        using var paster = new DesktopPaste(fake, () => new PasteTarget(new IntPtr(1), 10, 20));
        session.Paster = paster;
        try
        {
            check(!session.Copy(new[] { clipItem, textItem }) && !session.Copy(new[] { clipItem, fileItem }) && state.Trash.Count == 0,
                "CD-09: Mixed Clipboard+Text and Clipboard+File Copy is rejected without touching Trash");

            AwaitTask(session.PasteAsync(new[] { clipItem, textItem }));
            AwaitTask(session.PasteAsync(new[] { clipItem, fileItem }));
            check(fake.Sends == 0 && state.Items.Count == 3 && state.Trash.Count == 0,
                "CD-09: Mixed Clipboard+Text and Clipboard+File Paste sends zero input and archives zero clips");

            // External drag of mixed Clipboard selection exposes internal-only token and never archives
            using (var drag = session.BeginDrag(new[] { clipItem, textItem }))
            {
                check(!drag.CanTransferExternally &&
                      !drag.Data.GetDataPresent(DataFormats.UnicodeText) &&
                      !drag.Data.GetDataPresent(DataFormats.FileDrop) &&
                      session.OwnDrag(drag.Data) is not null,
                    "CD-09: Mixed Clipboard+Text drag stays internal-only (reorder/stack) with zero external formats");
                session.CompleteDrag(drag, DragDropEffects.Copy);
            }
            check(state.Items.Count == 3 && state.Trash.Count == 0,
                "CD-09: CompleteDrag on mixed Clipboard selection never moves untransferred clips to Trash");

            // Single Clipboard item still copies and drags normally
            check(session.Copy(new[] { clipItem }), "CD-09: Single app-only Clipboard item still copies cleanly");
            var singleDrag = session.Transfer.BuildDrag(new[] { clipItem });
            check(singleDrag.GetDataPresent("ClipDrop.Test.AppFormat", false), "CD-09: Single app-only Clipboard item still builds drag payload");
        }
        finally { session.Paster = null; Clipboard.Clear(); }
    }

    private static void VerifyCd10TransferClipboardFormatFilter(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd10");
        var assets = new AssetStore(Path.Combine(dir, "assets"));
        var transfers = new TransferService(assets);
        using var native = new NativeClipboard(assets);
        var payload = BitConverter.GetBytes(2); // DROPEFFECT_MOVE
        var hash = assets.WriteBlob(payload);

        foreach (var bad in new[] { "Preferred DropEffect", "FileGroupDescriptorW", "FileDrop", "NasaatR.ClipDrop.DragToken", "", "Bad\0Fmt" })
        {
            var clip = new ShelfItem
            {
                Kind = ItemKind.Clipboard,
                Title = "Spoofed",
                Clipboard = new ClipboardSnapshot
                {
                    Identity = "spoof",
                    Formats = { new ClipboardFormatBlob { StandardId = 0, Name = bad, Hash = hash, Length = payload.Length } }
                }
            };
            var buildRejected = false;
            try { _ = transfers.Build(new[] { clip }); }
            catch (InvalidDataException) { buildRejected = true; }
            var restoreRejected = false;
            try { native.Restore(clip.Clipboard); }
            catch (InvalidDataException) { restoreRejected = true; }
            check(buildRejected && restoreRejected,
                $"CD-10: TransferService.Build and NativeClipboard.Restore reject blocked format '{bad.Replace("\0", "\\0")}'");
        }

        // Astra #7: StandardId 15 (CF_HDROP) rejected by NativeClipboard.Restore
        var hdropRejected = false;
        try
        {
            native.Restore(new ClipboardSnapshot
            {
                Identity = "hdrop",
                Formats = { new ClipboardFormatBlob { StandardId = 15, Name = "", Hash = hash, Length = payload.Length } }
            });
        }
        catch (InvalidDataException) { hdropRejected = true; }
        check(hdropRejected, "CD-10: NativeClipboard.Restore rejects StandardId 15 (CF_HDROP)");

        // Astra #5 & R2-2: Manual Save -> Copy (single, batch, and plainText) preserves Windows privacy markers while drag-out omits them
        var privStore = new StateStore(Path.Combine(dir, "priv-state"));
        var privState = privStore.Load();
        using var privSession = new ShelfSession(privStore, privState);
        var privData = new DataObject();
        privData.SetText("Private secret value", TextDataFormat.UnicodeText);
        privData.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }, false), false);
        Clipboard.SetDataObject(privData, true);
        privSession.SaveClipboard();
        var otherNote = ShelfItem.FromText("Normal second note");
        privSession.Add(new[] { otherNote }, pin: false);
        var privItem = privState.Items[0];

        UiProbe.SetClipboardFixture("Cleared");
        var copied = privSession.Copy(new[] { privItem });
        var restoredData = Clipboard.GetDataObject();
        var dragData = privSession.Transfer.Build(new[] { privItem });
        check(copied && restoredData is not null &&
              restoredData.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) &&
              !dragData.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false),
            "CD-10: Manual Save->Copy preserves ExcludeClipboardContentFromMonitorProcessing while drag-out omits it");

        UiProbe.SetClipboardFixture("Cleared");
        var batchCopied = privSession.Copy(new[] { privItem, otherNote });
        var batchData = Clipboard.GetDataObject();
        check(batchCopied && batchData is not null &&
              batchData.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) &&
              batchData.GetDataPresent("CanIncludeInClipboardHistory", false) &&
              batchData.GetDataPresent("CanUploadToCloudClipboard", false),
            "CD-10: Batch Copy containing a private clip preserves Windows history and cloud clipboard exclusions");

        UiProbe.SetClipboardFixture("Cleared");
        var plainCopied = privSession.Copy(new[] { privItem }, plainText: true);
        var plainData = Clipboard.GetDataObject();
        check(plainCopied && plainData is not null &&
              plainData.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) &&
              plainData.GetDataPresent("CanUploadToCloudClipboard", false),
            "CD-10: Copy as text on a private clip preserves Windows clipboard privacy restrictions");

        // Astra R2-1: Legacy snapshot containing DragImageBits/DragContext replays valid formats while omitting drag decorations
        var legacyClip = new ShelfItem
        {
            Kind = ItemKind.Text,
            Content = "Legacy text",
            Clipboard = new ClipboardSnapshot
            {
                Identity = "legacy-drag-replay",
                Formats =
                {
                    new ClipboardFormatBlob { StandardId = 0, Name = "ClipDrop.Test.SafeLegacy", Hash = hash, Length = payload.Length },
                    new ClipboardFormatBlob { StandardId = 0, Name = "DragImageBits", Hash = hash, Length = payload.Length },
                    new ClipboardFormatBlob { StandardId = 0, Name = "DragContext", Hash = hash, Length = payload.Length }
                }
            }
        };
        var legacyDragOut = transfers.Build(new[] { legacyClip });
        native.Restore(legacyClip.Clipboard);
        var legacyRestored = Clipboard.GetDataObject();
        check(legacyDragOut.GetDataPresent("ClipDrop.Test.SafeLegacy", false) &&
              !legacyDragOut.GetDataPresent("DragImageBits", false) &&
              !legacyDragOut.GetDataPresent("DragContext", false) &&
              legacyRestored is not null &&
              legacyRestored.GetDataPresent("ClipDrop.Test.SafeLegacy", false) &&
              !legacyRestored.GetDataPresent("DragImageBits", false) &&
              !legacyRestored.GetDataPresent("DragContext", false),
            "CD-10: Legacy DragImageBits and DragContext are stripped during both TransferService.Build and NativeClipboard.Restore");
        Clipboard.Clear();
    }

    private static void VerifyCd11ShareXCapacityRace(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd11");
        var store = new StateStore(dir);
        var state = store.Load();
        state.Settings.ShareXEnabled = true;
        state.Settings.ShareXHistoryOnly = true;
        state.Settings.AutoSaveClipboard = true;
        for (var i = 0; i < 4999; i++) state.Items.Add(ShelfItem.FromText("Clip " + i));
        using var session = new ShelfSession(store, state);
        check(session.TrySave(), "CD-11: Saved 4999-item baseline");

        var inbox = new ShareXInbox(dir);
        var png = ImageFiles.Encode(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8));
        var receipt = inbox.Enqueue(png, ".png", "race-shot.png", "race-src-1", () => true);

        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var intercept = true;
        using var monitor = new ShareXMonitor(session, bytes =>
        {
            if (intercept)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(5));
            }
            ShareXIntake.ValidateImage(bytes);
        });

        var drainTask = monitor.Drain();
        check(UiProbe.Until(() => entered.IsSet, 5000), "CD-11: ShareXMonitor entered off-thread ValidateImage at 4999 items");
        var joined = monitor.Drain();
        check(!joined.IsCompleted, "CD2 a concurrent ShareX drain waits for pending validation and its follow-up scan");
        // Fill slot 5000 while ValidateImage is in flight
        var blocker = ShelfItem.FromText("Slot 5000 blocker");
        session.Add(new[] { blocker }, pin: false);
        check(state.Items.Count == 5000, "CD-11: Slot 5000 filled during ValidateImage");
        release.Set();
        AwaitTask(drainTask);
        AwaitTask(joined);

        check(inbox.PendingIds().Contains(receipt.Id) &&
              state.Items.Count == 5000 &&
              state.Items.All(i => i.CaptureReceiptId != receipt.Id) &&
              state.Settings.AutoSaveClipboard,
            "CD-11: Capacity race retains ShareX receipt in inbox without corrupting AutoSaveClipboard");

        // Free space and retry Drain
        intercept = false;
        session.Remove(new List<ShelfItem> { blocker });
        check(state.Items.Count == 4999, "CD-11: Freed slot 5000");
        AwaitTask(monitor.Drain());
        check(inbox.PendingIds().Length == 0 && state.Items.Any(i => i.CaptureReceiptId == receipt.Id),
            "CD-11: Retrying Drain after freeing space imports and acknowledges the retained ShareX receipt");
    }

    private static void VerifyCd12DragLeaveEscReset(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd12");
        var store = new StateStore(dir);
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        state.Settings.CollapseWhenIdle = false;
        using var session = new ShelfSession(store, state);
        var library = new MainWindow(session) { Left = 60, Top = 60 };
        var dock = new DockWindow(session, library.ShowShelf, library.OpenSettings) { Left = 60, Top = 600 };
        try
        {
            library.Show();
            dock.ShowDock();
            UiProbe.Pump();

            var data = new DataObject();
            data.SetText("Dragged text");
            var argsCtor = typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)[0];
            DragEventArgs MakeArgs(RoutedEvent routedEvent, DependencyObject target)
            {
                var e = (DragEventArgs)argsCtor.Invoke(new object[] { data, DragDropKeyStates.None, DragDropEffects.Copy, target, new System.Windows.Point(40, 40) });
                e.RoutedEvent = routedEvent;
                return e;
            }

            // Simulate hover over Library -> Esc cancel (DragLeave with interior point 40,40)
            library.RaiseEvent(MakeArgs(UIElement.DragOverEvent, library));
            var cue = (Border)library.FindName("DropCue");
            check(cue.Visibility == Visibility.Visible, "CD-12: Library DropCue appears on supported DragOver");
            library.RaiseEvent(MakeArgs(UIElement.DragLeaveEvent, library));
            check(UiProbe.Until(() => cue.Visibility == Visibility.Collapsed, 500),
                "CD-12: Library DropCue collapses after interior DragLeave (Esc cancel)");

            // Simulate child-bubbling DragLeave immediately followed by DragOver (no flicker/drop)
            library.RaiseEvent(MakeArgs(UIElement.DragOverEvent, library));
            library.RaiseEvent(MakeArgs(UIElement.DragLeaveEvent, library));
            library.RaiseEvent(MakeArgs(UIElement.DragOverEvent, library));
            UiProbe.Pump(80);
            check(cue.Visibility == Visibility.Visible, "CD-12: Continuous DragOver cancels deferred DragLeave reset");
            library.RaiseEvent(MakeArgs(UIElement.DragLeaveEvent, library));
            UiProbe.Until(() => cue.Visibility == Visibility.Collapsed, 500);

            // Simulate hover over Dock -> Esc cancel (DragLeave with interior point)
            dock.RaiseEvent(MakeArgs(UIElement.DragOverEvent, dock));
            check(dock.IsDropHoverActive, "CD-12: Dock enters drop-hover state on supported DragOver");
            dock.RaiseEvent(MakeArgs(UIElement.DragLeaveEvent, dock));
            check(UiProbe.Until(() => !dock.IsDropHoverActive, 500),
                "CD-12: Dock exits drop-hover state after interior DragLeave (Esc cancel)");
        }
        finally { dock.DisposeView(); library.Hide(); }
    }

    private static void VerifyCd13MainWindowGeometryAndBackupUndo(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "cd13");
        var sourceStore = new StateStore(Path.Combine(dir, "src"));
        var srcState = sourceStore.Load();
        srcState.Items.Add(ShelfItem.FromText("From backup"));
        var zip = Path.Combine(dir, "backup.clipdrop.zip");
        BackupArchive.Create(sourceStore.Root, sourceStore.CaptureSnapshot(srcState), zip);

        var store = new StateStore(Path.Combine(dir, "live"));
        var state = store.Load();
        state.Settings.AnimationsEnabled = false;
        state.Settings.CollapseWhenIdle = false;
        state.Settings.LibraryFollowsDock = true;
        state.Settings.Left = 140;
        state.Settings.Top = 180;
        state.Settings.LibraryLayout = new DockLayout { DisplayId = "SAVED-DISPLAY", OffsetX = 140, OffsetY = 180 };
        using var session = new ShelfSession(store, state);
        check(session.TrySave(), "CD-13: Baseline saved");

        var library = new MainWindow(session);
        var dock = new DockWindow(session, library.ShowShelf, library.OpenSettings) { Left = 80, Top = 420 };
        try
        {
            dock.ShowDock();
            library.AttachDock(dock);

            var before = session.BackupSnapshot();
            var preview = BackupArchive.Preview(zip, before);
            var draft = new BackupRestoreDraft(preview);
            AwaitTask(session.RestoreBackup(zip, preview, draft.Preview(), _ => { }, CancellationToken.None));
            check(session.CanUndoBackupRestore, "CD-13: CanUndoBackupRestore is true immediately after RestoreBackup");

            // Open Library (attached) and move dock -> PositionNearDock must NOT kill CanUndoBackupRestore or overwrite detached Left/Top
            library.ShowShelf();
            UiProbe.Pump();
            dock.Left += 60;
            dock.Top -= 30;
            UiProbe.Pump();
            library.ApplyAppearance();
            UiProbe.Pump();

            check(session.CanUndoBackupRestore &&
                  state.Settings.Left == 140 && state.Settings.Top == 180 &&
                  state.Settings.LibraryLayout?.DisplayId == "SAVED-DISPLAY",
                "CD-13: Opening Library and moving attached Dock preserves CanUndoBackupRestore and detached coordinates");

            session.UndoBackupRestore();
            check(state.Items.Count == 0, "CD-13: Backup restore undo still succeeds cleanly after opening Library and moving Dock");

            // Detached multi-monitor RestoreOnDisplay places window cleanly within target display bounds
            var area = WindowPlacement.WorkArea(library);
            var scale = WindowPlacement.Scale(library);
            var display = new DisplayArea("TEST-DPI", "Test", area.Left * scale, area.Top * scale, area.Width * scale, area.Height * scale, true);
            WindowPlacement.RestoreOnDisplay(library, display, 45, 55, 400, 520);
            var bounds = WindowPlacement.PixelBounds(library);
            check(Math.Abs((bounds.Left - display.Left) / scale - 45) <= 2 && Math.Abs((bounds.Top - display.Top) / scale - 55) <= 2,
                "CD-13: RestoreOnDisplay positions detached Library using display-relative DIP offsets");
        }
        finally { dock.DisposeView(); library.Hide(); }
    }

    private static void VerifyCd14FullscreenClassifier(Action<bool, string> check)
    {
        var screen = new Rectangle(1920, 0, 2560, 1440);
        const long wsCaption = 0x00C00000L;
        const long wsThickFrame = 0x00040000L;
        const long wsBorderOnly = 0x00800000L;
        const long wsPopup = 0x80000000L;

        // Maximized normal / Chrome / Figma window on a taskbar-less 2nd monitor (bounds == Screen.Bounds)
        check(!DesktopIntegration.IsFullscreenState(true, wsCaption | wsThickFrame, 1920, 0, 4480, 1440, screen, DesktopIntegration.QunsAcceptsNotifications),
            "CD-14: Maximized framed window covering taskbar-less 2nd monitor is NOT fullscreen");
        check(!DesktopIntegration.IsFullscreenState(true, wsCaption | wsThickFrame, 1912, -8, 4488, 1448, screen, DesktopIntegration.QunsBusy),
            "CD-14: Maximized window with DWM border overhang is NOT falsely flagged as fullscreen");

        // Genuine fullscreen cases
        check(DesktopIntegration.IsFullscreenState(false, wsPopup, 1920, 0, 4480, 1440, screen, DesktopIntegration.QunsAcceptsNotifications),
            "CD-14: Borderless F11/video fullscreen window covering monitor IS detected as fullscreen");
        check(DesktopIntegration.IsFullscreenState(false, wsPopup | wsBorderOnly, 1920, 0, 4480, 1440, screen, DesktopIntegration.QunsAcceptsNotifications),
            "CD-14: Borderless popup with WS_BORDER alone (not full WS_CAPTION) covering monitor IS fullscreen");
        check(DesktopIntegration.IsFullscreenState(false, wsCaption | wsThickFrame, 1920, 0, 4480, 1440, screen, DesktopIntegration.QunsRunningD3dFullScreen),
            "CD-14: Exclusive Direct3D fullscreen (QUNS_RUNNING_D3D_FULL_SCREEN) IS detected as fullscreen");
        check(!DesktopIntegration.IsFullscreenState(false, wsPopup, 2000, 100, 3000, 900, screen, DesktopIntegration.QunsAcceptsNotifications),
            "CD-14: Partial borderless window is NOT fullscreen");

        // Real live HWND checks: maximized SingleBorderWindow vs borderless fullscreen WindowStyle.None
        var maximized = new Window { Title = "CD14 Maximized", WindowStyle = WindowStyle.SingleBorderWindow, ShowInTaskbar = false, ShowActivated = false };
        var borderless = new Window { Title = "CD14 Fullscreen", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            maximized.Show();
            maximized.WindowState = WindowState.Maximized;
            UiProbe.Pump();
            var maxHwnd = new WindowInteropHelper(maximized).Handle;
            check(!DesktopIntegration.IsFullscreenHandle(maxHwnd),
                "CD-14: Live maximized WPF window with caption/frame is NOT treated as fullscreen");

            var bounds = System.Windows.Forms.Screen.FromHandle(maxHwnd).Bounds;
            borderless.Show();
            WindowPlacement.MovePixels(borderless, bounds.Left, bounds.Top);
            var scale = WindowPlacement.Scale(borderless);
            borderless.Width = bounds.Width / scale;
            borderless.Height = bounds.Height / scale;
            UiProbe.Pump();
            var fullHwnd = new WindowInteropHelper(borderless).Handle;
            check(DesktopIntegration.IsFullscreenHandle(fullHwnd),
                "CD-14: Live borderless fullscreen window covering monitor bounds IS treated as fullscreen");
        }
        finally
        {
            maximized.Close();
            borderless.Close();
        }
    }

    private static void VerifyRound3AstraFixes(string root, Action<bool, string> check)
    {
        var dir = Path.Combine(root, "r3");
        Directory.CreateDirectory(dir);
        var png = ImageFiles.Encode(BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, new byte[4 * 4 * 4], 16));

        // R3-1: Backup restore replacing PNG clip + rejected identical PNG + Undo preserves asset & next backup succeeds
        {
            var r3b = Path.Combine(dir, "r3-1-backup");
            var liveStore = new StateStore(Path.Combine(r3b, "live"));
            var liveState = liveStore.Load();
            liveState.Settings.AnimationsEnabled = false;
            using var session = new ShelfSession(liveStore, liveState);
            var dropData = new DataObject();
            dropData.SetData("PNG", new MemoryStream(png, false), false);
            check(session.Capture(dropData), "R3-1: External drop PNG captured into live library");
            var originalItem = liveState.Items.Single();
            var originalAsset = originalItem.FilePath!;
            // Fill library to capacity BEFORE RestoreBackup so the post-restore snapshot stays unchanged during Undo.
            while (liveState.Items.Count < 5000) liveState.Items.Add(ShelfItem.FromText("cap-" + liveState.Items.Count));
            check(File.Exists(originalAsset) && session.TrySave(), "R3-1: Original dropped PNG saved on disk at 5000-item capacity");

            // Archive replaces the same clip Id with a Text clip (no longer referencing originalAsset),
            // while Undo backup still references originalAsset.
            var altStore = new StateStore(Path.Combine(r3b, "alt"));
            var altState = altStore.Load();
            altState.Items.Add(new ShelfItem { Id = originalItem.Id, Kind = ItemKind.Text, Title = "Replaced text", Content = "text" });
            var altZip = Path.Combine(r3b, "alt.clipdrop.zip");
            BackupArchive.Create(altStore.Root, altStore.CaptureSnapshot(altState), altZip);

            var before = session.BackupSnapshot();
            var preview = BackupArchive.Preview(altZip, before);
            var draft = new BackupRestoreDraft(preview);
            draft.Choose(originalItem.Id, BackupChoice.UseBackup);
            AwaitTask(session.RestoreBackup(altZip, preview, draft.Preview(), _ => { }, CancellationToken.None));
            check(session.CanUndoBackupRestore && liveState.Items.Single(i => i.Id == originalItem.Id).Kind == ItemKind.Text,
                "R3-1: RestoreBackup replaced PNG clip with Undo available");

            var rejectedDrop = new DataObject();
            rejectedDrop.SetData("PNG", new MemoryStream(png, false), false);
            check(!session.Capture(rejectedDrop), "R3-1: Identical PNG capture rejected at 5000-item cap");
            check(File.Exists(originalAsset), "R3-1: Rejected capture of identical PNG did NOT delete previously committed asset");

            session.UndoBackupRestore();
            check(liveState.Items.Any(i => string.Equals(i.FilePath, originalAsset, StringComparison.OrdinalIgnoreCase)) &&
                  File.Exists(originalAsset),
                "R3-1: UndoBackupRestore restores original PNG card with intact file on disk");

            var afterZip = Path.Combine(r3b, "after.clipdrop.zip");
            BackupArchive.Create(liveStore.Root, session.BackupSnapshot(), afterZip);
            check(File.Exists(afterZip), "R3-1: Next BackupArchive.Create succeeds after UndoBackupRestore");
        }

        // R3-12: Rejected external drop PNG at capacity leaves zero orphan files on disk
        {
            var r3o = Path.Combine(dir, "r3-12-orphan");
            var store = new StateStore(r3o);
            var state = store.Load();
            using var session = new ShelfSession(store, state);
            while (state.Items.Count < 5000) state.Items.Add(ShelfItem.FromText("full-" + state.Items.Count));
            var uniquePixels = new byte[4 * 4 * 4];
            uniquePixels[0] = 0xAA; uniquePixels[1] = 0xBB; uniquePixels[2] = 0xCC; uniquePixels[3] = 0xFF;
            var uniquePng = ImageFiles.Encode(BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, uniquePixels, 16));
            var assetsDir = Path.Combine(r3o, "assets");
            var beforeFiles = Directory.Exists(assetsDir) ? Directory.GetFiles(assetsDir).Length : 0;
            var drop = new DataObject();
            drop.SetData("PNG", new MemoryStream(uniquePng, false), false);
            check(!session.Capture(drop), "R3-12: External PNG drop rejected at 5000-item cap");
            var afterFiles = Directory.Exists(assetsDir) ? Directory.GetFiles(assetsDir).Length : 0;
            check(afterFiles == beforeFiles, "R3-12: Rejected external PNG drop leaves zero orphan PNG files on disk");
        }

        // R3-5: FileName / FileNameW omitted on NativeClipboard.Restore (cannot become FileDrop)
        {
            var r3f = Path.Combine(dir, "r3-5-filename");
            var assets = new AssetStore(Path.Combine(r3f, "assets"));
            using var native = new NativeClipboard(assets);
            var sampleFile = Path.Combine(r3f, "secret.txt");
            File.WriteAllText(sampleFile, "data");
            var textBytes = Encoding.Unicode.GetBytes("safe text\0");
            var fileBytes = Encoding.Unicode.GetBytes(sampleFile + "\0");
            var snap = new ClipboardSnapshot
            {
                Identity = "r3-5",
                Formats = new()
                {
                    new ClipboardFormatBlob { StandardId = 13, Name = "", Hash = assets.WriteBlob(textBytes), Length = textBytes.Length },
                    new ClipboardFormatBlob { StandardId = 0, Name = "FileNameW", Hash = assets.WriteBlob(fileBytes), Length = fileBytes.Length },
                    new ClipboardFormatBlob { StandardId = 0, Name = "FileName", Hash = assets.WriteBlob(Encoding.ASCII.GetBytes(sampleFile + "\0")), Length = Encoding.ASCII.GetByteCount(sampleFile + "\0") },
                    new ClipboardFormatBlob { StandardId = 0, Name = "Legacy\tCtrl", Hash = assets.WriteBlob(new byte[] { 1, 2, 3, 4 }), Length = 4 }
                }
            };
            native.Restore(snap);
            var restored = Clipboard.GetDataObject();
            check(restored is not null &&
                  !Clipboard.ContainsFileDropList() &&
                  Clipboard.GetText() == "safe text" &&
                  !restored.GetDataPresent("FileNameW", false) &&
                  !restored.GetDataPresent("FileName", false) &&
                  !restored.GetDataPresent("Legacy\tCtrl", false),
                "R3-5/R3-3: NativeClipboard.Restore omits FileName, FileNameW, and control-char legacy formats while restoring safe formats");
            Clipboard.Clear();
        }

        // R3-8: Persisted PrivacyRestricted survives restart & Copy file name carries privacy markers
        {
            var r3p = Path.Combine(dir, "r3-8-privacy");
            var privateFile = Path.Combine(r3p, "confidential.txt");
            Directory.CreateDirectory(r3p);
            File.WriteAllText(privateFile, "secret");
            var store1 = new StateStore(Path.Combine(r3p, "store"));
            using (var session1 = new ShelfSession(store1, store1.Load()))
            {
                var data = new DataObject();
                data.SetFileDropList(new System.Collections.Specialized.StringCollection { privateFile });
                NativeClipboard.ApplyPrivacyRestrictions(data);
                Clipboard.SetDataObject(data, true);
                session1.SaveClipboard();
                check(session1.State.Items.Single().PrivacyRestricted && session1.TrySave(),
                    "R3-8: Private FileDrop sets persisted PrivacyRestricted on ShelfItem");
            }
            var store2 = new StateStore(Path.Combine(r3p, "store"));
            using (var session2 = new ShelfSession(store2, store2.Load()))
            {
                var reloaded = session2.State.Items.Single();
                check(reloaded.PrivacyRestricted, "R3-8: PrivacyRestricted persists across StateStore reload");
                Clipboard.Clear();
                check(session2.Copy(new[] { reloaded }, plainText: true), "R3-8: Copy path succeeds after reload");
                var copiedPath = Clipboard.GetDataObject();
                check(copiedPath is not null &&
                      copiedPath.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) &&
                      copiedPath.GetDataPresent("CanIncludeInClipboardHistory", false),
                    "R3-8: Copy path retains Windows privacy restrictions after restart");

                // Copy file name derived item carries PrivacyRestricted
                var nameItem = ShelfItem.FromText(Path.GetFileName(reloaded.FilePath!));
                nameItem.PrivacyRestricted = session2.HasPrivacyRestriction(reloaded);
                Clipboard.Clear();
                check(session2.Copy(new[] { nameItem }, plainText: true), "R3-8: Copy file name succeeds");
                var copiedName = Clipboard.GetDataObject();
                check(copiedName is not null &&
                      copiedName.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) &&
                      copiedName.GetDataPresent("CanIncludeInClipboardHistory", false),
                    "R3-8: Copy file name propagates Windows privacy restrictions");
            }
            Clipboard.Clear();
        }

        // R3-9: PrivacyRestricted snapshot enforces privacy markers on Restore even when payload filled 64 MiB limit
        {
            var r3l = Path.Combine(dir, "r3-9-limit");
            var assets = new AssetStore(Path.Combine(r3l, "assets"));
            using var native = new NativeClipboard(assets);
            var payload = Encoding.Unicode.GetBytes("64MiB-sim\0");
            var snap = new ClipboardSnapshot
            {
                Identity = "r3-9",
                PrivacyRestricted = true,
                Formats = new() { new ClipboardFormatBlob { StandardId = 13, Name = "", Hash = assets.WriteBlob(payload), Length = payload.Length } }
            };
            native.Restore(snap);
            var restored = Clipboard.GetDataObject();
            check(restored is not null &&
                  restored.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) &&
                  restored.GetDataPresent("CanIncludeInClipboardHistory", false) &&
                  restored.GetDataPresent("CanUploadToCloudClipboard", false),
                "R3-9: NativeClipboard.Restore enforces privacy markers when snapshot.PrivacyRestricted is set without dropping payload");
            Clipboard.Clear();
        }

        // R3-13: Automatic re-capture of item already in Trash succeeds immediately without retry loop
        {
            var r3t = Path.Combine(dir, "r3-13-trash");
            var store = new StateStore(r3t);
            var state = store.Load();
            state.Settings.AutoSaveClipboard = true;
            using var session = new ShelfSession(store, state);
            UiProbe.SetClipboardFixture("Already trashed text");
            // Let the real listener handle initial clipboard contention. Only the
            // second capture below must complete in a single call against Trash.
            check(UiProbe.Until(() => state.Items.Count == 1 && state.Items[0].HistoryOnly &&
                state.Items[0].Content == "Already trashed text"), "R3-13: Initial automatic clipboard capture succeeded");
            session.Remove(state.Items.ToList());
            check(state.Items.Count == 0 && state.Trash.Count == 1, "R3-13: Fixture clip moved to Trash");
            var result = session.CaptureClipboard(pin: false, panelId: null, append: false, automatic: true);
            check(result && state.Items.Count == 0 && state.Trash.Count == 1,
                "R3-13: Automatic re-capture of clip already in Trash returns true immediately without retry loop");
            Clipboard.Clear();
        }

        // R3-2, R3-6, R3-7: Real NTFS junction blocked across TransferService, VideoPreview, FigmaDelivery, ShareXIntake
        {
            var juncRoot = Path.Combine(dir, "r3-junction");
            var realDir = Path.Combine(juncRoot, "real");
            var linkDir = Path.Combine(juncRoot, "link");
            Directory.CreateDirectory(realDir);
            var realPng = Path.Combine(realDir, "pic.png");
            File.WriteAllBytes(realPng, png);
            var realMp4 = Path.Combine(realDir, "clip.mp4");
            File.WriteAllBytes(realMp4, new byte[] { 0, 0, 0, 24, 102, 116, 121, 112 });
            var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkDir}\" \"{realDir}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            });
            mklink?.WaitForExit(5000);
            try
            {
                if (Directory.Exists(linkDir) && (File.GetAttributes(linkDir) & FileAttributes.ReparsePoint) != 0)
                {
                    var juncPng = Path.Combine(linkDir, "pic.png");
                    var juncMp4 = Path.Combine(linkDir, "clip.mp4");
                    var assets = new AssetStore(Path.Combine(juncRoot, "assets"));
                    var transfer = new TransferService(assets);

                    var dropObj = new DataObject();
                    dropObj.SetFileDropList(new System.Collections.Specialized.StringCollection { juncPng });
                    var importBlocked = false;
                    try { _ = transfer.Import(dropObj); } catch (InvalidDataException) { importBlocked = true; }
                    check(importBlocked, "R3-2: TransferService.Import rejects FileDrop paths traversing NTFS junction");

                    var juncItem = new ShelfItem { Kind = ItemKind.Image, Title = "pic.png", FilePath = juncPng };
                    var buildBlocked = false;
                    try { _ = transfer.Build(new[] { juncItem }); } catch (InvalidOperationException) { buildBlocked = true; }
                    check(buildBlocked, "R3-2: TransferService.Build rejects items traversing NTFS junction");

                    var dragBlocked = false;
                    try { _ = transfer.BuildDrag(new[] { juncItem }); } catch (InvalidOperationException) { dragBlocked = true; }
                    check(dragBlocked, "R3-2: TransferService.BuildDrag rejects items traversing NTFS junction");

                    var figmaBlocked = false;
                    try { _ = ShelfSession.PrepareFigmaImage(juncPng); } catch (InvalidOperationException) { figmaBlocked = true; }
                    check(figmaBlocked, "R3-6: ShelfSession.PrepareFigmaImage rejects images traversing NTFS junction");

                    using var videoPreview = new VideoPreview(juncMp4);
                    videoPreview.Toggle();
                    check(videoPreview.HasFailed && videoPreview.Media.Source is null,
                        "R3-6: VideoPreview refuses to open video traversing NTFS junction");

                    var sxRoot = Path.Combine(juncRoot, "sx");
                    Directory.CreateDirectory(sxRoot);
                    var sxBlocked = false;
                    try { _ = ShareXIntake.QueueFile(juncPng, sxRoot, () => true); } catch (InvalidDataException) { sxBlocked = true; }
                    check(sxBlocked, "R3-7: ShareXIntake.QueueFile rejects screenshots traversing NTFS junction");
                }
            }
            finally
            {
                if (Directory.Exists(linkDir)) Directory.Delete(linkDir);
            }
        }
    }
}
