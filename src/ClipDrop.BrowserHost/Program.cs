using System;
using System.IO;
using System.Threading.Tasks;
using System.Text.Json;
using System.Threading;
using ClipDrop.Core;

// Chrome launches this small GUI-subsystem host with inherited binary pipes.
// No WPF, console allocation, single-instance wake, network or executable paths
// from the request. Nothing except framed JSON is written to stdout.
if (args.Length == 0 || args[0] != BrowserDownloads.Origin) return 2;
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
try
{
    var stdin = Console.OpenStandardInput(); // process-owned; do not block Dispose on a stalled read
    // Console streams can block synchronously inside ReadAsync. Bound the
    // caller's wait even if a truncated sender holds its pipe open.
    var bytes = await Task.Run(() => BrowserDownloads.ReadFrame(stdin, timeout.Token))
        .WaitAsync(timeout.Token);
    var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (!Path.IsPathFullyQualified(root)) throw new IOException("Local app data unavailable.");
    var folder = Path.Combine(root, "NasaatR", "ClipDrop", "browser-downloads");
    var changed = BrowserDownloads.SaveFromChrome(folder, bytes);
    var reply = JsonSerializer.SerializeToUtf8Bytes(new { ok = true, changed });
    using var stdout = Console.OpenStandardOutput();
    await BrowserDownloads.WriteFrame(stdout, reply, timeout.Token);
    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or OperationCanceledException)
{
    try
    {
        using var replyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var stdout = Console.OpenStandardOutput();
        await BrowserDownloads.WriteFrame(stdout, JsonSerializer.SerializeToUtf8Bytes(new { ok = false, error = "Downloads could not be saved. Reconnect ClipDrop and try again." }), replyTimeout.Token);
    }
    catch (Exception sendError) when (sendError is IOException or InvalidDataException or OperationCanceledException) { }
    return 1;
}
