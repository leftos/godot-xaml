using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Addon;

/// <summary>
/// The preview server: a loopback TCP listener a Visual Studio client finds through the discovery file
/// (<see cref="XscnPreviewDiscovery"/>) and asks for a document's Control rectangles over JSON-RPC 2.0 with
/// <c>Content-Length</c> framing (<see cref="XscnPreviewFraming"/>, <see cref="XscnPreviewProtocol"/>).
/// </summary>
/// <remarks>
/// <para>
/// The accept loop, each connection's reader and each connection's writer run on the thread pool, never on Godot's
/// main-thread context, and never call Godot. Godot is called on the main thread, in <see cref="Pump"/>, which the host
/// calls each frame, and in <see cref="Start"/> and <see cref="Stop"/>, but for one thing: a render's reply is built by a
/// worker on the thread pool, which encodes the image the main thread read back and disposes it. A reply goes to the
/// connection's outbox, whose writer sends it, so neither ever writes to a socket. One lock covers the stopping flag, the
/// pending renders, the connections and their last good images.
/// </para>
/// <para>
/// A connection opens with <c>ping {token, project}</c> within <see cref="XscnPreviewFraming.MaxUnauthenticatedBody"/>
/// and ten seconds; any other first request is refused and the connection closed. At most one render runs at a time, and
/// at most one waits per connection and document: a newer one supersedes it, which answers
/// <see cref="XscnPreviewProtocol.Cancelled"/>. A render runs until its worker has ended, so replies to one document leave in
/// order and none reads an older image than the last one made.
/// </para>
/// </remarks>
/// <param name="discoveryFolder">The folder the discovery file goes in, a full path.</param>
/// <param name="project">The project's folder, which <c>ping</c> must name.</param>
/// <param name="host">The node the render SubViewports go under; it must be inside the tree.</param>
internal sealed class XscnPreviewServer(string discoveryFolder, string project, Node host) : IDisposable
{
    /// <summary>The project setting that starts the server in the editor; off when unset.</summary>
    internal const string EnabledSetting = "godot_xaml/preview_server/enabled";

    /// <summary>The largest SubViewport side; a larger request is clamped before the size is set, which allocates.</summary>
    internal const int MaxSide = 4096;

    /// <summary>The largest body of a render reply: the largest a reader with the framing's own cap accepts.</summary>
    internal const int MaxReplyBody = XscnPreviewFraming.MaxAuthenticatedBody;

    /// <summary>The most bytes of PNG the last good images of one connection take.</summary>
    internal const int MaxStoredBytes = 64 * 1024 * 1024;

    private const int MaxAuthenticated = 8;

    private const int MaxUnauthenticated = 4;

    private const int MaxQueuedPerConnection = 16;

    // The translation domain of every preview viewport, which nothing ever adds a translation to: the shown scene would
    // otherwise inherit the host's domain (the editor's), never right for a project's text. Made once, since a StringName
    // made per call from a literal is left to its finalizer, which can run after the engine has shut down.
    private static readonly StringName PreviewTranslationDomain = "godot_xaml.preview";

    // Layout settles over two process frames: Container sorting is deferred (Container::queue_sort, scene/gui/container.cpp).
    private const ulong FramesToSettle = 2;

    // A render whose SubViewport has not drawn this many frames after its start answers with no image.
    private const ulong MaxImageFrames = 30;

    // The last good images kept per connection, one per document; the oldest goes first, here and over the byte limit.
    private const int MaxStoredImages = 16;

    private const int Mebibyte = 1024 * 1024;

    // What an image adds to a reply's body beside its base64 text: "image":"",
    private const int ImageFieldOverhead = 11;

    private static readonly TimeSpan AuthenticationDeadline = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan FlushBound = TimeSpan.FromSeconds(2);

    private const int DefaultJoinSeconds = 5;

    private static readonly TimeSpan FirstBackoff = TimeSpan.FromMilliseconds(100);

    private static readonly TimeSpan LastBackoff = TimeSpan.FromSeconds(2);

    private readonly System.Threading.Lock gate = new();

    private readonly Dictionary<(Connection Connection, string Document), PendingRender> pending = [];

    private readonly HashSet<Connection> connections = [];

    // Each connection's last good images as PNG, oldest first, under the lock; dropped when the connection leaves and at the
    // stop.
    private readonly Dictionary<Connection, List<(string Document, byte[] Image)>> lastImages = [];

    private readonly CancellationTokenSource stopSource = new();

    private volatile Func<SubViewport, Image?>? imageSource;

    private volatile Func<ulong>? framesDrawnSource;

    private volatile Action? encoding;

    private volatile int replyLimit = MaxReplyBody;

    private volatile int joinSeconds = DefaultJoinSeconds;

    private volatile int storedLimit = MaxStoredBytes;

    private TcpListener? listener;

    private Task acceptLoop = Task.CompletedTask;

    private string? discoveryFile;

    private byte[] tokenBytes = [];

    private bool started;

    private bool stopping;

    private long sequence;

    private ActiveRender? active;

    // The render whose reply a worker is building, set once its image is read; no other starts until the worker has ended.
    private Answering? answering;

    private bool pumping;

    /// <summary>The loopback port the server listens on; 0 before it started.</summary>
    internal int Port { get; private set; }

    /// <summary>The token a connection's first <c>ping</c> must carry: 32 random bytes as hex. Never logged.</summary>
    internal string Token { get; private set; } = "";

