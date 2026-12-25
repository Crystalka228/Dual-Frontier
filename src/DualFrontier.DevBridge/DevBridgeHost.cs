using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge;

/// <summary>
/// The bridge inside a running engine: the socket of <c>df_devbridge.h</c>, and the way of each request
/// to the thread of its group. One tool at a time.
///
/// <para>
/// Threads: one accepts, one reads the connection and answers the group of any thread itself, one
/// writes the replies and drops what waited too long. The simulation groups are work posted to
/// <see cref="GameLoop"/>; the main group runs inside <see cref="ServeMainThread"/>. No engine thread ever
/// waits for a tool: it leaves its reply in a queue.
/// </para>
///
/// <para>
/// The socket, the connection, the queues and the threads live as long as this object. A scene comes with
/// <see cref="Attach"/> and goes with <see cref="Detach"/>, both on the main thread. After the second nothing here
/// holds the scene or posts to its loop but the work that its simulation thread has begun, and that ends with
/// the fence of the session.
/// </para>
///
/// <para>
/// One lock guards all of it. It is a leaf: nothing runs under it but the bookkeeping here
/// (CONCURRENCY_AND_MEMORY_MODEL section 5.2, laws).
/// </para>
/// </summary>
internal sealed class DevBridgeHost
{
    /// <summary>
    /// Requests taken from the socket and still without an answer. At the limit the host stops reading, and the
    /// tool waits in its own write.
    /// </summary>
    internal const int MaxRequestsInFlight = 32;

    // How long this class waits for one of its own threads. They are background threads, so one that
    // hangs does not hold the process.
    private static readonly TimeSpan ThreadWait = TimeSpan.FromMilliseconds(500);

    // How often a reader that may take no more looks whether its tool is still there. Well below
    // ThreadWait, so that the next tool does not find the place taken.
    private static readonly TimeSpan LeavingCheck = TimeSpan.FromMilliseconds(50);

    private readonly object _gate = new();
    private readonly DevBridgeOptions _options;
    private readonly ManagedProvider _managed;
    private readonly DevBridgeProvider _managedTable;
    private readonly Socket _listener;
    private readonly Thread _acceptor;
    private readonly Thread _writer;

    // Everything below is guarded by the gate.

    // Requests that no thread works on, in the order they came and so by rising deadline. Taking one out
    // decides its fate once: begun, dropped, or left behind by its tool.
    private readonly List<BridgeRequest> _waiting = new();
    private readonly Queue<BridgeReply> _replies = new();
    private BridgeClient? _client;
    private int _inFlight;
    private int _running;
    private bool _opened;
    private bool _closing;
    private bool _quitAsked;
    private bool _released;

    // The hold belongs to the tool, so it passes from one scene to the next.
    private bool _toolHoldsThePause;

    // The reading threads that work on a request since the scene last changed.
    private ReadersAtWork _readers = new();

    // Belongs to the main thread: the picture that was asked of the window and has not come. Between two
    // frames it stands among the waiting ones, so it can be dropped like them.
    private BridgeRequest? _openPicture;

    private DevBridgeHost(DevBridgeOptions options, IBridgeScreen screen, LogLines log)
    {
        _options = options;
        _opened = options.StartInMenu;
        _toolHoldsThePause = options.StartPaused;
        _listener = BridgeSocket.Listen(options.SocketPath);
        _managed = new ManagedProvider(screen, log) { HasNativeProvider = DevBridgeNative.LibraryHasTheNativeProvider() };
        _managedTable = new DevBridgeProvider(_managed.Table);
        _acceptor = new Thread(AcceptClients) { Name = "DevBridgeAccept", IsBackground = true };
        _writer = new Thread(WriteReplies) { Name = "DevBridgeReplies", IsBackground = true };
    }

