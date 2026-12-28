using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Addon;

namespace GodotXaml.AddonChecks;

// The checks of how the preview server answers a render: the image is encoded by a worker while the pump stays free, one
// render at a time, and a reply and a connection's last good images are bounded (XscnPreviewServer).
public partial class Checks
{
    private const string PreviewReplyA = CasesPath + "reply_a.xscn";
    private const string PreviewReplyB = CasesPath + "reply_b.xscn";
    private const string PreviewReplyC = CasesPath + "reply_c.xscn";

    // Holds an encode until it is released, on whichever thread the server encodes.
    private sealed class PreviewEncodeHold
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private ulong threadId;

        private readonly TaskCompletionSource stopReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private volatile bool hung;

        private volatile bool ended;

        private volatile bool endedAtStop;

        // Completes once an encode is held.
        internal Task Entered => entered.Task;

        // The thread the last encode ran on; 0 before one ran.
        internal ulong ThreadId => Volatile.Read(ref threadId);

        internal string Failure => hung ? "hung: the held encode was never released" : "";

        // Whether the encode had ended when the first stop returned.
        internal bool EndedAtStop => endedAtStop;

        internal void Release() => released.TrySetResult();

        // Called on the main thread right after a stop returned; only the first counts.
        internal void NoteStopReturned()
        {
            if (!stopReturned.Task.IsCompleted)
            {
                endedAtStop = ended;
                stopReturned.TrySetResult();
            }
        }

        // The seam for a stop during the encode. Once released, the encode goes on for a moment, so that a stop that does not
        // wait for it returns first. A stop that waits passes however long either takes.
        internal void EncodeAcrossStop()
        {
            Encode();
            stopReturned.Task.Wait(TimeSpan.FromSeconds(1));
            ended = true;
        }