    /// <summary>The project the server serves, normalized (<see cref="NormalizeProject"/>).</summary>
    internal string Project { get; } = NormalizeProject(project);

    /// <summary>
    /// A test seam: when set, the render's image comes from it instead of the SubViewport's texture, headless included, and
    /// no draw is asked for. The server calls it on the main thread and disposes the image it returns; null or an empty image
    /// is "not drawn yet". Null, the default, reads the texture, which headless has none of.
    /// </summary>
    internal Func<SubViewport, Image?>? ImageSource
    {
        get => imageSource;
        set => imageSource = value;
    }

    /// <summary>
    /// A test seam: when set, the count of drawn frames comes from it instead of <c>Engine.get_frames_drawn</c>. The image is
    /// read only once the count has grown since the draw was asked for. Called on the main thread.
    /// </summary>
    internal Func<ulong>? FramesDrawnSource
    {
        get => framesDrawnSource;
        set => framesDrawnSource = value;
    }

    /// <summary>
    /// A test seam: when set, the worker calls it before it encodes an image. A call that throws fails the render as an
    /// encode that throws does.
    /// </summary>
    internal Action? Encoding
    {
        get => encoding;
        set => encoding = value;
    }

    /// <summary>The most bytes a render reply's body may take; <see cref="MaxReplyBody"/> unless a check sets it.</summary>
    internal int ReplyLimit
    {
        get => replyLimit;
        set => replyLimit = value;
    }

    /// <summary>The most seconds a stop waits for the server's tasks to end; five unless a check sets it.</summary>
    internal int JoinSeconds
    {
        get => joinSeconds;
        set => joinSeconds = value;
    }

    /// <summary>The most bytes of PNG kept per connection; <see cref="MaxStoredBytes"/> unless a check sets it.</summary>
    internal int StoredLimit
    {
        get => storedLimit;
        set => storedLimit = value;
    }

    /// <summary>The number of last good images kept for the connection whose client port is given; 0 when it has none.</summary>
    /// <param name="clientPort">The client's own port: the server's remote port for the connection.</param>
    /// <returns>The count, read under the server's lock.</returns>
    internal int StoredImages(int clientPort)
    {
        lock (gate)
        {
            return lastImages.Where(entry => entry.Key.RemotePort == clientPort).Sum(entry => entry.Value.Count);
        }
    }

    /// <summary>The bytes of PNG kept for the connection whose client port is given; 0 when it has none.</summary>
    /// <param name="clientPort">The client's own port: the server's remote port for the connection.</param>
    /// <returns>The total, read under the server's lock.</returns>
    internal long StoredBytes(int clientPort)
    {
        lock (gate)
        {
            return lastImages.Where(entry => entry.Key.RemotePort == clientPort).Sum(entry => BytesOf(entry.Value));
        }
    }

    /// <summary>
    /// The sizes of a render: the image's is each side times the scale, rounded and clamped to 1..<see cref="MaxSide"/>; the
    /// layout's is the image's over the scale, rounded, at least 1, so the clamp shrinks the layout only when it bites.
    /// </summary>
    /// <param name="width">The requested layout width.</param>
    /// <param name="height">The requested layout height.</param>
    /// <param name="scale">The pixel density, finite and at least 1.</param>
    /// <returns>The image's size and the layout's.</returns>
    internal static (Vector2I Image, Vector2I Layout) SizesOf(int width, int height, double scale)
    {
        int imageWidth = ImageSide(width, scale);
        int imageHeight = ImageSide(height, scale);
        return (new Vector2I(imageWidth, imageHeight), new Vector2I(LayoutSide(imageWidth, scale), LayoutSide(imageHeight, scale)));
    }

    private static int ImageSide(int side, double scale) => (int)Math.Clamp(Math.Round(side * scale, MidpointRounding.AwayFromZero), 1, MaxSide);

    private static int LayoutSide(int imageSide, double scale) => Math.Max(1, (int)Math.Round(imageSide / scale, MidpointRounding.AwayFromZero));

    /// <summary>A project folder as the server compares it: a full path, <c>/</c> separators, no trailing <c>/</c>.</summary>
    /// <param name="path">The folder.</param>
    /// <returns>The normalized path.</returns>
    internal static string NormalizeProject(string path) => Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');

    /// <summary>
    /// Listens on <c>127.0.0.1</c> and a free port, then writes the discovery file. Main thread only. A server starts once;
    /// a stopped one is not restarted.
    /// </summary>
    /// <returns>Whether the server is listening; when not, one warning says why.</returns>
    internal bool Start()
    {
        if (started)
        {
            return listener is not null && !stopping;
        }

        started = true;
        if (!Path.IsPathFullyQualified(discoveryFolder))
        {
            GD.PushWarning($"godot-xaml: the preview server did not start: its discovery folder \"{discoveryFolder}\" is not a full path.");
            return false;
        }

        try
        {
            Listen();
            discoveryFile = XscnPreviewDiscovery.Write(discoveryFolder, new PreviewDiscoveryInfo(Port, Token, System.Environment.ProcessId, Project));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SocketException or ArgumentException)
        {
            stopping = true;
            listener?.Dispose();
            listener = null;
            GD.PushWarning($"godot-xaml: the preview server did not start: {exception.Message}");
            return false;
        }

        CancellationToken token = stopSource.Token;
        acceptLoop = Task.Run(() => AcceptAsync(token));
        return true;
    }

