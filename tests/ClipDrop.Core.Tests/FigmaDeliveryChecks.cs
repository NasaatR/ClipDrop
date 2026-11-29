using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClipDrop.Core;

internal static class FigmaDeliveryChecks
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static FigmaDelivery.Image Prepare(string path) =>
        path == "missing.png" ? throw new InvalidDataException() : new([1, 2, 3], "image/png", 80, 40, "original");

    public static async Task Run(Action<bool, string> check)
    {
        FigmaDelivery.LocalImage[] selection = [new("one.png", "One"), new("missing.png", "Missing"), new("two.png", "Two")];
        var jobs = new List<string>();
        var titles = new List<string>();
        var calls = new List<string>();
        var statuses = 0;
        var queued = 0;
        async Task<JsonElement> Call(string type, object data, CancellationToken stop)
        {
            calls.Add(type);
            if (type == "status")
            {
                return Json(new { version = "1.3.1", targetId = "collection1", targetLabel = "References",
                    receivers = new[] { new { targetId = "collection1", connected = true } },
                    jobs = statuses++ == 0 ? [] : new[] {
                        new { id = jobs[0], targetId = "collection1", status = "done" },
                        new { id = jobs[1], targetId = "different", status = "done" } } });
            }
            var args = Json(data);
            var id = args.GetProperty("id").GetString()!;
            if (type == "reserve")
            {
                jobs.Add(id);
                titles.Add(args.GetProperty("title").GetString()!);
                return Json(new { id, targetId = "collection1", status = "capturing" });
            }
            check(type == "upload" && args.GetProperty("data").GetString() == "AQID" && args.GetProperty("width").GetInt32() == 80 &&
                !args.TryGetProperty("path", out _) && !args.TryGetProperty("pageUrl", out _),
                "Figma sends chosen bytes and dimensions without local paths or web metadata");
            await Task.Yield();
            return Json(new { id, targetId = "collection1", status = "ready" });
        }

        var result = await FigmaDelivery.Send(selection, Prepare, Call, count => queued = count,
            TimeSpan.FromMilliseconds(800), CancellationToken.None);
        check(titles.SequenceEqual(new[] { "One", "Two" }) && calls.Take(5).SequenceEqual(new[] { "status", "reserve", "upload", "reserve", "upload" }),
            "Figma reserves in selection order and skips an unreadable image");
        check(result is { Destination: "References", Inserted: 1, Queued: 1, Failed: 0, Skipped: 1, Unconfirmed: 0, NotSent: 0 } && queued == 2,
            "Only a matching destination and job acknowledgement counts as inserted");

        calls.Clear();
        Task<JsonElement> Changed(string type, object data, CancellationToken stop)
        {
            calls.Add(type);
            return Task.FromResult(type switch
            {
                "status" => Json(new { version = "1.3.1", targetId = "collection1",
                    receivers = new[] { new { targetId = "collection1", connected = true } } }),
                "reserve" => Json(new { id = Json(data).GetProperty("id").GetString(), targetId = "changed", status = "capturing" }),
                "cancel" => Json(new { }),
                _ => throw new InvalidOperationException("A changed destination received an upload.")
            });
        }
        result = await FigmaDelivery.Send(selection, Prepare, Changed, _ => throw new Exception(),
            TimeSpan.Zero, CancellationToken.None);
        check(result.Inserted == 0 && result.NotSent == 3 && calls.SequenceEqual(new[] { "status", "reserve", "cancel" }),
            "A destination change cancels the empty reservation before uploading");

        var prepares = 0;
        result = await FigmaDelivery.Send(selection, path => { prepares++; return Prepare(path); },
            (_, _, _) => Task.FromResult(Json(new { version = "1.3.1", targetId = "offline", receivers = Array.Empty<object>() })),
            _ => throw new Exception(), TimeSpan.Zero, CancellationToken.None);
        check(prepares == 0 && result.Problem?.Contains("receiver", StringComparison.Ordinal) == true,
            "A disconnected Figma destination does not read any source files");

        foreach (var error in new Exception[] { new EndOfStreamException(), new FigmaDelivery.Rejected(), new InvalidDataException() })
        {
            calls.Clear();
            Task<JsonElement> Uncertain(string type, object data, CancellationToken stop)
            {
                if (type == "upload") { calls.Add(type); throw error; }
                if (type == "reserve")
                {
                    calls.Add(type);
                    return Task.FromResult(Json(new { id = Json(data).GetProperty("id").GetString(), targetId = "collection1", status = "capturing" }));
                }
                return Changed(type, data, stop);
            }
            result = await FigmaDelivery.Send(selection, Prepare, Uncertain, _ => throw new Exception(),
                TimeSpan.Zero, CancellationToken.None);
            check(result.Unconfirmed == 1 && result.NotSent == 2 && calls.SequenceEqual(new[] { "status", "reserve", "upload" }),
                "Uncertain upload stops without replay or cancellation: " + error.GetType().Name);
        }

        using var invalidInput = new MemoryStream();
        using var invalidOutput = new MemoryStream(new byte[] { 0, 0, 16, 1 });
        try
        {
            await FigmaDelivery.Call(invalidInput, invalidOutput, "status", new { }, CancellationToken.None);
            throw new Exception("Oversized reply accepted.");
        }
        catch (InvalidDataException)
        {
            var bytes = invalidInput.ToArray();
            var request = JsonDocument.Parse(bytes.AsMemory(4));
            using (request)
                check(BinaryPrimitives.ReadInt32LittleEndian(bytes) == bytes.Length - 4 &&
                    request.RootElement.GetProperty("type").GetString() == "status",
                    "Native messaging frames are little-endian and oversized replies are rejected before allocation");
        }
    }
}
