using System;
using System.Runtime.InteropServices;
using System.Windows;
using ClipDrop.Core;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ClipDrop.Windows.Services;

public sealed class DesktopIntegration : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out PointNative point);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd, System.Text.StringBuilder name, int count);
    [DllImport("Shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("Shcore.dll")] private static extern int GetScaleFactorForMonitor(IntPtr monitor, out int scale);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(PointNative point, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RectNative rect);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong32(IntPtr hwnd, int index);
    private static long GetWindowStyle(IntPtr hwnd) => (IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, -16) : new IntPtr(GetWindowLong32(hwnd, -16))).ToInt64();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RectNative rect, int size);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const int DwmwaExtendedFrameBounds = 9;
    internal const int QunsBusy = 2;
    internal const int QunsRunningD3dFullScreen = 3;
    internal const int QunsAcceptsNotifications = 5;
    [StructLayout(LayoutKind.Sequential)] private struct PointNative { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RectNative { public int Left; public int Top; public int Right; public int Bottom; }
    private readonly HwndSource? _source;
    private readonly Forms.NotifyIcon? _tray;
    private readonly System.Drawing.Icon? _icon;
    private readonly DispatcherTimer? _shake;
    private readonly Action _show;
    private bool _disposed;
    private ShakeDetector _detector = new();
    private Action<bool>? _testResult;
    private long _testDeadline;
    private string _shakeTrigger = "Pointer";
    private double _sensitivity = 50;
    private bool _ignoreFullscreen = true;
    private IntPtr _lastMonitor, _lastForeground;
    private long _nextScaleCheck, _nextFullscreenCheck;
    private double _monitorScale = 1;
    private bool _fullscreen;
    public bool HotkeyAvailable { get; }
    public bool LibraryHotkeyAvailable { get; }
    private bool _shakeEnabled;
    public bool ShakeEnabled
    {
        get => _shakeEnabled;
        set { if (_shakeEnabled == value) return; _shakeEnabled = value; _detector.ResetMovement(); if (value || _testResult is not null) _shake?.Start(); else _shake?.Stop(); }
    }

    public DesktopIntegration(Action toggle, Action show, Action library, Action save, Action settings, Action quit, Action showAll, Action hideAll, Action? trayToggle = null, Action? downloads = null, Action? shakeShow = null)
    {
        _show = shakeShow ?? show;
        Toggle = toggle;
        Library = library;
        try
        {
            _source = new HwndSource(new HwndSourceParameters("ClipDrop commands") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            _source.AddHook(Hook);
            HotkeyAvailable = RegisterHotKey(_source.Handle, 1, 0x0002 | 0x0001 | 0x4000, 0x20);
            LibraryHotkeyAvailable = RegisterHotKey(_source.Handle, 2, 0x0002 | 0x0001 | 0x4000, 0x4C);
            using (var stream = Application.GetResourceStream(new Uri("pack://application:,,,/ClipDrop;component/Assets/ClipDrop.ico")).Stream)
            using (var original = new System.Drawing.Icon(stream)) _icon = (System.Drawing.Icon)original.Clone();
            _tray = new Forms.NotifyIcon { Text = "ClipDrop · click to show / hide docks", Icon = _icon, Visible = true };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Show dock here", null, (_, _) => show());
            menu.Items.Add("Show all docks", null, (_, _) => showAll());
            menu.Items.Add("Hide all docks", null, (_, _) => hideAll());
            menu.Items.Add("Library", null, (_, _) => library());
            if (downloads is not null) menu.Items.Add("Downloads", null, (_, _) => downloads());
            menu.Items.Add("Save clipboard", null, (_, _) => save());
            menu.Items.Add("Settings", null, (_, _) => settings());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit ClipDrop", null, (_, _) => quit());
            _tray.ContextMenuStrip = menu;
            _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) (trayToggle ?? toggle)(); };
            // Mouse movement can starve Background work for longer than an entire shake stroke.
            _shake = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
            _shake.Tick += (_, _) => Tick();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private Action Toggle { get; }
    private Action Library { get; }
    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
    {
        if (message == 0x0312) { if (wparam.ToInt32() == 1) { Toggle(); handled = true; } else if (wparam.ToInt32() == 2) { Library(); handled = true; } }
        return IntPtr.Zero;
    }

    public void ConfigureShake(ShelfSettings settings)
    {
        if (_shakeTrigger != settings.ShakeTrigger || _sensitivity != settings.ShakeSensitivity || _ignoreFullscreen != settings.ShakeIgnoreFullscreen) _detector.ResetMovement();
        _shakeTrigger = settings.ShakeTrigger; _sensitivity = settings.ShakeSensitivity; _ignoreFullscreen = settings.ShakeIgnoreFullscreen;
        ShakeEnabled = settings.ShakeToShow;
    }
    public void TestShake(Action<bool> result)
    {
        CancelShakeTest();
        _detector = new ShakeDetector();
        _testResult = result;
        _testDeadline = Environment.TickCount64 + 6000;
        _shake?.Start();
    }

    public void CancelShakeTest()
    {
        if (_testResult is null) return;
        _testResult = null;
        _detector.ResetMovement();
        if (!ShakeEnabled) _shake?.Stop();
    }

    private void FinishShakeTest(bool recognized)
    {
        var result = _testResult;
        _testResult = null;
        if (!recognized) _detector.ResetMovement();
        if (!ShakeEnabled) _shake?.Stop();
        result?.Invoke(recognized);
    }
    private void Tick()
    {
        var now = Environment.TickCount64;
        if (_testResult is not null && now >= _testDeadline) { FinishShakeTest(false); return; }
        if ((!ShakeEnabled && _testResult is null) || !GetCursorPos(out var point)) { _detector.ResetMovement(); return; }
        var monitor = MonitorFromPoint(point, 2);
        if (monitor != _lastMonitor) { _lastMonitor = monitor; _nextScaleCheck = 0; _detector.ResetMovement(); }
        if (now >= _nextScaleCheck)
        {
            if (GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0 && dpiX is >= 96 and <= 480)
                _monitorScale = dpiX / 96d;
            else
            {
                GetScaleFactorForMonitor(monitor, out var percent);
                _monitorScale = percent is >= 100 and <= 500 ? percent / 100d : 1;
            }
            _nextScaleCheck = now + 1000;
        }
        var foreground = _ignoreFullscreen ? GetForegroundWindow() : IntPtr.Zero;
        if (_ignoreFullscreen && (foreground != _lastForeground || now >= _nextFullscreenCheck))
        { _lastForeground = foreground; _fullscreen = ForegroundIsFullscreen(foreground); _nextFullscreenCheck = now + 200; }
        var leftDown = (GetAsyncKeyState(1) & 0x8000) != 0;
        var buttonMatches = _shakeTrigger == "Drag" ? leftDown : !leftDown;
        var eligible = buttonMatches && (GetAsyncKeyState(2) & 0x8000) == 0 && (GetAsyncKeyState(4) & 0x8000) == 0 &&
            System.Windows.Input.Mouse.Captured is not Views.ScrubSlider && (!_ignoreFullscreen || !_fullscreen);
        if (!_detector.Push(point.X, point.Y, now, ShakeDetector.StrokeDistance(_sensitivity) * _monitorScale, eligible)) return;
        if (_testResult is not null) FinishShakeTest(true);
        else _show();
    }

    internal static bool IsFullscreenState(bool isZoomed, long style, int left, int top, int right, int bottom, System.Drawing.Rectangle screenBounds, int notificationState)
    {
        if (notificationState == QunsRunningD3dFullScreen) return true;
        // Normal desktop windows (including Chromium/Electron/Figma maximized windows)
        // retain WS_CAPTION (WS_BORDER | WS_DLGFRAME) and/or WS_THICKFRAME. On a
        // secondary monitor without a taskbar (or auto-hide taskbar), their bounds equal
        // Screen.Bounds even though they are normal maximized windows, not fullscreen.
        var hasWindowChrome = (style & WsCaption) == WsCaption || (style & WsThickFrame) != 0;
        if (hasWindowChrome && isZoomed) return false;
        if (!hasWindowChrome && notificationState == QunsBusy) return true;
        return !hasWindowChrome &&
            left <= screenBounds.Left && top <= screenBounds.Top &&
            right >= screenBounds.Right && bottom >= screenBounds.Bottom;
    }

    internal static bool IsFullscreenHandle(IntPtr hwnd) => ForegroundIsFullscreen(hwnd);

    private static bool ForegroundIsFullscreen(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() || hwnd == GetDesktopWindow()) return false;
        var name = new System.Text.StringBuilder(32);
        if (GetClassNameW(hwnd, name, name.Capacity) > 0 && name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var rect, Marshal.SizeOf<RectNative>()) != 0 && !GetWindowRect(hwnd, out rect))
            return false;
        var style = GetWindowStyle(hwnd);
        var zoomed = IsZoomed(hwnd);
        var notificationState = SHQueryUserNotificationState(out var quns) == 0 ? quns : QunsAcceptsNotifications;
        var screen = Forms.Screen.FromHandle(hwnd).Bounds;
        return IsFullscreenState(zoomed, style, rect.Left, rect.Top, rect.Right, rect.Bottom, screen, notificationState);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _testResult = null;
        _shake?.Stop();
        if (_source is not null)
        {
            if (_source.Handle != IntPtr.Zero)
            {
                UnregisterHotKey(_source.Handle, 1);
                UnregisterHotKey(_source.Handle, 2);
            }
            _source.RemoveHook(Hook);
        }
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
        }
        _icon?.Dispose();
        _source?.Dispose();
    }
}