    /// <summary>
    /// Runs the render state machine one step: hands the render in flight to a worker once its layout has settled, else starts
    /// the newest pending render unless a worker is still answering one or the editor is scanning or importing. It never
    /// waits for the worker. Main thread only; the host calls it each frame.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called off the main thread.</exception>
    internal void Pump()
    {
        if (OS.GetThreadCallerId() != OS.GetMainThreadId())
        {
            throw new InvalidOperationException("The preview server's pump runs on the main thread only.");
        }

        // A nested main-loop iteration (an import's progress dialog) can call the pump while it instantiates.
        if (pumping)
        {
            return;
        }

        pumping = true;
        try
        {
            Step();
        }
        finally
        {
            pumping = false;
        }
    }

    // A guard scope open here means a nested main-loop iteration inside a preview's build: everything waits until it closes.
    private void Step()
    {
        if (XscnPreviewGuard.IsOpen)
        {
            return;
        }

        if (active is not null)
        {
            Advance(active);
            return;
        }

        if (answering is { } current)
        {
            if (!current.Work.IsCompleted)
            {
                return;
            }

            answering = null;
        }

        if (!Held() && TakeNewest() is { } next)
        {
            Begin(next);
        }
    }

    /// <summary>
    /// Stops the server: removes the discovery file, answers every queued render and the one in flight
    /// <see cref="XscnPreviewProtocol.Stopping"/>, frees a half-done render, closes the listener and every connection, and
    /// joins its tasks, the worker included, within a bound, warning on an overrun. Main thread only; synchronous and idempotent.
    /// </summary>
    internal void Stop()
    {
        List<PendingRender> failed;
        Connection[] open;
        lock (gate)
        {
            if (stopping)
            {
                return;
            }

            stopping = true;
            failed = [.. pending.Values];
            pending.Clear();
            lastImages.Clear();
            open = [.. connections];
        }

        RemoveDiscoveryFile();
        if (active is not null)
        {
            failed.Add(active.Render);
            active.Scene.FreeWith(active.Viewport);
            active = null;
        }

        Task work = Task.CompletedTask;
        if (answering is { } current)
        {
            failed.Add(current.Render);
            work = current.Work;
            answering = null;
        }

        foreach (PendingRender render in failed)
        {
            render.Complete(XscnPreviewProtocol.Error(render.Id, XscnPreviewProtocol.Stopping));
        }

        Flush(open);
        Close(open, work);
    }

    /// <summary>Stops the server (<see cref="Stop"/>).</summary>
    public void Dispose() => Stop();

    private static bool Held() => Engine.IsEditorHint() && EditorBusy();

#if TOOLS
    // A render waits while the editor scans or imports: the import's progress dialog runs nested iterations.
    private static bool EditorBusy()
    {
        EditorFileSystem fileSystem = EditorInterface.Singleton.GetResourceFilesystem();
        return fileSystem.IsScanning() || fileSystem.IsImporting();
    }
#else
    private static bool EditorBusy() => false;
#endif

    private static bool IsDocumentPath(string document) =>
        document.StartsWith("res://", StringComparison.Ordinal)
        && document.EndsWith(".xscn", StringComparison.Ordinal)
        && !document.Contains("..", StringComparison.Ordinal)
        && !document.Contains('\\', StringComparison.Ordinal)
        && !document.Contains('\0', StringComparison.Ordinal);

    private static bool IsConnectionEnd(Exception exception) =>
        exception
            is IOException
                or InvalidDataException
                or OperationCanceledException
                or ObjectDisposedException
                or SocketException
                or ChannelClosedException;

    private static bool Headless() => DisplayServer.GetName() == "headless";

    // The rects are the layout's, multiplied by the image's size over the layout's on each axis, so they are in image pixels.
    private static PreviewRenderResult ResultOf(PreviewScene scene, ImmutableArray<PreviewRect> rects, Vector2 ratio, RenderOutcome outcome) =>
        new(
            [
                .. rects.Select(rect => new PreviewRectInfo(
                    rect.Path,
                    rect.Class,
                    rect.Kind,
                    rect.Rect.Position.X * ratio.X,
                    rect.Rect.Position.Y * ratio.Y,
                    rect.Rect.Size.X * ratio.X,
                    rect.Rect.Size.Y * ratio.Y,
                    rect.SpanStart,
                    rect.SpanLength
                )),
            ],
            [
                .. scene.Diagnostics.Select(diagnostic => new PreviewDiagnosticInfo(
                    diagnostic.Code,
                    diagnostic.Severity.ToString(),
                    diagnostic.Message,
                    diagnostic.Span.Start,
                    diagnostic.Span.Length
                )),
            ],
            [.. scene.Issues.Select(issue => new PreviewIssueInfo(issue.Code, issue.Severity.ToString(), issue.Message, issue.Location))],
            outcome.Loaded,
            outcome.Image,
            outcome.Stale,
            null,
            outcome.OutsideView
        );

    private static byte[] RenderReply(JsonElement id, PreviewRenderResult result) =>
        XscnPreviewProtocol.Result(id, result, XscnPreviewJsonContext.Default.PreviewRenderResult);

    private static bool WaitBounded(IEnumerable<Task> tasks, TimeSpan bound)
    {
        try
        {
            return Task.WhenAll(tasks).Wait(bound);
        }
        catch (AggregateException)
        {
            return true;
        }
    }

