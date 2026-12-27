using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ClipDrop.Core;
using ClipDrop.Windows.Views;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ClipDrop.Windows;
using ClipDrop.Windows.Services;
using Forms = System.Windows.Forms;

internal static class PasteProbe
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, MouseInput[] inputs, int size);
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public uint Type; public MouseUnion Data; }
    [StructLayout(LayoutKind.Explicit)] private struct MouseUnion { [FieldOffset(0)] public Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)] private struct Mouse { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }

    public static int RunTarget(string root)
    {
        using var form = new Forms.Form { Text = "ClipDrop paste probe", Width = 500, Height = 240, StartPosition = Forms.FormStartPosition.CenterScreen };
        var editor = new Forms.RichTextBox { Dock = Forms.DockStyle.Fill };
        editor.TextChanged += (_, _) => File.WriteAllText(Path.Combine(root, "received.txt"), editor.Text);
        form.Controls.Add(editor);
        form.Shown += (_, _) => { editor.Focus(); File.WriteAllText(Path.Combine(root, "ready.txt"), form.Handle.ToInt64().ToString()); };
        using var timeout = new Forms.Timer { Interval = 20000 };
        timeout.Tick += (_, _) => form.Close(); timeout.Start();
        Forms.Application.Run(form); return 0;
    }

    private static void Until(Func<bool> condition, string message, int milliseconds = 5000)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try { if (condition()) return; } catch (IOException) { }
            if (watch.ElapsedMilliseconds > milliseconds) throw new Exception(message);
            UiProbe.Pump(15);
            Thread.Sleep(20);
        }
    }
    private static T? Descendant<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T value) return value;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (Descendant<T>(VisualTreeHelper.GetChild(node, i)) is T found) return found;
        return null;
    }
    public static void Run(DockWindow dock, string root, string expected, Action<bool, string> check)
    {
        var targetRoot = Path.Combine(root, "native-target"); Directory.CreateDirectory(targetRoot);
        var info = new ProcessStartInfo(Environment.ProcessPath ?? throw new Exception("Test executable unavailable")) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) info.ArgumentList.Add(typeof(PasteProbe).Assembly.Location);
        info.ArgumentList.Add("--paste-target"); info.ArgumentList.Add(targetRoot);
        using var child = Process.Start(info) ?? throw new Exception("Could not start paste target");
        using var paste = new DesktopPaste();
        dock.Session.Paster = paste;
        try
        {
            var hwnd = IntPtr.Zero;
            Until(() => {
                if (!File.Exists(Path.Combine(targetRoot, "ready.txt")) || !long.TryParse(File.ReadAllText(Path.Combine(targetRoot, "ready.txt")), out var handle)) return false;
                hwnd = new IntPtr(handle); return true;
            }, "Native receiver did not start");
            Until(() => GetForegroundWindow() == hwnd, "Receiver did not get foreground focus");
            var target = paste.CaptureTarget();
            check(target?.Window == hwnd, "Foreground tracker identifies the external receiver");
            dock.ShowDock(); dock.UpdateLayout();
            UiProbe.Pump(15);
            check(GetForegroundWindow() == hwnd, "Showing the non-activating dock preserves receiver focus");
            var beforeDrag = dock.Left;
            // The outer 10 DIP is the transparent window margin, not the visible
            // panel padding. At idle opacity its alpha-1 pixels can hit through
            // to the desktop while the reveal is still starting.
            var padding = new Point(16, dock.ActualHeight / 2); var screen = dock.PointToScreen(padding);
            var margin = dock.PointToScreen(new Point(3, dock.ActualHeight / 2));
            var marginHit = WindowFromPoint(new NativePoint { X = (int)margin.X, Y = (int)margin.Y }) == new System.Windows.Interop.WindowInteropHelper(dock).Handle;
            Console.WriteLine($"DRAG preflight: opacity={dock.Opacity:0.###}, outerMarginHitsDock={marginHit}");
            check(WindowFromPoint(new NativePoint { X = (int)screen.X, Y = (int)screen.Y }) == new System.Windows.Interop.WindowInteropHelper(dock).Handle,
                "The actual visible dock padding receives native input before the drag");
            UiProbe.Drag(dock, padding, 28, -20);
            var dragDistance = dock.Left - beforeDrag; var focused = GetForegroundWindow() == hwnd;
            Console.WriteLine($"DRAG padding: distance={dragDistance:0.##} DIP, receiverFocused={focused}");
            check(Math.Abs(dragDistance) > 15 && focused, "Dragging dock padding moves it without stealing editor focus");
            var keptClip = dock.Session.State.Items.First(i => i.IsPinned); keptClip.KeepAfterUse = true; dock.Session.Change();
            var items = dock.Pins;
            var container = items.ItemContainerGenerator.ContainerFromIndex(0) ?? throw new Exception("Dock pin was not rendered");
            var button = Descendant<Button>(container) ?? throw new Exception("Dock pin button missing");
            var point = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            SetCursorPos((int)point.X, (int)point.Y);
            var mouse = new[] {
                new MouseInput { Type = 0, Data = new MouseUnion { Mouse = new Mouse { Flags = 2 } } },
                new MouseInput { Type = 0, Data = new MouseUnion { Mouse = new Mouse { Flags = 4 } } }
            };
            check(SendInput(2, mouse, Marshal.SizeOf<MouseInput>()) == 2, "Real mouse click is delivered to the dock pin");
            var received = Path.Combine(targetRoot, "received.txt");
            Until(() => File.Exists(received) && File.ReadAllText(received).Replace("\r\n", "\n") == expected.Replace("\r\n", "\n"), "External receiver did not receive the dock paste");
            check(true, "Clicking a dock pin pastes Unicode into a separate Windows process");
            check(GetForegroundWindow() == hwnd, "Dock click leaves the receiving editor focused");
            UiProbe.RightClick(button);
            check(button.ContextMenu?.IsOpen == true && File.ReadAllText(received).Replace("\r\n", "\n") == expected.Replace("\r\n", "\n"), "Right clicking a pin opens actions without triggering another paste");
            var opened = button.ContextMenu!;
            check(opened.Items.OfType<MenuItem>().Count() == 4 && opened.Items.OfType<MenuItem>().Last().Tag as string == "Trash", "Compact clip actions end with Delete nearest the dock card");
            if (!GetWindowRect(hwnd, out var receiverRect)) throw new Exception("Receiver bounds unavailable");
            // A topmost Library or the menu itself can overlap part of the receiver at high DPI.
            var exposed = (from y in new[] { receiverRect.Top + 80, receiverRect.Bottom - 36 }
                           from x in new[] { receiverRect.Right - 30, receiverRect.Left + 30, (receiverRect.Left + receiverRect.Right) / 2 }
                           where GetAncestor(WindowFromPoint(new NativePoint { X = x, Y = y }), 2 /* GA_ROOT */) == hwnd
                           select new Point(x, y)).First();
            UiProbe.ClickAt(exposed);
            check(UiProbe.Until(() => !opened.IsOpen && !PopupDismiss.HasObserver && GetForegroundWindow() == hwnd, 1500),
                "A real click in the external receiver dismisses the dock menu and releases its observer");
            UiProbe.RightClick(button);
            check(UiProbe.Until(() => button.ContextMenu?.IsOpen == true && PopupDismiss.HasObserver, 1500),
                "The second native menu has installed its outside-click observer before Escape");
            UiProbe.Escape();
            check(UiProbe.Until(() => button.ContextMenu?.IsOpen != true && !PopupDismiss.HasObserver, 1500),
                "Escape closes the native dock context menu");
            check(dock.Session.State.Items.Contains(keptClip) && dock.Session.State.Trash.All(t => t.Item.Id != keptClip.Id), "A kept clip remains after actual paste into the external receiver");
            var once = ShelfItem.FromText(" — sent once"); dock.Session.Add(new[] { once }); UiProbe.Pump();
            var onceButton = UiProbe.Find<Button>(dock.Pins, b => b.DataContext is ItemRow r && r.Item.Id == once.Id && b.Tag as string != "Keep");
            UiProbe.Click(onceButton);
            Until(() => File.ReadAllText(received).Replace("\r\n", "\n") == expected.Replace("\r\n", "\n") + once.Content, "One-use clip did not reach the external editor");
            check(dock.Session.State.Trash.Any(t => t.Item.Id == once.Id) && dock.Session.State.Items.All(i => i.Id != once.Id), "A dispatched native paste moves the unprotected clip to Trash");
            dock.Session.UndoRemove(); dock.Session.State.Items.Remove(once); keptClip.KeepAfterUse = false; dock.Session.Change();
        }
        finally { dock.Session.Paster = null; if (!child.HasExited) { child.Kill(); child.WaitForExit(3000); } }
    }

    public static void PolicyChecks(Action<bool, string> check)
    {
        var target = new PasteTarget(new IntPtr(1), 10, 20);
        void Scenario(Fake platform, PasteOutcome expected, string name)
        {
            using var service = new DesktopPaste(platform);
            var result = service.Paste(target).GetAwaiter().GetResult();
            check(result == expected && platform.Sends == (expected == PasteOutcome.Requested || expected == PasteOutcome.InputBlocked ? 1 : 0), name);
        }
        Scenario(new Fake { Available = false }, PasteOutcome.NoTarget, "Closed destination never receives input");
        Scenario(new Fake { Foreground = new IntPtr(2) }, PasteOutcome.TargetChanged, "Changed external foreground cancels paste without sending input");
        Scenario(new Fake { Sent = 1 }, PasteOutcome.InputBlocked, "Partial input is reported and never retried");
        Scenario(new Fake(), PasteOutcome.Requested, "A stable target gets exactly one paste request");
        foreach (var allowedReads in new[] { 0, 1 })
        {
            var platform = new Fake();
            using var service = new DesktopPaste(platform);
            var reads = 0;
            var result = service.Paste(target, () => reads++ < allowedReads).GetAwaiter().GetResult();
            check(result == PasteOutcome.ClipboardChanged && platform.Sends == 0,
                $"Clipboard changes before check {allowedReads + 1} suppress all injected input");
        }
        check(NativePastePlatform.KeysToRelease(0).Length == 0 &&
            NativePastePlatform.KeysToRelease(1).SequenceEqual(new ushort[] { 0x11 }) &&
            NativePastePlatform.KeysToRelease(2).SequenceEqual(new ushort[] { 0x56, 0x11 }) &&
            NativePastePlatform.KeysToRelease(3).SequenceEqual(new ushort[] { 0x11 }) &&
            NativePastePlatform.KeysToRelease(4).Length == 0 &&
            NativePastePlatform.KeysToRelease(5).Length == 0,
            "Partial paste key release undoes only still-depressed keys without duplicate V-up on sent=3");
        VirtualFileRollbackCheck(check);
    }
    private static void VirtualFileRollbackCheck(Action<bool, string> check)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "clipdrop-vfr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            const int descriptorSize = 592;
            var payload = new byte[4 + 2 * descriptorSize];
            BitConverter.TryWriteBytes(payload.AsSpan(0, 4), 2u);
            var first = System.Text.Encoding.Unicode.GetBytes("first.txt\0");
            var second = System.Text.Encoding.Unicode.GetBytes("second.txt\0");
            Array.Copy(first, 0, payload, 4 + 72, first.Length);
            Array.Copy(second, 0, payload, 4 + descriptorSize + 72, second.Length);
            var descriptor = new TrackingStream(payload);
            var fake = new FailingVirtualDataObject(descriptor);
            var failed = false;
            try { VirtualFileReader.Read(fake, tempRoot); }
            catch (InvalidDataException) { failed = true; }
            check(failed && descriptor.Disposed && Directory.GetFiles(tempRoot).Length == 0,
                "VirtualFileReader disposes descriptor streams and deletes partial files on mid-batch failure");

            // FD_FILESIZE is logical length, whereas GlobalSize can include padding.
            BitConverter.TryWriteBytes(payload.AsSpan(0, 4), 1u);
            BitConverter.TryWriteBytes(payload.AsSpan(4, 4), 0x40u);
            BitConverter.TryWriteBytes(payload.AsSpan(4 + 68, 4), 3u);
            var title = "Пример 👋.txt";
            var unicode = System.Text.Encoding.Unicode.GetBytes(@"..\folder\" + title + "\0");
            unicode.CopyTo(payload, 4 + 72);
            var one = VirtualFileReader.Read(new FailingVirtualDataObject(new TrackingStream(payload)), tempRoot).Single();
            check(one.OwnedAsset && one.Title == title && Path.GetDirectoryName(one.FilePath) == tempRoot &&
                File.ReadAllBytes(one.FilePath!).SequenceEqual(new byte[] { 1, 2, 3 }),
                "Virtual files keep the Unicode basename, ignore traversal and exclude HGLOBAL padding");
            BitConverter.TryWriteBytes(payload.AsSpan(4 + 68, 4), 1024u);
            failed = false;
            try { VirtualFileReader.Read(new FailingVirtualDataObject(new TrackingStream(payload)), tempRoot); }
            catch (InvalidDataException) { failed = true; }
            check(failed && Directory.GetFiles(tempRoot).Length == 1 && File.Exists(one.FilePath),
                "A truncated second transfer rolls back its own output and preserves the earlier virtual file");
        }
        finally { try { Directory.Delete(tempRoot, true); } catch (IOException) { } }
    }
    private sealed class TrackingStream : MemoryStream
    {
        public bool Disposed { get; private set; }
        public TrackingStream(byte[] buffer) : base(buffer) { }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }
    private sealed class FailingVirtualDataObject : System.Windows.IDataObject, System.Runtime.InteropServices.ComTypes.IDataObject
    {
        private readonly Stream _descriptor;
        public FailingVirtualDataObject(Stream descriptor) { _descriptor = descriptor; }
        public object? GetData(string format) => format == "FileGroupDescriptorW" ? _descriptor : null;
        public object? GetData(Type format) => null;
        public object? GetData(string format, bool autoConvert) => GetData(format);
        public bool GetDataPresent(string format) => format == "FileGroupDescriptorW";
        public bool GetDataPresent(Type format) => false;
        public bool GetDataPresent(string format, bool autoConvert) => GetDataPresent(format);
        public string[] GetFormats() => new[] { "FileGroupDescriptorW" };
        public string[] GetFormats(bool autoConvert) => GetFormats();
        public void SetData(object data) { }
        public void SetData(string format, object data) { }
        public void SetData(Type format, object data) { }
        public void SetData(string format, object data, bool autoConvert) { }
        void System.Runtime.InteropServices.ComTypes.IDataObject.GetData(ref FORMATETC format, out STGMEDIUM medium)
        {
            if (format.lindex == 0)
            {
                var content = new byte[] { 1, 2, 3, 4 };
                var handle = Marshal.AllocHGlobal(content.Length);
                Marshal.Copy(content, 0, handle, content.Length);
                medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = handle };
                return;
            }
            medium = new STGMEDIUM { tymed = TYMED.TYMED_NULL };
        }
        void System.Runtime.InteropServices.ComTypes.IDataObject.GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new NotImplementedException();
        int System.Runtime.InteropServices.ComTypes.IDataObject.QueryGetData(ref FORMATETC format) => 0;
        int System.Runtime.InteropServices.ComTypes.IDataObject.GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) { formatOut = default; return 0; }
        void System.Runtime.InteropServices.ComTypes.IDataObject.SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => throw new NotImplementedException();
        IEnumFORMATETC System.Runtime.InteropServices.ComTypes.IDataObject.EnumFormatEtc(DATADIR direction) => throw new NotImplementedException();
        int System.Runtime.InteropServices.ComTypes.IDataObject.DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection) { connection = 0; return 0; }
        void System.Runtime.InteropServices.ComTypes.IDataObject.DUnadvise(int connection) { }
        int System.Runtime.InteropServices.ComTypes.IDataObject.EnumDAdvise(out IEnumSTATDATA? enumAdvise) { enumAdvise = null; return 0; }
    }
    private sealed class Fake : IPastePlatform
    {
        public bool Available = true;
        public uint Sent = 4;
        public int Sends;
        public bool Valid(PasteTarget target) => Available;
        public bool OwnWindow(IntPtr window) => false;
        public IntPtr Foreground { get; set; } = new IntPtr(1);
        public bool KeysHeld => false;
        public void Focus(PasteTarget target) { }
        public uint SendPaste(PasteTarget target) { Sends++; return Sent; }
        public void ReleaseInjectedKeys(uint sent) { }
    }
}
