using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using DualFrontier.Application.Loop;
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
    private readonly GameLoop _loop;
    private readonly EngineProbe _probe;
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

    // Belongs to the main thread: the picture that was asked of the window and has not come. Between two
    // frames it stands among the waiting ones, so it can be dropped like them.
    private BridgeRequest? _openPicture;

    private DevBridgeHost(DevBridgeOptions options, EngineSession session, IBridgeScreen screen, LogLines log)
    {
        _options = options;
        _loop = session.Loop;
        _probe = session.OpenProbe();
        _listener = BridgeSocket.Listen(options.SocketPath);
        _managed = new ManagedProvider(_loop, _probe, screen, log);
        _managedTable = new DevBridgeProvider(_managed.Table);
        _acceptor = new Thread(AcceptClients) { Name = "DevBridgeAccept", IsBackground = true };
        _writer = new Thread(WriteReplies) { Name = "DevBridgeReplies", IsBackground = true };
    }

    /// <summary>
    /// Makes the socket and starts to serve it. Call it on the main thread, when a frame can be drawn
    /// and before the loop starts: the bridge takes its pause ahead of the first tick.
    /// </summary>
    /// <exception cref="DevBridgeRefusedException">The socket cannot be made at that path.</exception>
    public static DevBridgeHost Open(
        DevBridgeOptions options, EngineSession session, IBridgeScreen screen, LogLines log)
    {
        var host = new DevBridgeHost(options, session, screen, log);
        host._loop.Post(host.BeginOnSimulationThread);
        host._acceptor.Start();
        host._writer.Start();
        return host;
    }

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

    /// <summary>The first turn of the simulation thread. No tool is served before it.</summary>
    private int BeginOnSimulationThread()
    {
        try
        {
            if (_options.StartPaused)
                _loop.PauseForBridge();
            _managed.HasNativeProvider =
                _probe.TryGetWorld(out NativeWorld? world) && DevBridgeNative.TryOpen(world, out _);
        }
        catch (Exception ex)
        {
            Report("the native provider cannot be used", ex);
        }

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

    /// <summary>Hands a request to its thread. False when the connection or the host ends.</summary>
    private bool TryTake(BridgeClient client, DevBridgeMessage header, byte[]? payload)
    {
        uint group = DevBridgeContract.GroupOf(header.Op);
        bool waits = payload is not null
                     && group is DevBridgeContract.GroupNativeSim
                         or DevBridgeContract.GroupSim
                         or DevBridgeContract.GroupMain;
        if (Enter(client, header, payload ?? [], waits) is not { } request)
            return false;

        if (payload is null)
            Finish(Refusal(request, DevBridgeStatus.ErrSizeMismatch));
        else if (group == DevBridgeContract.GroupSim)
            _loop.Post(() => RunOnSimulationThread(request, CallManaged));
        else if (group == DevBridgeContract.GroupNativeSim)
            _loop.Post(() => RunOnSimulationThread(request, CallNative));
        else if (group == DevBridgeContract.GroupAny)
            Finish(AskOnce(request, CallManaged));
        else if (!waits)
            Finish(Refusal(request, DevBridgeStatus.ErrUnsupported));
        return true;
    }

    /// <summary>
    /// Counts a request as in flight, once there is room for it, and puts it among the waiting ones or
    /// begins it at once. Null when the connection or the host ends first.
    /// </summary>
    private BridgeRequest? Enter(BridgeClient client, DevBridgeMessage header, byte[] payload, bool waits)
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
                    var request = new BridgeRequest(client, header, payload, deadline);
                    _inFlight++;
                    if (!waits)
                    {
                        _running++;
                        return request;
                    }
                    _waiting.Add(request);

                    // The reply thread learns of the new deadline.
                    Monitor.PulseAll(_gate);
                    return request;
                }
            }

            // Nobody reads now, so nobody meets the end of the stream behind the bytes that wait.
            if (client.HasLeft())
                return null;
        }
    }

    private int RunOnSimulationThread(BridgeRequest request, ProviderCall call)
    {
        if (!TryBegin(request))
            return 0;
        BridgeReply reply = AskOnce(request, call);

        // The process ends when this work returns, so no reply may speak of an engine that goes on. The
        // tool sees the connection end.
        if (_loop.TickThrew)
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

    private DevBridgeStatus CallNative(BridgeRequest request, ref byte[] buffer, out int length, out string? why)
    {
        // The world and the table over it are lent for this turn and are asked for anew in the next.
        length = 0;
        why = null;
        if (!_probe.TryGetWorld(out NativeWorld? world))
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
        try
        {
            Console.Error.WriteLine($"[DEVBRIDGE] {what}: {ex.GetType().Name}: {ex.Message}");
        }
        catch (Exception)
        {
            // There is no better place to report a broken log to.
        }
    }

    private delegate DevBridgeStatus ProviderCall(
        BridgeRequest request, ref byte[] buffer, out int length, out string? why);
}