    /// <summary>
    /// Makes the socket and starts to serve it, with no scene yet. Call it on the main thread, when a frame can
    /// be drawn. An engine that starts in its menu takes a tool at once; any other keeps it waiting for the first
    /// turn of its first scene, or for the end of one that never got a turn, so that no tool is told that none runs
    /// while one is on its way.
    /// </summary>
    /// <exception cref="DevBridgeRefusedException">The socket cannot be made at that path.</exception>
    public static DevBridgeHost Open(DevBridgeOptions options, IBridgeScreen screen, LogLines log)
    {
        var host = new DevBridgeHost(options, screen, log);
        host._acceptor.Start();
        host._writer.Start();
        return host;
    }

    /// <summary>
    /// The same with a scene that is there already; see <see cref="Attach"/>. When that one is refused nothing stays
    /// open, because the caller has no host to close.
    /// </summary>
    /// <exception cref="DevBridgeRefusedException">The socket cannot be made at that path.</exception>
    /// <exception cref="InvalidOperationException">The loop of the session runs already.</exception>
    public static DevBridgeHost Open(
        DevBridgeOptions options, EngineSession session, IBridgeScreen screen, LogLines log)
    {
        DevBridgeHost host = Open(options, screen, log);
        try
        {
            host.Attach(session);
        }
        catch
        {
            host.Close();
            throw;
        }
        return host;
    }

    /// <summary>
    /// Serves a scene from now on. Call it on the main thread before the loop of the session starts: a pause that
    /// the tool holds is taken ahead of the first tick. The session before must be detached and closed. After
    /// <see cref="Close"/> it does nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">The loop runs already, or another scene is attached.</exception>
    public void Attach(EngineSession session)
    {
        if (session.Loop.HasStarted)
            throw new InvalidOperationException("The bridge takes a scene only before its loop starts.");
        if (_managed.Scene is not null)
            throw new InvalidOperationException("The bridge serves a scene already; detach that one first.");

        bool startsHeld;
        lock (_gate)
        {
            if (_closing)
                return;
            startsHeld = _toolHoldsThePause;
        }

        // Posted before any reader can see the scene, so it runs ahead of all that a tool asks.
        var scene = new BridgeScene(session.Loop, session.OpenProbe(), startsHeld);
        session.Loop.Post(() => BeginOnSimulationThread(scene));
        ChangeScene(scene);
    }

    /// <summary>
    /// Lets go of the scene. Call it on the main thread before the session is closed, also from inside
    /// <see cref="ServeMainThread"/>, when a key that a tool sent ends the scene. What waits for the simulation is
    /// answered; what the simulation thread has begun runs on, and is not waited for. Harmless without a scene.
    /// </summary>
    public void Detach() => ChangeScene(null);

    /// <summary>
    /// Whether a tool asked the engine to end. True only once its reply is out, so the main loop may
    /// leave at once.
    /// </summary>
    public bool QuitAsked
    {
        get
        {
            lock (_gate)
                return _quitAsked;
        }
    }

    /// <summary>
    /// Runs what waits for the main thread. Call it once before every frame: what it answers is on the
    /// screen or in the picture of a later request.
    /// </summary>
    public void ServeMainThread()
    {
        if (_openPicture is not null)
            GoOnWithPicture(_openPicture);

        // Bounded, so that a tool that never stops asking cannot keep the frame from being drawn.
        for (int i = 0; i < MaxRequestsInFlight; i++)
        {
            if (NextForMainThread() is not { } request)
                return;
            if (Ask(request, CallManaged) is { } reply)
            {
                Finish(reply);
                continue;
            }

            // The frame is drawn before anything else is done, so that it does not show what was asked
            // behind the picture.
            PutBack(request);
            _openPicture = request;
            return;
        }
    }

    /// <summary>
    /// Asks for the open picture again. When its frame was lost the others pass it, because the next one
    /// may be lost as well.
    /// </summary>
    private void GoOnWithPicture(BridgeRequest picture)
    {
        if (TryBegin(picture))
        {
            if (Ask(picture, CallManaged) is not { } reply)
            {
                PutBack(picture);
                return;
            }
            Finish(reply);
        }

        // It was answered, or dropped since the last frame.
        _openPicture = null;
        _managed.ForgetPicture();
    }

