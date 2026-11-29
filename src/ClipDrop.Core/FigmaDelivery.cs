using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClipDrop.Core;

public static class FigmaDelivery
{
    public const int MaximumImages = 20;
    public const int MaximumImageBytes = 20 * 1024 * 1024;
    public const int MaximumSide = 4096;
    private const int MaximumReplyBytes = 1024 * 1024;
    private static readonly Version MinimumVersion = new(1, 3, 1);

    public sealed record LocalImage(string Path, string Title);
    public sealed record Image(byte[] Bytes, string Mime, int Width, int Height, string Mode);
    public sealed record Result(string Destination, int Inserted, int Queued, int Failed, int Skipped, int Unconfirmed, int NotSent, string? Problem);
    public delegate Task<JsonElement> Rpc(string type, object data, CancellationToken cancellation);

    public static async Task<JsonElement> Call(Stream input, Stream output, string type, object data, CancellationToken stop)
    {
        var requestId = Guid.NewGuid().ToString("N");
        var request = JsonSerializer.SerializeToUtf8Bytes(new { requestId, type, data });
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, request.Length);
        await input.WriteAsync(header, stop).ConfigureAwait(false);
        await input.WriteAsync(request, stop).ConfigureAwait(false);
        await input.FlushAsync(stop).ConfigureAwait(false);
        await output.ReadExactlyAsync(header, stop).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaximumReplyBytes) throw new InvalidDataException("Invalid Figma helper response length.");
        var reply = new byte[length];
        await output.ReadExactlyAsync(reply, stop).ConfigureAwait(false);

        using var json = JsonDocument.Parse(reply);
        var root = json.RootElement;
        if (Text(root, "requestId") != requestId || !root.TryGetProperty("ok", out var ok))
            throw new InvalidDataException("Unexpected Figma helper response.");
        if (ok.ValueKind == JsonValueKind.False) throw new Rejected();
        if (ok.ValueKind != JsonValueKind.True || !root.TryGetProperty("data", out var response) || response.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Incomplete Figma helper response.");
        return response.Clone();
    }

    public static async Task<Result> Send(IReadOnlyList<LocalImage> files, Func<string, Image> prepare,
        Rpc call, Action<int> queued, TimeSpan confirmationWindow, CancellationToken stop)
    {
        if (files.Count is < 1 or > MaximumImages) throw new ArgumentOutOfRangeException(nameof(files));
        var status = await call("status", new { }, stop).ConfigureAwait(false);
        if (!Version.TryParse(Text(status, "version"), out var version) || version.Major != 1 || version < MinimumVersion)
            return new("", 0, 0, 0, 0, 0, 0, "Update Send to Figma to a compatible 1.x release (1.3.1 or later).");
        var target = Text(status, "targetId");
        var destination = Text(status, "targetLabel");
        if (destination.Length == 0) destination = "Figma";
        if (Flag(status, "paused"))
            return new("", 0, 0, 0, 0, 0, 0, "Resume sending in Send to Figma.");
        if (target.Length == 0 || !Array(status, "receivers").Any(r => Text(r, "targetId") == target && Flag(r, "connected")))
            return new("", 0, 0, 0, 0, 0, 0, "Open the Send to Figma receiver in the destination file and connect a collection.");

        var jobs = new Dictionary<string, string>(StringComparer.Ordinal);
        var failed = 0;
        var skipped = 0;
        var uncertain = 0;
        var connectionBroken = false;
        string? problem = null;
        foreach (var file in files)
        {
            stop.ThrowIfCancellationRequested();
            Image image;
            try { image = prepare(file.Path); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FormatException or OverflowException)
            { skipped++; continue; }

            var id = Guid.NewGuid().ToString("N");
            var sending = false;
            try
            {
                // The existing receiver snapshots its default destination on reserve.
                // Compare the reserved destination before any image bytes leave ClipDrop.
                var reserved = await call("reserve", new { id, title = file.Title, captureMode = image.Mode }, stop).ConfigureAwait(false);
                if (Text(reserved, "id") != id || Text(reserved, "status") != "capturing")
                    throw new InvalidDataException("Unexpected Figma reservation.");
                if (Text(reserved, "targetId") != target)
                {
                    try { await call("cancel", new { id }, stop).ConfigureAwait(false); }
                    catch (Exception ex) when (!stop.IsCancellationRequested && (ex is Rejected || ConnectionError(ex)))
                    { connectionBroken = ex is not Rejected; }
                    problem = "The Figma destination changed. Select the intended collection before sending again.";
                    break;
                }

                sending = true;
                var uploaded = await call("upload", new { id, data = image.Bytes, mime = image.Mime,
                    width = image.Width, height = image.Height, captureMode = image.Mode }, stop).ConfigureAwait(false);
                var state = Text(uploaded, "status");
                if (Text(uploaded, "id") != id || Text(uploaded, "targetId") != target || state is not ("ready" or "inflight" or "done"))
                    throw new InvalidDataException("Unexpected Figma upload response.");
                jobs.Add(id, state);
            }
            catch (Rejected)
            {
                // The helper also returns ok:false for a transport failure after submission.
                // Keep the operation intact and let the queue resolve the outcome.
                uncertain = sending ? 1 : 0;
                failed = sending ? 0 : 1;
                problem = sending
                    ? "Upload unconfirmed. Check the Send to Figma queue before trying again."
                    : "The helper rejected the reservation. Check its queue and available space.";
                break;
            }
            catch (Exception ex) when (!stop.IsCancellationRequested && ConnectionError(ex))
            {
                connectionBroken = true;
                uncertain = sending ? 1 : 0;
                problem = "Connection lost. Check the Send to Figma queue before trying again.";
                break;
            }
        }

        if (jobs.Count > 0 && !connectionBroken)
        {
            queued(jobs.Count);
            using var confirmation = CancellationTokenSource.CreateLinkedTokenSource(stop);
            confirmation.CancelAfter(confirmationWindow);
            while (jobs.Values.Any(s => s is "ready" or "inflight") && !confirmation.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(450, confirmation.Token).ConfigureAwait(false);
                    status = await call("status", new { }, confirmation.Token).ConfigureAwait(false);
                    foreach (var job in Array(status, "jobs"))
                    {
                        var id = Text(job, "id");
                        if (Text(job, "targetId") != target || !jobs.ContainsKey(id)) continue;
                        var state = Text(job, "status");
                        if (state is "done" or "failed" or "cancelled") jobs[id] = state;
                    }
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested && confirmation.IsCancellationRequested) { break; }
                catch (Exception ex) when (!stop.IsCancellationRequested && ConnectionError(ex)) { break; }
            }
        }
        stop.ThrowIfCancellationRequested();
        return new(destination, jobs.Values.Count(s => s == "done"), jobs.Values.Count(s => s is "ready" or "inflight"),
            failed + jobs.Values.Count(s => s is "failed" or "cancelled"), skipped, uncertain, files.Count - jobs.Count - failed - skipped - uncertain, problem);
    }

    private static bool ConnectionError(Exception ex) => ex is IOException or InvalidDataException or JsonException or OperationCanceledException;
    private static string Text(JsonElement source, string key) =>
        source.ValueKind == JsonValueKind.Object && source.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";
    private static bool Flag(JsonElement source, string key) =>
        source.ValueKind == JsonValueKind.Object && source.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
    private static IEnumerable<JsonElement> Array(JsonElement source, string key) =>
        source.ValueKind == JsonValueKind.Object && source.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray() : [];

    public sealed class Rejected() : IOException("Send to Figma rejected the request.");
}
