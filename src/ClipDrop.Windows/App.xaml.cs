using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ClipDrop.Core;
using ClipDrop.Windows.Services;
namespace ClipDrop.Windows;
public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private EventWaitHandle? _wake;
    private EventWaitHandle? _quitSignal;
    private CancellationTokenSource? _stop;
    private Task? _listener;
    private DesktopIntegration? _desktop;
    internal DesktopIntegration? DesktopCommands => _desktop;
    private DesktopPaste? _paste;
    private ShelfSession? _session;
    private DockCoordinator? _docks;
    private ShareXMonitor? _sharex;
    public bool IsQuitting { get; private set; }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Array.IndexOf(e.Args, "--import-sharex") >= 0)
        { Shutdown(ShareXIntake.Receive(e.Args)); return; }
        _mutex = new Mutex(false, "Local\\NasaatR.ClipDrop");
        try { _ownsMutex = _mutex.WaitOne(0); } catch (AbandonedMutexException) { _ownsMutex = true; }
        _wake = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\NasaatR.ClipDrop.Show");
        _quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\NasaatR.ClipDrop.Quit");
        if (!_ownsMutex) { if (Array.IndexOf(e.Args, "--quit") >= 0) _quitSignal.Set(); else if (Array.IndexOf(e.Args, "--background") < 0 && Array.IndexOf(e.Args, "--sharex-background") < 0) _wake.Set(); Shutdown(); return; }
        if (Array.IndexOf(e.Args, "--quit") >= 0) { Shutdown(); return; }
        var store = new StateStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NasaatR", "ClipDrop"));
        try
        {
            var state = store.Load();
            SystemParameters.StaticPropertyChanged += SystemPreferenceChanged;
            _paste = new DesktopPaste();
            _session = new ShelfSession(store, state) { Paster = _paste };
            var library = new MainWindow(_session);
            var explicitShow = Array.IndexOf(e.Args, "--show") >= 0;
            _docks = new DockCoordinator(_session, library,
                !explicitShow && (state.Settings.StartHidden || Array.IndexOf(e.Args, "--background") >= 0 || Array.IndexOf(e.Args, "--sharex-background") >= 0));
            MainWindow = library;
            _sharex = new ShareXMonitor(_session);
            _session.QuitRequested += () => {
                if (!_session.TrySave()) { library.ShowShelf(); return; }
                IsQuitting = true; Shutdown();
            };
            _desktop = new DesktopIntegration(_docks.ToggleTarget, _docks.ShowTarget, _docks.ShowLibrary, _session.SaveClipboard, library.OpenSettings, _session.RequestQuit, _docks.ShowAll, _docks.HideAll, _docks.ToggleAll, _docks.OpenDownloads, _docks.ShowForShake);
            if (explicitShow) Dispatcher.BeginInvoke(new Action(_docks.ShowTarget), System.Windows.Threading.DispatcherPriority.Loaded);
            _desktop.ConfigureShake(state.Settings);
            _session.Changed += () => _desktop.ConfigureShake(state.Settings);
            if (!_desktop.HotkeyAvailable || !_desktop.LibraryHotkeyAvailable) _session.Notify("A shortcut is in use. Open dock or Library from the tray.");
            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            var wake = _wake; var quitSignal = _quitSignal;
            _listener = Task.Run(() => {
                while (true)
                {
                    var command = WaitHandle.WaitAny(new WaitHandle[] { wake, quitSignal, token.WaitHandle });
                    if (command == 0) Dispatcher.BeginInvoke(new Action(_docks.ShowTarget));
                    else if (command == 1) Dispatcher.BeginInvoke(new Action(_session.RequestQuit));
                    else break;
                }
            });
            DispatcherUnhandledException += (_, args) => {
                _session.Diagnostics.Record("Unhandled application error", args.Exception);
                MessageBox.Show("ClipDrop encountered an unexpected error. Saved data is preserved. Reopen ClipDrop and copy diagnostics from Settings if the problem continues.", "ClipDrop");
                args.Handled = true; IsQuitting = true; Shutdown(1);
            };
            SessionEnding += (_, _) => _session.TrySave();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            if (Array.IndexOf(e.Args, "--check-startup") < 0) MessageBox.Show("ClipDrop could not open. No saved library has been overwritten.\n\n" + ex.Message, "ClipDrop — Recovery", MessageBoxButton.OK, MessageBoxImage.Error);
            IsQuitting = true; Shutdown(1);
        }
    }
    private void SystemPreferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SystemParameters.ClientAreaAnimation) || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() => { if (!Motion.Allowed) Motion.StopAnimations(); }));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= SystemPreferenceChanged;
        _stop?.Cancel();
        try { _listener?.Wait(500); } catch { }
        _sharex?.Dispose(); _desktop?.Dispose(); _docks?.Dispose(); _paste?.Dispose(); _session?.Dispose();
        _stop?.Dispose(); _wake?.Dispose(); _quitSignal?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex(); _mutex?.Dispose();
        base.OnExit(e);
    }
}