    /// <summary>
    /// Ends the connection, removes the socket and drops what waits. For the main thread. It does not
    /// wait for the simulation thread, so it may be called while a long step runs, and it does not throw:
    /// the release of the session follows. The pause of the bridge stays as it is.
    /// </summary>
    public void Close()
    {
        BridgeClient? client;
        lock (_gate)
        {
            if (_closing)
                return;
            _closing = true;
            _inFlight -= _waiting.Count;
            _waiting.Clear();
            Monitor.PulseAll(_gate);
        }

        // Nothing waits any more, so nobody is told that the scene has ended: the connection ends.
        Detach();

        try
        {
            _listener.Dispose();
        }
        catch (Exception ex)
        {
            Report("the socket was not closed cleanly", ex);
        }

        // It writes the replies that are ready first, the one of a quit among them.
        _writer.Join(ThreadWait);
        lock (_gate)
            client = _client;
        if (client is not null)
            End(client);
        _acceptor.Join(ThreadWait);
        ReleaseProviderWhenUnused();
    }

    /// <summary>
    /// Puts a scene, or none, in the place of the present one. When it returns, no reading thread works on the
    /// one before or will post to its loop. The wait is short: a reader asks for an answer that needs no other
    /// thread, or posts its work, and touches no socket meanwhile. Those that begin after the change are not
    /// waited for, so a tool that never stops asking cannot make it long.
    /// </summary>
    private void ChangeScene(BridgeScene? next)
    {
        // Ahead of the gate, which is a leaf: it asks the window.
        _managed.SettlePicture();
        lock (_gate)
        {
            ReadersAtWork before = _readers;
            _readers = new ReadersAtWork();

            // A scene whose loop never ran would else keep every tool waiting for its first turn.
            if (next is null && _managed.Scene is not null)
                _opened = true;
            _managed.Scene = next;
            if (next is null)
                AnswerWhatWaitsForTheSimulation();
            Monitor.PulseAll(_gate);
            while (before.Count > 0)
                Monitor.Wait(_gate);
        }
    }

    // Under the gate. Whoever takes a request out of the waiting ones owns it, so none of these is begun later.
    private void AnswerWhatWaitsForTheSimulation()
    {
        for (int i = 0; i < _waiting.Count;)
        {
            BridgeRequest request = _waiting[i];
            if (!IsForTheSimulation(request.Op))
            {
                i++;
                continue;
            }
            _waiting.RemoveAt(i);
            _replies.Enqueue(Refusal(
                request, DevBridgeStatus.ErrInvalidState,
                "The scene ended before the request was begun. It did nothing, and no scene runs now."));
        }
    }

    /// <summary>
    /// The first turn of the simulation thread of a scene. No tool is served before that of the first one, unless
    /// the engine started in its menu or that scene ended without a turn.
    /// </summary>
    private int BeginOnSimulationThread(BridgeScene scene)
    {
        scene.TakeHold();
        lock (_gate)
        {
            _opened = true;
            Monitor.PulseAll(_gate);
        }
        return 0;
    }

