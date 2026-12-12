using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

// Win32 callbacks only enqueue sequence numbers. All OLE access stays on the
// owning dispatcher, after a local clipboard write can mark its own sequence.
public sealed class ClipboardHistoryMonitor : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    private readonly HwndSource _window;
    private readonly DispatcherTimer _delay = new(DispatcherPriority.Input);
    private readonly ClipboardCaptureSchedule _schedule = new();
    private readonly Func<bool> _capture;
    private readonly Action<int>? _missed;
    private int _reported;
    private bool _disposed, _running, _posted;
    public ClipboardHistoryMonitor(Func<bool> capture, Action<int>? missed = null)
    {
        _capture = capture;
        _missed = missed;
        _window = new HwndSource(new HwndSourceParameters("ClipDrop history listener") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
        _window.AddHook(Message);
        if (!AddClipboardFormatListener(_window.Handle))
        { var error = Marshal.GetLastWin32Error(); _window.Dispose(); throw new Win32Exception(error); }
        _delay.Tick += Retry;
    }
    private IntPtr Message(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (!_disposed && message == 0x031D && _schedule.Observe(NativeClipboard.GetClipboardSequenceNumber()))
        {
            _delay.Stop();
            Post();
        }
        return IntPtr.Zero;
    }
    private void Post()
    {
        if (_posted || _running || _disposed) return;
        _posted = true;
        _window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Capture));
    }
    private void Retry(object? sender, EventArgs e) { _delay.Stop(); Post(); }
    private void Capture()
    {
        _posted = false;
        if (_disposed || _schedule.Begin() is not uint expected) return;
        _running = true;
        var done = false;
        try
        {
            var current = NativeClipboard.GetClipboardSequenceNumber();
            if (current != 0 && expected != 0 && current != expected) _schedule.Observe(current);
            else done = current != 0 && _capture();
        }
        finally
        {
            var delay = _schedule.Finish(done);
            _running = false;
            if (!_disposed)
            {
                if (delay is 0) Post();
                else if (delay is > 0) { _delay.Interval = TimeSpan.FromMilliseconds(delay.Value); _delay.Start(); }
                if (_reported != _schedule.Missed) _missed?.Invoke(_reported = _schedule.Missed);
            }
        }
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true; _delay.Stop(); _delay.Tick -= Retry;
        RemoveClipboardFormatListener(_window.Handle); _window.RemoveHook(Message); _window.Dispose();
    }
}