        // The server's Encoding seam. The bound is a hang guard only: a passing check never waits it out.
        internal void Encode()
        {
            Volatile.Write(ref threadId, OS.GetThreadCallerId());
            entered.TrySetResult();
            if (!released.Task.Wait(TimeSpan.FromMilliseconds(PreviewHangGuardMs)))
            {
                hung = true;
                throw new TimeoutException("The held encode was never released.");
            }
        }
    }

    // Runs a client against a server of its own whose images come from the seam and whose encodes the hold keeps.
    private Task<string> WithHeldEncode(Func<XscnPreviewServer, PreviewDriver, PreviewEncodeHold, Task<string>> client) =>
        WithPreviewServer(
            async (server, driver) =>
            {
                var hold = new PreviewEncodeHold();
                PreviewDrawAtOnce(server, PreviewSeamImage);
                server.Encoding = hold.Encode;
                try
                {
                    string failure = await client(server, driver, hold).ConfigureAwait(false);
                    return Failures(failure, hold.Failure);
                }
                finally
                {
                    hold.Release();
                }
            }
        );

    // Every draw asked for has run by the next frame, and gives the image.
    private static void PreviewDrawAtOnce(XscnPreviewServer server, Func<Image> image)
    {
        ulong drawn = 0;
        server.FramesDrawnSource = () => ++drawn;
        server.ImageSource = _ => image();
    }

    private static string PreviewReplyRenderJson(int id, string document, string text) =>
        PreviewScaledRenderJson(id, PreviewTinyRender with { Document = document, Text = text });

    private static string PreviewReplyId(JsonElement? message) =>
        message is { } reply && reply.TryGetProperty("id", out JsonElement id) ? id.GetRawText() : "(none)";

    // C346: the image is encoded off the main thread, and the pump returns while it is: the encode is released only by the
    // frame loop, after a pump has returned with the reply still absent.
    private Task<string> PreviewEncodesOffTheMainThread()
    {
        ulong mainThread = OS.GetMainThreadId();
        string project = Globalized("res://");
        return WithHeldEncode(
            async (server, driver, hold) =>
            {
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                Task<JsonElement?> reply = PreviewRoundTripAsync(client, 1, PreviewReplyRenderJson(1, PreviewReplyA, PreviewServerScene));
                driver.Pumped = () =>
                {
                    if (hold.Entered.IsCompleted && !reply.IsCompleted)
                    {
                        hold.Release();
                    }
                };
                JsonElement? message = await reply.ConfigureAwait(false);
                return Failures(
                    PreviewImageFailure(message, "the render whose encode was held", expectImage: true, expectStale: false),
                    hold.ThreadId == 0 ? "the encode never ran" : "",
                    hold.ThreadId == mainThread ? "the encode ran on the main thread" : ""
                );
            }
        );
    }

    // C346: an encode that throws answers an internal error and disposes its image, and the next render is answered as usual.
    // The images are only asked whether they are disposed, which calls no Godot.
    private Task<string> PreviewSurvivesAThrowingEncode()
    {
        string project = Globalized("res://");
        return WithPreviewServer(
            async (server, _) =>
            {
                var images = new System.Collections.Concurrent.ConcurrentQueue<Image>();
                PreviewDrawAtOnce(
                    server,
                    () =>
                    {
                        Image image = PreviewSeamImage();
                        images.Enqueue(image);
                        return image;
                    }
                );
                int encodes = 0;
                server.Encoding = () =>
                {
                    if (Interlocked.Increment(ref encodes) == 1)
                    {
                        throw new InvalidOperationException("The check's first encode throws.");
                    }
                };
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                JsonElement? thrown = await PreviewRoundTripAsync(client, 1, PreviewReplyRenderJson(1, PreviewReplyA, PreviewServerScene))
                    .ConfigureAwait(false);
                bool disposed = images.TryPeek(out Image? first) && !IsInstanceValid(first);
                JsonElement? next = await PreviewRoundTripAsync(client, 2, PreviewReplyRenderJson(2, PreviewReplyA, PreviewServerScene))
                    .ConfigureAwait(false);
                return Failures(
                    PreviewErrorCode(thrown) == XscnPreviewProtocol.InternalError
                        ? ""
                        : $"the render whose encode threw got {PreviewDescribe(thrown)}, not error {XscnPreviewProtocol.InternalError}",
                    disposed ? "" : "the image whose encode threw was not disposed when its reply came",
                    PreviewImageFailure(next, "the render after an encode threw", expectImage: true, expectStale: false)
                );
            }
        );
    }

    // C347: while an encode is held, a second render of the document neither starts nor replies. Its text does not parse, so
    // a start would answer it at once, ahead of the second ping. Released, the replies come in order, the second stale.
    private Task<string> PreviewHoldsTheNextRender()
    {
        string project = Globalized("res://");
        return WithHeldEncode(
            async (server, driver, hold) =>
            {
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                await client.SendAsync(PreviewReplyRenderJson(1, PreviewReplyA, PreviewServerScene)).ConfigureAwait(false);
                await hold.Entered.ConfigureAwait(false);
                await client.SendAsync(PreviewReplyRenderJson(2, PreviewReplyA, PreviewBrokenScene)).ConfigureAwait(false);
                // The first ping's reply proves the render before it is queued, and the second frame ran a whole pump after it.
                await client.SendAsync(PreviewBarePingJson(3)).ConfigureAwait(false);
                List<JsonElement?> replies = [await client.ReceiveAsync().ConfigureAwait(false)];
                await driver.NextFrameAsync().ConfigureAwait(false);
                await driver.NextFrameAsync().ConfigureAwait(false);
                await client.SendAsync(PreviewBarePingJson(4)).ConfigureAwait(false);
                replies.Add(await client.ReceiveAsync().ConfigureAwait(false));
                hold.Release();
                replies.Add(await client.ReceiveAsync().ConfigureAwait(false));
                replies.Add(await client.ReceiveAsync().ConfigureAwait(false));
                string order = string.Join(" ", replies.Select(PreviewReplyId));
                return Failures(
                    order == "3 4 1 2" ? "" : $"the replies came in the order {order}, not 3 4 1 2",
                    PreviewImageFailure(replies[2], "the render whose encode was held", expectImage: true, expectStale: false),
                    PreviewImageFailure(replies[3], "the broken render queued during the encode", expectImage: true, expectStale: true),
                    PreviewImageText(replies[2]) is { } image && image == PreviewImageText(replies[3])
                        ? ""
                        : "the stale image is not the one encoded before it"
                );
            }
        );
    }

    // C347: a stop during an encode answers the render Stopping, once, before the encode ends, and nothing is stored after.
    // The stop joins the worker on the main thread, so the client releases the encode, once the stop has closed the connection
    // and has only its tasks left to wait for; the encode has ended when the stop returns.
    private Task<string> PreviewStopsDuringAnEncode()
    {
        string project = Globalized("res://");
        return WithHeldEncode(
            async (server, driver, hold) =>
            {
                server.Encoding = hold.EncodeAcrossStop;
                server.JoinSeconds = (int)(PreviewHangGuardMs / 1000);
                driver.Stopped = hold.NoteStopReturned;
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                await client.SendAsync(PreviewReplyRenderJson(1, PreviewReplyA, PreviewServerScene)).ConfigureAwait(false);
                await hold.Entered.ConfigureAwait(false);
                driver.StopAsked = true;
                JsonElement? stopped = await client.ReceiveAsync().ConfigureAwait(false);
                JsonElement? next = await client.ReceiveAsync().ConfigureAwait(false);
                // The stop waits for the encode, so the frame that ends after the release is one the stop has returned in.
                Task stopReturned = driver.NextFrameAsync();
                hold.Release();
                await stopReturned.ConfigureAwait(false);
                int stored = server.StoredImages(client.LocalPort);
                return Failures(
                    PreviewErrorCode(stopped) == XscnPreviewProtocol.Stopping
                        ? ""
                        : $"the render in flight at the stop got {PreviewDescribe(stopped)}, not error {XscnPreviewProtocol.Stopping}",
                    next is null ? "" : $"after the stop's reply the client got {PreviewDescribe(next)} rather than closing",
                    hold.EndedAtStop ? "" : "the stop returned before the encode it interrupted had ended",
                    stored == 0 ? "" : $"the store holds {stored} images after a stop during an encode, not 0"
                );
            }
        );
    }

    // C347: a client that closes during an encode leaves nothing stored. The server admits eight connections, so a ninth
    // client's admission proves the closed one has left, and that client's own render proves the held one has ended.
    private Task<string> PreviewClosesDuringAnEncode()
    {
        string project = Globalized("res://");
        return WithHeldEncode(
            async (server, driver, hold) =>
            {
                List<PreviewClient> others = [];
                try
                {
                    int port;
                    using (PreviewClient closing = await OpenPreviewClientAsync(server, project).ConfigureAwait(false))
                    {
                        port = closing.LocalPort;
                        while (others.Count < 7)
                        {
                            others.Add(await OpenPreviewClientAsync(server, project).ConfigureAwait(false));
                        }

                        await closing.SendAsync(PreviewReplyRenderJson(1, PreviewReplyA, PreviewServerScene)).ConfigureAwait(false);
                        await hold.Entered.ConfigureAwait(false);
                    }

                    PreviewClient ninth = await PreviewAdmittedClientAsync(server, driver, project).ConfigureAwait(false);
                    others.Add(ninth);
                    hold.Release();
                    JsonElement? after = await PreviewRoundTripAsync(ninth, 2, PreviewReplyRenderJson(2, PreviewReplyB, PreviewServerScene))
                        .ConfigureAwait(false);
                    int stored = server.StoredImages(port);
                    return Failures(
                        PreviewImageFailure(after, "the render after a client closed during its encode", expectImage: true, expectStale: false),
                        stored == 0 ? "" : $"the store holds {stored} images for a client that closed during its encode, not 0"
                    );
                }
                finally
                {
                    others.ForEach(client => client.Dispose());
                }
            }
        );
    }

    // A client the server admits, tried once a frame until it does; the hang guard's stop ends a wait that never does, since
    // a stopped server refuses the connect.
    private static async Task<PreviewClient> PreviewAdmittedClientAsync(XscnPreviewServer server, PreviewDriver driver, string project)
    {
        while (true)
        {
            try
            {
                return await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException)
            {
                await driver.NextFrameAsync().ConfigureAwait(false);
            }
        }
    }

    // A 32x32 image of noise, whose PNG is far larger than the text a reply without it holds.
    private static Image PreviewNoiseImage()
    {
        byte[] pixels = new byte[32 * 32 * 4];
        uint state = 1;
        for (int index = 0; index < pixels.Length; index++)
        {
            state = unchecked((state * 1664525) + 1013904223);
            pixels[index] = (byte)(state >> 24);
        }

        return Image.CreateFromData(32, 32, false, Image.Format.Rgba8, pixels);
    }

    // The size of the body a message came in.
    private static int PreviewBodySize(JsonElement? message) => message is { } reply ? Encoding.UTF8.GetByteCount(reply.GetRawText()) : 0;

    // A result without an image that says why: the size of the image and of the limit, both rounded up to whole MiB.
    private static string PreviewOmittedFailure(JsonElement? reply, string what)
    {
        string? omitted =
            reply is { } message
            && message.TryGetProperty("result", out JsonElement result)
            && result.TryGetProperty("imageOmitted", out JsonElement text)
                ? text.GetString()
                : null;
        const string expected = "the image is 1 MiB as text, over the 1 MiB a reply can hold; ask for a smaller size or scale";
        return Failures(
            PreviewImageFailure(reply, what, expectImage: false, expectStale: false),
            omitted == expected ? "" : $"{what} says \"{omitted}\" of its image, not \"{expected}\""
        );
    }

    // C348: a reply holds its image up to the limit exactly. One byte lower the image is left out, with the reason, and the
    // document's older image goes with it; below the rects alone the reply is an error, which takes the older image too, and
    // the connection goes on.
    private Task<string> PreviewBoundsAReply()
    {
        string project = Globalized("res://");
        return WithPreviewServer(
            async (server, _) =>
            {
                PreviewDrawAtOnce(server, PreviewNoiseImage);
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                Task<JsonElement?> Render(int id, string text) => PreviewRoundTripAsync(client, id, PreviewReplyRenderJson(id, PreviewReplyA, text));

                JsonElement? whole = await Render(10, PreviewServerScene).ConfigureAwait(false);
                server.ReplyLimit = PreviewBodySize(whole);
                JsonElement? fits = await Render(11, PreviewServerScene).ConfigureAwait(false);
                int before = server.StoredImages(client.LocalPort);
                server.ReplyLimit = PreviewBodySize(whole) - 1;
                JsonElement? over = await Render(12, PreviewServerScene).ConfigureAwait(false);
                int after = server.StoredImages(client.LocalPort);
                server.ReplyLimit = XscnPreviewServer.MaxReplyBody;
                JsonElement? broken = await Render(13, PreviewBrokenScene).ConfigureAwait(false);
                string stale = await PreviewStaleBoundFailure(server, Render).ConfigureAwait(false);

                string refused = await PreviewRefusedReplyFailure(server, client).ConfigureAwait(false);
                return Failures(
                    PreviewImageFailure(fits, "the render at the limit", expectImage: true, expectStale: false),
                    before == 1 ? "" : $"the store holds {before} images after the render at the limit, not 1",
                    PreviewOmittedFailure(over, "the render a byte over the limit"),
                    PreviewRectsText(over) is { Length: > 2 } rects && rects == PreviewRectsText(whole)
                        ? ""
                        : $"the render a byte over the limit got {PreviewDescribe(over)}, not the rects of the whole one",
                    after == 0 ? "" : $"the store holds {after} images after an image was left out, not 0",
                    PreviewBrokenFailure(broken, "the broken render after an image was left out"),
                    PreviewImageFailure(broken, "the broken render after an image was left out", expectImage: false, expectStale: false),
                    stale,
                    refused
                );
            }
        );
    }

    // C348: a reply over the limit without its image is an error, the document's older image goes, and the connection goes on.
    private static async Task<string> PreviewRefusedReplyFailure(XscnPreviewServer server, PreviewClient client)
    {
        int older = server.StoredImages(client.LocalPort);
        server.ReplyLimit = 64;
        JsonElement? refused = await PreviewRoundTripAsync(client, 20, PreviewReplyRenderJson(20, PreviewReplyA, PreviewServerScene))
            .ConfigureAwait(false);
        int left = server.StoredImages(client.LocalPort);
        JsonElement? ping = await PreviewRoundTripAsync(client, 21, PreviewBarePingJson(21)).ConfigureAwait(false);
        return Failures(
            PreviewErrorCode(refused) == XscnPreviewProtocol.ReplyTooLarge
                ? ""
                : $"the render over the limit without its image got {PreviewDescribe(refused)}, not error {XscnPreviewProtocol.ReplyTooLarge}",
            older == 1 && left == 0 ? "" : $"the store holds {older} images before the refused reply and {left} after it, not 1 and 0",
            ping is { } answered && answered.TryGetProperty("result", out JsonElement _)
                ? ""
                : $"the ping after an over-limit reply got {PreviewDescribe(ping)}"
        );
    }

    // C348: a stale image that does not fit its reply is left out for the same reason.
    private static async Task<string> PreviewStaleBoundFailure(XscnPreviewServer server, Func<int, string, Task<JsonElement?>> render)
    {
        await render(14, PreviewServerScene).ConfigureAwait(false);
        JsonElement? stale = await render(15, PreviewBrokenScene).ConfigureAwait(false);
        server.ReplyLimit = PreviewBodySize(stale) - 1;
        JsonElement? over = await render(16, PreviewBrokenScene).ConfigureAwait(false);
        return Failures(
            PreviewImageFailure(stale, "the broken render after a good one", expectImage: true, expectStale: true),
            PreviewOmittedFailure(over, "the broken render whose stale image is a byte over the limit")
        );
    }

    private static string? PreviewRectsText(JsonElement? reply) =>
        reply is { } message && message.TryGetProperty("result", out JsonElement result) ? result.GetProperty("rects").GetRawText() : null;

    // C349: with room for two images, storing a third document drops the one stored longest ago, and a document stored again
    // is the newest. Which images are kept shows in the broken text each document is sent last.
    private Task<string> PreviewBoundsTheStoredBytes()
    {
        string project = Globalized("res://");
        return WithPreviewServer(
            async (server, _) =>
            {
                PreviewDrawAtOnce(server, PreviewNoiseImage);
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                Task<JsonElement?> Render(int id, string document, string text) =>
                    PreviewRoundTripAsync(client, id, PreviewReplyRenderJson(id, document, text));

                await Render(10, PreviewReplyA, PreviewServerScene).ConfigureAwait(false);
                long one = server.StoredBytes(client.LocalPort);
                server.StoredLimit = (int)(2 * one);
                List<long> totals = [];
                int id = 11;
                // A is the oldest when C comes; then B, stored again, outlives C when A comes back.
                foreach (string document in new[] { PreviewReplyB, PreviewReplyC, PreviewReplyB })
                {
                    await Render(id++, document, PreviewServerScene).ConfigureAwait(false);
                    totals.Add(server.StoredBytes(client.LocalPort));
                }

                JsonElement? dropped = await Render(id++, PreviewReplyA, PreviewBrokenScene).ConfigureAwait(false);
                await Render(id++, PreviewReplyA, PreviewServerScene).ConfigureAwait(false);
                totals.Add(server.StoredBytes(client.LocalPort));
                JsonElement? keptA = await Render(id++, PreviewReplyA, PreviewBrokenScene).ConfigureAwait(false);
                JsonElement? keptB = await Render(id++, PreviewReplyB, PreviewBrokenScene).ConfigureAwait(false);
                JsonElement? droppedC = await Render(id, PreviewReplyC, PreviewBrokenScene).ConfigureAwait(false);
                return Failures(
                    one > 0 ? "" : "the store holds no bytes after a good render",
                    totals.TrueForAll(total => total == 2 * one)
                        ? ""
                        : $"the store held [{string.Join(", ", totals)}] bytes after each render, not {2 * one}, the limit, each time",
                    PreviewImageFailure(dropped, "the first document after a third was stored", expectImage: false, expectStale: false),
                    PreviewImageFailure(keptA, "the document stored last", expectImage: true, expectStale: true),
                    PreviewImageFailure(keptB, "the document stored again", expectImage: true, expectStale: true),
                    PreviewImageFailure(droppedC, "the document stored longest ago", expectImage: false, expectStale: false)
                );
            }
        );
    }
}