    private void AcceptClients()
    {
        lock (_gate)
        {
            while (!_opened && !_closing)
                Monitor.Wait(_gate);
        }

        while (true)
        {
            BridgeClient client;
            try
            {
                client = new BridgeClient(_listener.Accept(), _options.RequestTimeout);
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    if (_closing)
                        return;
                }
                Report("a connection was not accepted", ex);
                Thread.Sleep(ThreadWait);
                continue;
            }

            if (TryAdmit(client))
                new Thread(() => ReadRequests(client)) { Name = "DevBridgeRead", IsBackground = true }.Start();
            else
                client.Close();
        }
    }

    /// <summary>
    /// Makes the connection the present one. False when a tool is there already. One that has just left
    /// must not cost the next its place, so its reading thread gets time to see that.
    /// </summary>
    private bool TryAdmit(BridgeClient client)
    {
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            BridgeClient? present;
            lock (_gate)
            {
                if (_closing)
                    return false;
                present = _client;
                if (present is null)
                {
                    _client = client;
                    return true;
                }
            }

            // Input that stays belongs to a tool that waits for room, so this ends.
            if (!present.HasInput() || Stopwatch.GetElapsedTime(start) >= ThreadWait)
                return false;
            Thread.Sleep(1);
        }
    }

    private void ReadRequests(BridgeClient client)
    {
        try
        {
            while (client.TryRead(out DevBridgeMessage header, out byte[]? payload)
                   && TryTake(client, header, payload))
            {
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The connection is gone.
        }
        catch (Exception ex)
        {
            Report("the connection ends", ex);
        }
        End(client);
    }

    /// <summary>
    /// Hands a request to its thread. False when the connection or the host ends. It is never inlined: the scene
    /// lies in its frame, and the caller would go on to wait for the next message with that frame, so a silent
    /// tool would keep a scene that ended.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryTake(BridgeClient client, DevBridgeMessage header, byte[]? payload)
    {
        if (Enter(client, header, payload) is not { } entry)
            return false;
        try
        {
            HandOver(entry, payload is not null);
        }
        finally
        {
            lock (_gate)
            {
                entry.Readers.Count--;
                Monitor.PulseAll(_gate);
            }
        }
        return true;
    }

    private void HandOver(Entry entry, bool wasRead)
    {
        (BridgeRequest request, BridgeScene? scene, _) = entry;
        uint group = DevBridgeContract.GroupOf(request.Op);
        if (!wasRead)
            Finish(Refusal(request, DevBridgeStatus.ErrSizeMismatch));
        else if (group == DevBridgeContract.GroupAny)
            Finish(AskOnce(request, CallManaged));
        else if (IsForTheSimulation(request.Op))
        {
            if (scene is null)
                Finish(Refusal(request, DevBridgeStatus.ErrInvalidState, ManagedProvider.NoSceneRuns));
            else
                scene.Loop.Post(() => RunOnSimulationThread(request, scene));
        }
        else if (group != DevBridgeContract.GroupMain)
            Finish(Refusal(request, DevBridgeStatus.ErrUnsupported));
    }

    private static bool IsForTheSimulation(DevBridgeOp op)
        => DevBridgeContract.GroupOf(op) is DevBridgeContract.GroupNativeSim or DevBridgeContract.GroupSim;

    /// <summary>
    /// Counts a request as in flight, once there is room for it, and puts it among the waiting ones or
    /// begins it at once. Null when the connection or the host ends first. The scene is chosen in the same
    /// moment, and the caller counts among the readers of that scene until it has handed the request over.
    /// </summary>
    private Entry? Enter(BridgeClient client, DevBridgeMessage header, byte[]? payload)
    {
        while (true)
        {
            lock (_gate)
            {
                if (_inFlight >= MaxRequestsInFlight && !_closing && !client.HasEnded)
                    Monitor.Wait(_gate, LeavingCheck);
                if (_closing || client.HasEnded)
                    return null;
                if (_inFlight < MaxRequestsInFlight)
                {
                    long deadline = Stopwatch.GetTimestamp()
                                    + (long)(_options.RequestTimeout.TotalSeconds * Stopwatch.Frequency);
                    var request = new BridgeRequest(client, header, payload ?? [], deadline);
                    var entry = new Entry(request, _managed.Scene, _readers);
                    _readers.Count++;
                    _inFlight++;
                    bool waits = payload is not null
                                 && (IsForTheSimulation(header.Op)
                                     ? entry.Scene is not null
                                     : DevBridgeContract.GroupOf(header.Op) == DevBridgeContract.GroupMain);
                    if (!waits)
                    {
                        _running++;
                        return entry;
                    }
                    _waiting.Add(request);

                    // The reply thread learns of the new deadline.
                    Monitor.PulseAll(_gate);
                    return entry;
                }
            }

            // Nobody reads now, so nobody meets the end of the stream behind the bytes that wait.
            if (client.HasLeft())
                return null;
        }
    }

    private int RunOnSimulationThread(BridgeRequest request, BridgeScene scene)
    {
        if (!TryBegin(request))
            return 0;
        BridgeReply reply = DevBridgeContract.GroupOf(request.Op) == DevBridgeContract.GroupSim
            ? AskOnce(request, CallManaged)
            : AskOnce(request, (BridgeRequest asked, ref byte[] buffer, out int length, out string? why) =>
                CallNative(scene.Probe, asked, ref buffer, out length, out why));

        // Read here and not when the scene goes, because a request that has begun may end behind that.
        lock (_gate)
            _toolHoldsThePause = (scene.Loop.PauseOwners & PauseOwners.Bridge) != 0;

        // The process ends when this work returns, so no reply may speak of an engine that goes on. The
        // tool sees the connection end.
        if (scene.Loop.TickThrew)
            Abandon(request);
        else
            Finish(reply);
        return 0;
    }

    private BridgeRequest? NextForMainThread()
    {
        lock (_gate)
        {
            // Pictures are taken one after the other: one that is open holds up those behind it.
            BridgeRequest? next = _waiting.Find(request =>
                DevBridgeContract.GroupOf(request.Op) == DevBridgeContract.GroupMain
                && (_openPicture is null || request.Op != _openPicture.Op));
            return next is not null && TryBegin(next) ? next : null;
        }
    }

    /// <summary>Claims a request for the thread that calls. False when it has been dropped.</summary>
    private bool TryBegin(BridgeRequest request)
    {
        lock (_gate)
        {
            if (!_waiting.Remove(request))
                return false;
            _running++;
            return true;
        }
    }

    /// <summary>
    /// Lets a begun request wait again, for the same call on the next turn of its thread. Its deadline
    /// stays, so it is answered in the end even when that turn never comes.
    /// </summary>
    private void PutBack(BridgeRequest request)
    {
        lock (_gate)
        {
            if (!_closing && !request.Client.HasEnded)
            {
                _running--;
                int later = _waiting.FindIndex(other => other.Deadline > request.Deadline);
                _waiting.Insert(later < 0 ? _waiting.Count : later, request);
                Monitor.PulseAll(_gate);
                return;
            }
        }
        Abandon(request);
    }

    /// <summary>Forgets a begun request without a reply.</summary>
    private void Abandon(BridgeRequest request)
    {
        lock (_gate)
        {
            _running--;
            _inFlight--;
            Monitor.PulseAll(_gate);
        }
        ReleaseProviderWhenUnused();
    }

    /// <summary>Asks a provider that has no reason to let its thread go on first.</summary>
    private static BridgeReply AskOnce(BridgeRequest request, ProviderCall call)
        => Ask(request, call) ?? Refusal(request, DevBridgeStatus.CondPending);

    /// <summary>
    /// The reply of the provider. Null when it needs its thread to go on first; the same call is then
    /// repeated on the next turn of that thread.
    /// </summary>
    private static BridgeReply? Ask(BridgeRequest request, ProviderCall call)
    {
        try
        {
            byte[] buffer = new byte[4096];
            DevBridgeStatus status = call(request, ref buffer, out int length, out string? why);
            if (status == DevBridgeStatus.CondPending)
                return null;
            return status == DevBridgeStatus.Ok
                ? new BridgeReply(request, status, buffer, length)
                : Refusal(request, status, why);
        }
        catch (Exception ex)
        {
            return Refusal(request, DevBridgeStatus.FailProvider, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private DevBridgeStatus CallManaged(BridgeRequest request, ref byte[] buffer, out int length, out string? why)
    {
        DevBridgeStatus status = _managedTable.CallGrowing(request.Op, request.Payload, ref buffer, out length);
        why = ManagedProvider.LastExplanation;
        return status;
    }

    private static DevBridgeStatus CallNative(
        EngineProbe probe, BridgeRequest request, ref byte[] buffer, out int length, out string? why)
    {
        // The world and the table over it are lent for this turn and are asked for anew in the next.
        length = 0;
        why = null;
        if (!probe.TryGetWorld(out NativeWorld? world))
            return DevBridgeStatus.CondBusy;
        return DevBridgeNative.TryOpen(world, out DevBridgeProvider? native)
            ? native.CallGrowing(request.Op, request.Payload, ref buffer, out length)
            : DevBridgeStatus.ErrUnsupported;
    }

    private void Finish(BridgeReply reply)
    {
        lock (_gate)
        {
            _running--;
            _replies.Enqueue(reply);
            Monitor.PulseAll(_gate);
        }
        ReleaseProviderWhenUnused();
    }

    private static BridgeReply Refusal(BridgeRequest request, DevBridgeStatus status, string? why = null)
    {
        byte[] text = Encoding.UTF8.GetBytes(why ?? BridgeText.For(status));
        return new BridgeReply(request, status, text, text.Length);
    }

    private void WriteReplies()
    {
        while (NextReply() is { } reply)
        {
            Write(reply);
            lock (_gate)
            {
                _inFlight--;
                if (reply.Request.Op == DevBridgeOp.Quit && reply.Status == DevBridgeStatus.Ok)
                    _quitAsked = true;
                Monitor.PulseAll(_gate);
            }
        }
    }

    /// <summary>Waits for a reply; null when the host closes and none is left.</summary>
    private BridgeReply? NextReply()
    {
        lock (_gate)
        {
            while (true)
            {
                TimeSpan untilNextDeadline = DropLateRequests();
                if (_replies.TryDequeue(out BridgeReply? reply))
                    return reply;
                if (_closing)
                    return null;
                Monitor.Wait(_gate, untilNextDeadline);
            }
        }
    }

    /// <summary>
    /// Drops the requests whose thread, or whose frame, did not come in time. Whoever takes a request out
    /// of the waiting ones under the gate owns it, so a dropped one can no longer be begun.
    /// </summary>
    private TimeSpan DropLateRequests()
    {
        while (_waiting.Count > 0)
        {
            BridgeRequest oldest = _waiting[0];
            TimeSpan left = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), oldest.Deadline);
            if (left > TimeSpan.Zero)
                return left + TimeSpan.FromMilliseconds(1);
            _waiting.RemoveAt(0);
            _replies.Enqueue(Refusal(oldest, DevBridgeStatus.CondPending));
        }
        return Timeout.InfiniteTimeSpan;
    }

    private void Write(BridgeReply reply)
    {
        BridgeClient client = reply.Request.Client;
        lock (_gate)
        {
            if (client.HasEnded)
                return;
        }

        var header = new DevBridgeMessage
        {
            PayloadLength = (uint)reply.Length,
            Op = reply.Request.Op,
            RequestId = reply.Request.Id,
            Status = reply.Status,
        };
        try
        {
            client.Write(header, reply.Payload.AsSpan(0, reply.Length));
        }
        catch (Exception ex)
        {
            if (ex is not (SocketException or ObjectDisposedException))
                Report("a reply was not written", ex);
            End(client);
        }
    }

    /// <summary>
    /// Ends a connection from any thread, once. What its tool asked and nobody has begun is dropped; what
    /// has begun runs to its end without a reply. The rest of the engine stays as it is, the pause included.
    /// </summary>
    private void End(BridgeClient client)
    {
        lock (_gate)
        {
            if (client.HasEnded)
                return;
            client.HasEnded = true;
            if (_client == client)
                _client = null;
            _inFlight -= _waiting.RemoveAll(request => request.Client == client);
            Monitor.PulseAll(_gate);
        }
        client.Close();
    }

    // A call that is under way still uses the context of the table, so the last one out releases it.
    private void ReleaseProviderWhenUnused()
    {
        lock (_gate)
        {
            if (!_closing || _running > 0 || _released)
                return;
            _released = true;
        }
        _managed.Dispose();
    }

    private static void Report(string what, Exception ex)
    {
        EngineLog.Shared.Write(
            EngineLogLevel.Error, "devbridge", $"{what}: {ex.GetType().Name}: {ex.Message}", mark: "[DEVBRIDGE]");
    }

    private delegate DevBridgeStatus ProviderCall(
        BridgeRequest request, ref byte[] buffer, out int length, out string? why);

    /// <summary>A request that was taken, the scene that ran in that moment, and where its reader is counted.</summary>
    private readonly record struct Entry(BridgeRequest Request, BridgeScene? Scene, ReadersAtWork Readers);

    /// <summary>How many reading threads entered under one scene and have not left. Guarded by the gate.</summary>
    private sealed class ReadersAtWork
    {
        public int Count { get; set; }
    }
}
