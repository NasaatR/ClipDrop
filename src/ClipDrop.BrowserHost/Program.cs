using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClipDrop.Core;

// One sendNativeMessage request per GUI-subsystem process. No console
// allocation, WPF wake, network access or executable paths from the request.
if (args.Length == 0 || args[0] != BrowserDownloads.Origin) return 2;

static byte[] Failure(string code, bool retryable, string error) =>
    JsonSerializer.SerializeToUtf8Bytes(new { ok = false, code, retryable, error });

static async Task<(int ExitCode, byte[] Body)> Receive()
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    try
    {
        var stdin = Console.OpenStandardInput(); // process-owned; avoid Dispose on a stalled read
        // Some console streams block synchronously inside ReadAsync.
        var bytes = await Task.Run(() => BrowserDownloads.ReadFrame(stdin, timeout.Token))
            .WaitAsync(timeout.Token);
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(root)) throw new IOException("Local app data unavailable.");
        var folder = Path.Combine(root, "NasaatR", "ClipDrop", "browser-downloads");
        var receipt = BrowserDownloads.CommitFromChrome(folder, bytes);
        if (receipt.Status == BrowserCommitStatus.ProfileLimit)
            return (1, Failure("profiles", false, "The Chrome profile limit was reached."));
        return (0, JsonSerializer.SerializeToUtf8Bytes(new
        {
            ok = true, changed = receipt.Changed, duplicate = receipt.Duplicate, revision = receipt.Revision
        }));
    }
    catch (BrowserCatalogBusyException)
    { return (1, Failure("busy", true, "ClipDrop is busy. Retry this snapshot.")); }
    catch (OperationCanceledException)
    { return (1, Failure("timeout", true, "The Chrome message timed out.")); }
    catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or JsonException)
    { return (1, Failure("invalid", false, "Invalid Chrome download snapshot.")); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    { return (1, Failure("io", true, "Downloads could not be saved. Reconnect ClipDrop and try again.")); }
}

// Never append a second frame to a partial reply. An interrupted write leaves
// Chrome free to retry the exact request and recover its acknowledgment.
var result = await Receive();
try
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
    var stdout = Console.OpenStandardOutput();
    await Task.Run(() => BrowserDownloads.WriteFrame(stdout, result.Body, timeout.Token))
        .WaitAsync(timeout.Token);
    return result.ExitCode;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
{ return 1; }