    private void Listen()
    {
        listener = new TcpListener(IPAddress.Loopback, 0);
        if (OperatingSystem.IsWindows())
        {
            listener.ExclusiveAddressUse = true;
        }

        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Token = System.Security.Cryptography.RandomNumberGenerator.GetHexString(64, lowercase: true);
        tokenBytes = System.Text.Encoding.UTF8.GetBytes(Token);
    }

    // A failed accept other than the stop's own backs off and goes on; nothing a peer does ends the loop.
    private async Task AcceptAsync(CancellationToken token)
    {
        TimeSpan backoff = FirstBackoff;
        while (!token.IsCancellationRequested)
        {
            TcpClient? client = await AcceptOneAsync(token).ConfigureAwait(false);
            if (client is null)
            {
                backoff = await BackOffAsync(backoff, token).ConfigureAwait(false);
                continue;
            }

            backoff = FirstBackoff;
            AdmitOrClose(client);
        }
    }

    // Waits out the backoff, or until the stop; the next one doubles, up to LastBackoff.
    private static async Task<TimeSpan> BackOffAsync(TimeSpan backoff, CancellationToken token)
    {
        try
        {
            await Task.Delay(backoff, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }

        return backoff * 2 < LastBackoff ? backoff * 2 : LastBackoff;
    }

    private void AdmitOrClose(TcpClient client)
    {
        try
        {
            Admit(client);
        }
#pragma warning disable CA1031 // An admission that throws closes that socket only; the accept loop goes on.
        catch (Exception)
#pragma warning restore CA1031
        {
            client.Dispose();
        }
    }

    private async Task<TcpClient?> AcceptOneAsync(CancellationToken token)
    {
        try
        {
            return await listener!.AcceptTcpClientAsync(token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException || IsConnectionEnd(exception))
        {
            return null;
        }
    }

    // A peer that is not loopback, or one over the unauthenticated cap, is closed at once.
    private void Admit(TcpClient client)
    {
        bool loopback = client.Client.RemoteEndPoint is IPEndPoint remote && IPAddress.IsLoopback(remote.Address);
        lock (gate)
        {
            if (loopback && !stopping && connections.Count(connection => !connection.Authenticated) < MaxUnauthenticated)
            {
                var connection = new Connection(client, CancellationTokenSource.CreateLinkedTokenSource(stopSource.Token));
                connections.Add(connection);
                connection.Writing = Task.Run(connection.WriteLoopAsync);
                connection.Serving = Task.Run(() => ServeAsync(connection));
                return;
            }
        }

        client.Dispose();
    }

    private async Task ServeAsync(Connection connection)
    {
        try
        {
            var reader = new XscnPreviewFrameReader(connection.Stream);
            if (await AuthenticateAsync(connection, reader).ConfigureAwait(false))
            {
                await DispatchAllAsync(connection, reader).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (IsConnectionEnd(exception)) { }
        finally
        {
            await LeaveAsync(connection).ConfigureAwait(false);
        }
    }

    private async Task<bool> AuthenticateAsync(Connection connection, XscnPreviewFrameReader reader)
    {
        byte[]? body;
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(connection.Token))
        {
            deadline.CancelAfter(AuthenticationDeadline);
            body = await reader.ReadAsync(XscnPreviewFraming.MaxUnauthenticatedBody, deadline.Token).ConfigureAwait(false);
        }

        if (body is null)
        {
            return false;
        }

        byte[] reply = AuthenticationReply(body, out bool admitted);
        // Over the authenticated cap, the connection is closed without a reply.
        if (admitted && !Promote(connection))
        {
            return false;
        }

        await connection.SendAsync(reply).ConfigureAwait(false);
        return admitted;
    }

    private byte[] AuthenticationReply(byte[] body, out bool admitted)
    {
        admitted = false;
        PreviewRequest? request = XscnPreviewProtocol.Parse(body, out int error);
        if (request is null)
        {
            return XscnPreviewProtocol.Error(null, error);
        }

        return request.Id is { } id && request.Method == XscnPreviewProtocol.PingMethod
            ? PingReply(id, request.Params, out admitted)
            : XscnPreviewProtocol.Error(request.Id, XscnPreviewProtocol.NotAuthenticated);
    }

    // The token is checked before the project, so a client without it learns nothing of the editor's project.
    private byte[] PingReply(JsonElement id, JsonElement parameters, out bool admitted)
    {
        admitted = false;
        string? token = XscnPreviewProtocol.StringParam(parameters, "token");
        string? claimed = XscnPreviewProtocol.StringParam(parameters, "project");
        if (token is null || claimed is null)
        {
            return XscnPreviewProtocol.Error(id, XscnPreviewProtocol.InvalidParams);
        }

        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(token), tokenBytes))
        {
            return XscnPreviewProtocol.Error(id, XscnPreviewProtocol.NotAuthenticated);
        }

        string normalized = NormalizedClaim(claimed);
        if (!string.Equals(normalized, Project, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return XscnPreviewProtocol.Error(
                id,
                XscnPreviewProtocol.OtherProject,
                $"Another project: this editor has {Project} open, and the ping names {normalized}."
            );
        }

        admitted = true;
        return PingResult(id);
    }

    private static string NormalizedClaim(string claimed)
    {
        try
        {
            return NormalizeProject(claimed);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return claimed;
        }
    }

    private byte[] PingResult(JsonElement id) =>
        XscnPreviewProtocol.Result(
            id,
            new PreviewPingResult(XscnPreviewProtocol.Version, System.Environment.ProcessId, Project),
            XscnPreviewJsonContext.Default.PreviewPingResult
        );

    private bool Promote(Connection connection)
    {
        lock (gate)
        {
            if (stopping || connections.Count(other => other.Authenticated) >= MaxAuthenticated)
            {
                return false;
            }

            connection.Authenticated = true;
            return true;
        }
    }

    private async Task DispatchAllAsync(Connection connection, XscnPreviewFrameReader reader)
    {
        while (await reader.ReadAsync(XscnPreviewFraming.MaxAuthenticatedBody, connection.Token).ConfigureAwait(false) is { } body)
        {
            if (Dispatch(connection, body) is { } reply)
            {
                await connection.SendAsync(reply).ConfigureAwait(false);
            }
        }
    }

    // The reply to send now, or null for a notification or a queued render, whose reply comes later.
    private byte[]? Dispatch(Connection connection, byte[] body)
    {
        PreviewRequest? request = XscnPreviewProtocol.Parse(body, out int error);
        if (request is null)
        {
            return XscnPreviewProtocol.Error(null, error);
        }

        if (request.Id is not { } id)
        {
            Notify(connection, request);
            return null;
        }

        return request.Method switch
        {
            XscnPreviewProtocol.PingMethod => PingResult(id),
            XscnPreviewProtocol.RenderMethod => Render(connection, id, request.Params),
            _ => XscnPreviewProtocol.Error(id, XscnPreviewProtocol.MethodNotFound),
        };
    }

    private byte[]? Render(Connection connection, JsonElement id, JsonElement parameters)
    {
        PreviewRenderParams? render = XscnPreviewProtocol.RenderParams(parameters);
        if (render is null)
        {
            return XscnPreviewProtocol.Error(id, XscnPreviewProtocol.InvalidParams);
        }

        return IsDocumentPath(render.Document)
            ? Enqueue(new PendingRender(connection, id, render))
            : XscnPreviewProtocol.Error(id, XscnPreviewProtocol.InvalidDocument);
    }

    // Queues the render, superseding the connection's older one for its document; the older one is answered outside the lock.
    private byte[]? Enqueue(PendingRender render)
    {
        PendingRender? superseded;
        lock (gate)
        {
            if (stopping)
            {
                return XscnPreviewProtocol.Error(render.Id, XscnPreviewProtocol.Stopping);
            }

            (Connection, string) key = (render.Connection, render.Parameters.Document);
            if (
                !pending.TryGetValue(key, out superseded)
                && pending.Keys.Count(queued => queued.Connection == render.Connection) >= MaxQueuedPerConnection
            )
            {
                return XscnPreviewProtocol.Error(render.Id, XscnPreviewProtocol.Cancelled);
            }

            render.Sequence = ++sequence;
            pending[key] = render;
        }

        superseded?.Complete(XscnPreviewProtocol.Error(superseded.Id, XscnPreviewProtocol.Cancelled));
        return null;
    }

    // $/cancelRequest answers a queued render of this connection; any other notification is ignored.
    private void Notify(Connection connection, PreviewRequest notification)
    {
        if (notification.Method != XscnPreviewProtocol.CancelMethod || XscnPreviewProtocol.CancelledId(notification.Params) is not { } target)
        {
            return;
        }

        PendingRender? cancelled;
        lock (gate)
        {
            cancelled = pending.Values.FirstOrDefault(render => render.Connection == connection && XscnPreviewProtocol.SameId(render.Id, target));
            if (cancelled is not null)
            {
                pending.Remove((connection, cancelled.Parameters.Document));
            }
        }

        cancelled?.Complete(XscnPreviewProtocol.Error(cancelled.Id, XscnPreviewProtocol.Cancelled));
    }

    // Sends what the outbox holds, then drops the connection and its queued renders; a faulted writer never keeps the slot.
    private async Task LeaveAsync(Connection connection)
    {
        connection.CloseOutbox();
        try
        {
            await connection.Writing.WaitAsync(WriteTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException) { }
        finally
        {
            lock (gate)
            {
                connections.Remove(connection);
                lastImages.Remove(connection);
                foreach ((Connection, string) key in pending.Keys.Where(key => key.Connection == connection).ToList())
                {
                    pending.Remove(key);
                }
            }

            connection.Dispose();
        }
    }

    private bool IsStopping()
    {
        lock (gate)
        {
            return stopping;
        }
    }

    private PendingRender? TakeNewest()
    {
        lock (gate)
        {
            if (stopping || pending.Count == 0)
            {
                return null;
            }

            KeyValuePair<(Connection, string), PendingRender> newest = pending.MaxBy(entry => entry.Value.Sequence);
            pending.Remove(newest.Key);
            return newest.Value;
        }
    }

    // Instantiates the text under a SubViewport of the clamped image size, laid out at the layout size; a preview without a
    // root is answered at once, with the document's last good image, stale, when the text did not parse or convert.
    private void Begin(PendingRender render)
    {
        PreviewRenderParams parameters = render.Parameters;
        PreviewScene scene;
        try
        {
            scene = XscnPreviewScene.Instantiate(parameters.Text, parameters.Document, parameters.Scripts);
        }
#pragma warning disable CA1031 // A render that throws answers an internal error; the server keeps serving.
        catch (Exception)
#pragma warning restore CA1031
        {
            render.Complete(XscnPreviewProtocol.Error(render.Id, XscnPreviewProtocol.InternalError));
            return;
        }

        // A stop during the instantiation (a nested iteration can run one) found this render in neither the queue nor flight.
        if (IsStopping())
        {
            scene.Free();
            render.Complete(XscnPreviewProtocol.Error(render.Id, XscnPreviewProtocol.Stopping));
            return;
        }

        if (scene.Root is null || scene.Document is null)
        {
            scene.Free();
            Answer(render, null, _ => UnloadedReply(render, scene));
            return;
        }

        // The size is set first and already clamped: setting it allocates the render target.
        (Vector2I imageSize, Vector2I layoutSize) = SizesOf(parameters.Width, parameters.Height, parameters.Scale);
        var viewport = new SubViewport
        {
            Size = imageSize,
            Size2DOverride = layoutSize,
            Size2DOverrideStretch = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            OwnWorld3D = true,
            GuiEmbedSubwindows = true,
            // With scripts off nothing in the document has a reason to process, so a node the strip misses still does nothing.
            ProcessMode = scene.ScriptsRan ? Node.ProcessModeEnum.Inherit : Node.ProcessModeEnum.Disabled,
        };
        viewport.SetTranslationDomain(PreviewTranslationDomain);
        viewport.AddChild(scene.Root);
        var ratio = new Vector2((float)imageSize.X / layoutSize.X, (float)imageSize.Y / layoutSize.Y);
        active = new ActiveRender(render, viewport, scene, scene.Root, scene.Document, Engine.GetProcessFrames(), ratio);
        host.AddChild(viewport);
        XscnPreviewWorld.AddDefaults(viewport, scene.Root);
    }

    // On the frame after the start, asks for one draw (update once: drawn in that frame's draw, then disabled,
    // servers/rendering/renderer_viewport.cpp). From the start + FramesToSettle, on a later frame than the ask, collects the
    // rects once and reads the image each frame until it is drawn, answering with no image at MaxImageFrames. Headless with
    // no seam asks for no draw and reads no image. Nothing is awaited.
    private void Advance(ActiveRender current)
    {
        ulong frame = Engine.GetProcessFrames();
        if (current.DrawFrame is not { } drawFrame)
        {
            if (frame > current.StartFrame)
            {
                AskDraw(current, frame);
            }

            return;
        }

        if (frame < current.StartFrame + FramesToSettle || frame <= drawFrame || ReadOrWait(current, frame) is not { } read)
        {
            return;
        }

        active = null;
        current.Scene.FreeWith(current.Viewport);
        if (read.Failed)
        {
            current.Render.Complete(XscnPreviewProtocol.Error(current.Render.Id, XscnPreviewProtocol.InternalError));
            return;
        }

        Answer(current.Render, read.Image, png => LoadedReply(current, png));
    }

    // The rects collected and the image read, once it is drawn or there is none to wait for; null while it is still to come.
    private RenderRead? ReadOrWait(ActiveRender current, ulong frame)
    {
        try
        {
            current.Rects ??= XscnPreviewRects.Collect(current.Root, current.Document);
            Image? image = DrawnSinceAsked(current) ? ReadImage(current.Viewport) : null;
            return image is null && current.Drawn && frame < current.StartFrame + MaxImageFrames ? null : new RenderRead(image, false);
        }
#pragma warning disable CA1031 // A collect or a read that throws answers an internal error; the server keeps serving.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new RenderRead(null, true);
        }
    }

    // Hands a render to a worker, which owns the image from here on. A stop while the scene was freed (a script of it can turn
    // the server off) has joined its tasks already, so no worker starts after it.
    private void Answer(PendingRender render, Image? image, Func<byte[]?, byte[]> reply)
    {
        if (IsStopping())
        {
            image?.Dispose();
            render.Complete(XscnPreviewProtocol.Error(render.Id, XscnPreviewProtocol.Stopping));
            return;
        }

        answering = new Answering(render, Task.Run(() => Work(render, image, reply)));
    }

    // Runs on the worker: encodes the image, builds the reply, which stores the image, and only then completes the render, so
    // a client that has its reply can rely on the store.
    private void Work(PendingRender render, Image? image, Func<byte[]?, byte[]> reply)
    {
        byte[] body;
        try
        {
            body = reply(Encoded(image));
        }
#pragma warning disable CA1031 // An encode or a reply that throws answers an internal error; the server keeps serving.
        catch (Exception)
#pragma warning restore CA1031
        {
            body = XscnPreviewProtocol.Error(render.Id, XscnPreviewProtocol.InternalError);
        }

        render.Complete(body);
    }

    // The image as a PNG, disposed whether or not the encode throws; null for none.
    private byte[]? Encoded(Image? image)
    {
        if (image is null)
        {
            return null;
        }

        using (image)
        {
            encoding?.Invoke();
            return image.SavePngToBuffer();
        }
    }

    // Stores the image as the document's last good one; an image left out of its reply takes the older one with it.
    private byte[] LoadedReply(ActiveRender current, byte[]? png)
    {
        PreviewRenderResult result = ResultOf(
            current.Scene,
            current.Rects ?? [],
            current.Ratio,
            new RenderOutcome(true, png, false, current.OutsideView)
        );
        byte[] reply = BoundedReply(current.Render.Id, result, out bool omitted);
        if (png is not null)
        {
            Store(current.Render, omitted ? null : png);
        }

        return reply;
    }

    // A preview with no root: when the text did not parse or convert, the document's last good image, stale, if one is kept.
    private byte[] UnloadedReply(PendingRender render, PreviewScene scene)
    {
        byte[]? last = scene.Diagnostics.Length > 0 || scene.Issues.Length > 0 ? LastImage(render) : null;
        return BoundedReply(render.Id, ResultOf(scene, [], Vector2.One, new RenderOutcome(false, last, last is not null, 0)), out _);
    }

    // The reply within the limit: whole, else without its image and saying so, else an error. Whether the image fits is worked
    // out from the body without it, so an image that does not fit is never written.
    private byte[] BoundedReply(JsonElement id, PreviewRenderResult result, out bool omitted)
    {
        int limit = replyLimit;
        byte[] reply = RenderReply(id, result with { Image = null });
        omitted = false;
        if (result.Image is { } png)
        {
            long text = Base64Length(png);
            if (reply.Length + ImageFieldOverhead + text <= limit)
            {
                return RenderReply(id, result);
            }

            omitted = true;
            reply = RenderReply(id, result with { Image = null, Stale = false, ImageOmitted = OmittedReason(text, limit) });
        }

        return reply.Length <= limit ? reply : XscnPreviewProtocol.Error(id, XscnPreviewProtocol.ReplyTooLarge);
    }

    private static long Base64Length(byte[] bytes) => (bytes.LongLength + 2) / 3 * 4;

    private static string OmittedReason(long text, long limit) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"the image is {MebibytesOf(text)} MiB as text, over the {MebibytesOf(limit)} MiB a reply can hold; ask for a smaller size or scale"
        );

    // Rounded up to whole MiB.
    private static long MebibytesOf(long bytes) => (bytes + Mebibyte - 1) / Mebibyte;

    // Asks for one draw and records the drawn-frame count it is asked at; headless with no image seam asks for none. With
    // scripts off it poses the scene's skeletons first, so a headless render poses too; the camera of a 3D scene that has
    // none is added here, a frame after the scene entered the tree, headless as well.
    private void AskDraw(ActiveRender current, ulong frame)
    {
        if (!current.Scene.ScriptsRan)
        {
            XscnPreviewWorld.PoseSkeletons(current.Viewport);
        }

        current.OutsideView = XscnPreviewWorld.AddCamera(current.Viewport, current.Root);

        bool seam = imageSource is not null;
        current.Drawn = seam || !Headless();
        current.DrawFrame = frame;
        if (!current.Drawn)
        {
            return;
        }

        current.DrawnAtAsk = FramesDrawn();
        if (!seam)
        {
            XscnPreviewWorld.RequestParticles(current.Viewport, restoreSpeed: !current.Scene.ScriptsRan);
            current.Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
    }

    // A ViewportTexture's readback is never empty, drawn or not, so the image is read only once a frame was drawn since
    // the ask: the engine counts a drawn frame after its draw (main/main.cpp), and update once draws in the next draw.
    private bool DrawnSinceAsked(ActiveRender current) => current.Drawn && FramesDrawn() > current.DrawnAtAsk;

    private ulong FramesDrawn() => framesDrawnSource is { } source ? source() : (ulong)Engine.GetFramesDrawn();

    // The drawn image, the caller's to dispose, or null when there is none: the seam's image, else the SubViewport's texture's.
    private Image? ReadImage(SubViewport viewport)
    {
        Image? image = imageSource is { } source ? source(viewport) : TextureImage(viewport);
        if (image is null || !image.IsEmpty())
        {
            return image;
        }

        image.Dispose();
        return null;
    }

    private static Image? TextureImage(SubViewport viewport)
    {
        using ViewportTexture texture = viewport.GetTexture();
        return texture.GetImage();
    }

    // Keeps the PNG as the document's last good one on its connection, replacing the older, and drops the oldest until both
    // limits hold; null only drops the older. A connection that left, or a server that is stopping, keeps none.
    private void Store(PendingRender render, byte[]? png)
    {
        string document = render.Parameters.Document;
        lock (gate)
        {
            if (stopping || !connections.Contains(render.Connection))
            {
                return;
            }

            if (!lastImages.TryGetValue(render.Connection, out List<(string Document, byte[] Image)>? kept))
            {
                kept = [];
                lastImages[render.Connection] = kept;
            }

            kept.RemoveAll(entry => entry.Document == document);
            if (png is not null)
            {
                kept.Add((document, png));
            }

            while (kept.Count > MaxStoredImages || BytesOf(kept) > storedLimit)
            {
                kept.RemoveAt(0);
            }
        }
    }

    private static long BytesOf(List<(string Document, byte[] Image)> kept) => kept.Sum(entry => entry.Image.LongLength);

    private byte[]? LastImage(PendingRender render)
    {
        string document = render.Parameters.Document;
        lock (gate)
        {
            return lastImages.TryGetValue(render.Connection, out List<(string Document, byte[] Image)>? kept)
                ? kept.FindLast(entry => entry.Document == document).Image
                : null;
        }
    }

    private void RemoveDiscoveryFile()
    {
        if (discoveryFile is null)
        {
            return;
        }

        string path = discoveryFile;
        discoveryFile = null;
        if (XscnPreviewDiscovery.Delete(path) is { } failure)
        {
            GD.PushWarning($"godot-xaml: the preview server could not remove its discovery file {path}: {failure}");
        }
    }

    // The replies already handed to the outboxes are sent before the sockets close, within a bound.
    private static void Flush(Connection[] open)
    {
        foreach (Connection connection in open)
        {
            connection.CloseOutbox();
        }

        _ = WaitBounded(open.Select(connection => connection.Writing), FlushBound);
    }

    private void Close(Connection[] open, Task work)
    {
        try
        {
            stopSource.Cancel();
        }
        catch (AggregateException) { }

        listener?.Stop();
        listener?.Dispose();
        foreach (Connection connection in open)
        {
            // A cancellation callback that throws never keeps the stop from closing the rest.
            try
            {
                connection.Abort();
            }
            catch (AggregateException) { }
        }

        int bound = joinSeconds;
        if (WaitBounded([acceptLoop, work, .. open.Select(connection => connection.Serving)], TimeSpan.FromSeconds(bound)))
        {
            stopSource.Dispose();
            return;
        }

        GD.PushWarning($"godot-xaml: the preview server's connections and its last render did not all end within {bound} seconds of its stop.");
    }

    // The render in flight: its nodes, freed on every path, the frame it began on, the image's size over the layout's, and
    // its progress: the frame the draw was asked on, whether an image is read, the rects once collected, and how many objects
    // the preview's own camera left out.
    private sealed record ActiveRender(
        PendingRender Render,
        SubViewport Viewport,
        PreviewScene Scene,
        Node Root,
        XscnDocument Document,
        ulong StartFrame,
        Vector2 Ratio
    )
    {
        internal ulong? DrawFrame { get; set; }

        internal bool Drawn { get; set; }

        internal ulong DrawnAtAsk { get; set; }

        internal ImmutableArray<PreviewRect>? Rects { get; set; }

        internal int OutsideView { get; set; }
    }

    // What the main thread read of a render: the image, if any, or that the collect or the read threw.
    private sealed record RenderRead(Image? Image, bool Failed);

    // The render a worker is answering, and the worker.
    private sealed record Answering(PendingRender Render, Task Work);

    // What a render result says of its scene and its image: loaded or not, the PNG if any, whether it is the last good one,
    // and how many objects the preview's own camera left out.
    private sealed record RenderOutcome(bool Loaded, byte[]? Image, bool Stale, int OutsideView);

    // A queued render; its reply goes to its connection's outbox exactly once.
    private sealed class PendingRender(Connection connection, JsonElement id, PreviewRenderParams parameters)
    {
        private readonly System.Threading.Lock sync = new();

        private bool completed;

        internal Connection Connection => connection;

        internal JsonElement Id => id;

        internal PreviewRenderParams Parameters => parameters;

        internal long Sequence { get; set; }

        // A stop's own call returns only once the worker's reply, if that came first, is in the outbox the stop then closes.
        internal void Complete(byte[] reply)
        {
            lock (sync)
            {
                if (!completed)
                {
                    completed = true;
                    connection.Post(reply);
                }
            }
        }
    }

    // One client connection: its socket, its cancellation (linked to the server's) and its outbox, which one writer drains.
    private sealed class Connection(TcpClient client, CancellationTokenSource source) : IDisposable
    {
        private const int OutboxCapacity = 64;

        private readonly System.Threading.Lock sync = new();

        private bool disposed;

        private readonly Channel<byte[]> outbox = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(OutboxCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait }
        );

        internal CancellationToken Token { get; } = source.Token;

        internal NetworkStream Stream { get; } = client.GetStream();

        // The peer's port, read once at the accept: the client's own port.
        internal int RemotePort { get; } = client.Client.RemoteEndPoint is IPEndPoint remote ? remote.Port : 0;

        // Read and written under the server's lock.
        internal bool Authenticated { get; set; }

        internal Task Writing { get; set; } = Task.CompletedTask;

        internal Task Serving { get; set; } = Task.CompletedTask;

        // The reader waits for room in the outbox.
        internal async Task SendAsync(byte[] reply) => await outbox.Writer.WriteAsync(reply, Token).ConfigureAwait(false);

        // The caller never waits: a full or closed outbox closes the connection instead.
        internal void Post(byte[] reply)
        {
            if (!outbox.Writer.TryWrite(reply))
            {
                Abort();
            }
        }

        internal void CloseOutbox() => outbox.Writer.TryComplete();

        internal async Task WriteLoopAsync()
        {
            try
            {
                while (await outbox.Reader.WaitToReadAsync(Token).ConfigureAwait(false))
                {
                    while (outbox.Reader.TryRead(out byte[]? reply))
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
                        timeout.CancelAfter(WriteTimeout);
                        await XscnPreviewFraming.WriteAsync(Stream, reply, timeout.Token).ConfigureAwait(false);
                    }
                }

                client.Client.Shutdown(SocketShutdown.Send);
            }
            catch (Exception exception) when (IsConnectionEnd(exception))
            {
                Abort();
            }
        }

        // Does nothing once the connection is disposed, so it never cancels a disposed source.
        internal void Abort()
        {
            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                try
                {
                    source.Cancel();
                }
                catch (AggregateException) { }

                client.Dispose();
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                client.Dispose();
                source.Dispose();
            }
        }
    }
}
