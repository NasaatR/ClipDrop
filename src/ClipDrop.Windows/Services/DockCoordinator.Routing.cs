using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public sealed partial class DockCoordinator
{
    private RouteMonitor? _routing;
    internal string RoutingStatus { get; private set; } = "";
    internal event Action? RoutingChanged;

    private void ConfigureRouting(DownloadsFeed? sharedChrome)
    {
        var settings = _session.State.Settings;
        if (_routing is { } existing && existing.Matches(settings, sharedChrome)) return;
        _routing?.Dispose(); _routing = null;
        RoutingStatus = "";
        if (settings.RoutingSinceUtc is { } now && settings.SiteRoutes.Count > 0)
            _routing = new RouteMonitor(this, sharedChrome, settings.SiteRoutes.ToArray(), now);
        RoutingChanged?.Invoke();
    }

    // Only one monitor per app, even with mirrored download stacks. Reuse
    // the Chrome watcher when visible. An armed rule can run without a stack.
    private sealed class RouteMonitor : IDisposable
    {
        private readonly DockCoordinator _owner;
        private readonly DownloadsFeed _feed;
        private readonly bool _ownsFeed;
        private readonly CancellationTokenSource _stop = new();
        private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(4) };
        private readonly SiteRoute[] _rules;
        private readonly DateTimeOffset _since;
        private int _attempts;
        private string? _lastIssue;
        private bool _disposed, _running, _again;

        public RouteMonitor(DockCoordinator owner, DownloadsFeed? shared, SiteRoute[] rules, DateTimeOffset since)
        {
            _owner = owner; _rules = rules; _since = since;
            _ownsFeed = shared is null;
            _feed = shared ?? new DownloadsFeed(ChromeConnection.CatalogFolder, owner._library.Dispatcher, true);
            _feed.Refreshed += OnRefresh;
            _retry.Tick += (_, _) => { _retry.Stop(); Run(); };
            _feed.RequestRefresh();
        }

        public bool Matches(ShelfSettings settings, DownloadsFeed? shared) =>
            (_ownsFeed ? shared is null : ReferenceEquals(_feed, shared)) &&
            _since == settings.RoutingSinceUtc && _rules.SequenceEqual(settings.SiteRoutes);

        private void OnRefresh()
        {
            _retry.Stop();
            _attempts = 0;
            Run();
        }

        private async void Run()
        {
            if (_disposed) return;
            if (_running) { _again = true; return; }
            _running = true;
            var token = _stop.Token;
            var session = _owner._session;
            var root = session.Root;
            try
            {
                var (result, partial) = await Task.Run(() =>
                {
                    var candidates = BrowserDownloads.ReadCandidates(_feed.Folder, out var damaged, token);
                    return (RouteCopies.Process(root, _rules, _since, candidates, token), damaged);
                }, token);
                if (_disposed) return;
                if (result.Pending > 0) Failure($"{result.Pending} image copies pending · {result.FirstIssue}");
                else if (partial) Failure("Some Chrome data is unavailable");
                else if (result.Copied > 0 || _lastIssue != null)
                {
                    _lastIssue = null;
                    _owner.RoutingStatus = result.Copied switch
                    {
                        0 => "No pending copies",
                        1 => "Copied one image · original kept",
                        _ => $"Copied {result.Copied} images · originals kept"
                    };
                    _owner.RoutingChanged?.Invoke();
                    if (result.Copied > 0) session.SetStatus(_owner.RoutingStatus);
                }
            }
            catch (OperationCanceledException) when (_disposed) { }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!_disposed) Failure("Routing paused · check Chrome sync and local storage");
            }
            finally
            {
                _running = false;
                if (_disposed) _stop.Dispose();
                else if (_again) { _again = false; OnRefresh(); }
            }
        }

        private void Failure(string issue)
        {
            var retry = _attempts++ < 3;
            var message = issue + (retry ? " · retrying" : " · select Sync now in Chrome to retry");
            if (retry) _retry.Start();
            if (_owner.RoutingStatus == message) return;
            _owner.RoutingStatus = message;
            _owner.RoutingChanged?.Invoke();
            if (_lastIssue != issue)
            {
                _lastIssue = issue;
                _owner._session.Notify(message);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _retry.Stop(); _feed.Refreshed -= OnRefresh;
            if (_ownsFeed) _feed.Dispose();
            _stop.Cancel();
            if (!_running) _stop.Dispose();
        }
    }
}
