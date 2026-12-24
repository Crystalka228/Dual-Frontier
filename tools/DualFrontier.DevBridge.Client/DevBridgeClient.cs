using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;

namespace DualFrontier.DevBridge.Client;

/// <summary>
/// One typed method for each operation of <c>df_devbridge.h</c>, over one connection to a running
/// engine. Calls may overlap: a status can be asked while a long step runs.
/// </summary>
public sealed class DevBridgeClient : IAsyncDisposable
{
    private static readonly TimeSpan ConnectSettle = TimeSpan.FromSeconds(3);

    private readonly BridgeConnection _connection;
    private readonly IEngineObserver? _observer;

    private DevBridgeClient(BridgeConnection connection, DevBridgeClientOptions options, IEngineObserver? observer)
    {
        _connection = connection;
        Options = options;
        _observer = observer;
    }

    /// <summary>Who answered HELLO.</summary>
    public EngineHello Engine { get; private set; } = null!;

    /// <summary>How long the next calls wait.</summary>
    public DevBridgeClientOptions Options { get; set; }

    /// <summary>The connection is gone and every further call says so; only a new client helps.</summary>
    public bool ConnectionEnded => _connection.Ended;

    /// <summary>Told of every operation the engine did, before the caller has the answer.</summary>
    internal Action<DevBridgeOp>? Answered { get; set; }

    /// <summary>Told of every other reply: the engine did not do what was asked, and its bridge answers.</summary>
    internal Action? Declined { get; set; }

    /// <summary>
    /// Attaches to the socket of a running engine and asks who it is. The engine serves one tool at a
    /// time and closes a second connection at once; that is tried again for a while, then answered as
    /// DF_COND_BUSY.
    /// </summary>
    public static async Task<BridgeResult<DevBridgeClient>> ConnectAsync(
        string socketPath,
        DevBridgeClientOptions? options = null,
        IEngineObserver? observer = null,
        CancellationToken cancellation = default)
    {
        options ??= new DevBridgeClientOptions();
        Stopwatch clock = Stopwatch.StartNew();
        int delay = 10;
        while (true)
        {
            BridgeConnection connection;
            try
            {
                connection = await BridgeConnection.OpenAsync(socketPath, cancellation).ConfigureAwait(false);
            }
            catch (SocketException ex)
            {
                EngineLoss loss = await DescribeAsync(
                    observer, $"nothing listens at {socketPath}: {ex.Message}", ConnectSettle, cancellation)
                    .ConfigureAwait(false);
                return BridgeResult<DevBridgeClient>.Lost(loss);
            }

            DevBridgeClient client = new(connection, options, observer);
            BridgeResult<EngineHello> hello;
            try
            {
                hello = await client
                    .SendAsync(DevBridgeOp.Hello, null, ReplyReader.Hello, options.ConnectTimeout, TimeSpan.Zero, cancellation)
                    .ConfigureAwait(false);
            }
            catch
            {
                // The caller has no client to dispose, and an open connection would keep the one place there is.
                await client.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            if (hello.IsOk && hello.Value!.ContractVersion >> 16 == DevBridgeContract.VersionMajor)
            {
                client.Engine = hello.Value;
                return BridgeResult<DevBridgeClient>.Ok(client);
            }

            await client.DisposeAsync().ConfigureAwait(false);
            if (hello.IsOk)
            {
                return BridgeResult<DevBridgeClient>.Broken(
                    $"the engine speaks contract {hello.Value!.Contract} and this tool {DevBridgeContract.VersionMajor}.x",
                    DevBridgeOp.Hello);
            }

            if (hello.Outcome != BridgeOutcome.Lost)
            {
                return hello.As<DevBridgeClient>();
            }

            // Closed before HELLO. With the engine running on, this is the bridge serving another tool,
            // or not yet having noticed that the last one left.
            if (observer is not null && !hello.Loss!.EngineAlive)
            {
                return BridgeResult<DevBridgeClient>.Lost(
                    await DescribeAsync(observer, hello.Message, ConnectSettle, cancellation).ConfigureAwait(false));
            }

            if (clock.Elapsed >= options.BusyDeadline)
            {
                return BridgeResult<DevBridgeClient>.Refused(
                    DevBridgeStatus.CondBusy,
                    "the bridge closed the connection before any reply: another tool is attached, or the engine is ending");
            }

            await Task.Delay(delay, cancellation).ConfigureAwait(false);
            delay = Math.Min(delay * 2, 250);
        }
    }

    public Task<BridgeResult<EngineHello>> HelloAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.Hello, default, ReplyReader.Hello, cancellation);

    public Task<BridgeResult<EngineStatus>> StatusAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.Status, default, ReplyReader.Status, cancellation);

    /// <summary>
    /// The last lines the engine logged, at most <paramref name="maxLines"/> (it keeps a limited number
    /// and may return fewer), only those that contain <paramref name="filter"/> when one is given.
    /// </summary>
    public Task<BridgeResult<IReadOnlyList<string>>> LogTailAsync(
        int maxLines, string? filter = null, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLines);
        byte[] text = Encoding.UTF8.GetBytes(filter ?? string.Empty);
        return CallAsync(
            DevBridgeOp.LogTail,
            Request(new DevBridgeLogTailRequest { MaxLines = (uint)maxLines, FilterLength = (uint)text.Length }, text),
            ReplyReader.Lines,
            cancellation);
    }

    public Task<BridgeResult<SimState>> SimStateAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.SimState, default, ReplyReader.Sim, cancellation);

    public Task<BridgeResult<SimState>> PauseAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.SimPause, default, ReplyReader.Sim, cancellation);

    public Task<BridgeResult<SimState>> ResumeAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.SimResume, default, ReplyReader.Sim, cancellation);

    /// <summary>
    /// Runs exactly <paramref name="ticks"/> ticks, 1 to <see cref="DevBridgeContract.MaxStepTicks"/>;
    /// the engine refuses others.
    /// </summary>
    public Task<BridgeResult<SimState>> StepAsync(int ticks, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        return CallAsync(
            DevBridgeOp.SimStep,
            Request(new DevBridgeSimStepRequest { Ticks = (uint)ticks }),
            ReplyReader.Sim,
            cancellation);
    }

    public Task<BridgeResult<ComponentValue>> ComponentReadAsync(
        EntityRef entity, string component, CancellationToken cancellation = default)
    {
        byte[] name = Encoding.UTF8.GetBytes(component);
        return CallAsync(
            DevBridgeOp.ComponentRead,
            Request(new DevBridgeComponentReadRequest { Entity = entity.Packed, NameLength = (uint)name.Length }, name),
            ReplyReader.Component,
            cancellation);
    }

    public Task<BridgeResult<EntityPage>> EntityQueryAsync(
        string component, int offset, int limit, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        byte[] name = Encoding.UTF8.GetBytes(component);
        return CallAsync(
            DevBridgeOp.EntityQuery,
            Request(
                new DevBridgeEntityQueryRequest { Offset = (uint)offset, Limit = (uint)limit, NameLength = (uint)name.Length },
                name),
            ReplyReader.Entities,
            cancellation);
    }

    public Task<BridgeResult<IReadOnlyList<ComponentInfo>>> ComponentListAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.ComponentList, default, ReplyReader.ComponentList, cancellation);

    public Task<BridgeResult<uint>> EntityCountAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.WorldEntityCount, default, ReplyReader.EntityCount, cancellation);

    public Task<BridgeResult<IReadOnlyList<ComponentTypeRow>>> ComponentTypesAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.WorldComponentTypes, default, ReplyReader.ComponentTypes, cancellation);

    public Task<BridgeResult<EntityPage>> EntitiesWithAsync(
        uint typeId, int offset, int limit, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return CallAsync(
            DevBridgeOp.WorldEntitiesWith,
            Request(new DevBridgeEntitiesWithRequest { TypeId = typeId, Offset = (uint)offset, Limit = (uint)limit }),
            ReplyReader.Entities,
            cancellation);
    }

    public Task<BridgeResult<byte[]>> ComponentBytesAsync(
        EntityRef entity, uint typeId, CancellationToken cancellation = default)
        => CallAsync(
            DevBridgeOp.WorldComponentBytes,
            Request(new DevBridgeComponentBytesRequest { Entity = entity.Packed, TypeId = typeId }),
            ReplyReader.Bytes,
            cancellation);

    public Task<BridgeResult<IReadOnlyList<GridField>>> FieldsAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.WorldFields, default, ReplyReader.Fields, cancellation);

    public Task<BridgeResult<FrameImage>> CaptureFrameAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.FrameCapture, default, ReplyReader.Frame, cancellation);

    public Task<BridgeResult<CameraView>> CameraAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.CameraGet, default, ReplyReader.Camera, cancellation);

    public Task<BridgeResult<CameraView>> SetCameraAsync(
        float x, float y, float zoom, CancellationToken cancellation = default)
        => CallAsync(
            DevBridgeOp.CameraSet,
            Request(new DevBridgeCameraSetRequest { X = x, Y = y, Zoom = zoom }),
            ReplyReader.Camera,
            cancellation);

    /// <summary>
    /// Changes the values that are given and leaves the others as they are; without any it only reads.
    /// </summary>
    public async Task<BridgeResult<CameraView>> AimCameraAsync(
        float? x, float? y, float? zoom, CancellationToken cancellation = default)
    {
        BridgeResult<CameraView> camera = await CameraAsync(cancellation).ConfigureAwait(false);
        if (!camera.IsOk || (x ?? y ?? zoom) is null)
        {
            return camera;
        }

        CameraView now = camera.Value!;
        return await SetCameraAsync(x ?? now.X, y ?? now.Y, zoom ?? now.Zoom, cancellation).ConfigureAwait(false);
    }

    /// <summary>Presses or releases a key of the game. The answer comes when the game has taken it.</summary>
    public Task<BridgeResult<InputSent>> SendKeyAsync(KeyInput input, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(input.Count);
        byte[] name = Encoding.UTF8.GetBytes(input.Key);
        return CallAsync(
            DevBridgeOp.InputKey,
            Request(
                new DevBridgeInputKeyRequest
                {
                    Action = input.Action, Modifiers = input.Modifiers, Count = (uint)input.Count,
                    NameLength = (uint)name.Length,
                },
                name),
            ReplyReader.InputSent,
            cancellation);
    }

    /// <summary>Moves the mouse of the game to a place in its window, and clicks or turns the wheel there.</summary>
    public Task<BridgeResult<InputSent>> SendMouseAsync(MouseInput input, CancellationToken cancellation = default)
        => CallAsync(
            DevBridgeOp.InputMouse,
            Request(new DevBridgeInputMouseRequest
            {
                X = input.X, Y = input.Y, Action = input.Action, Button = input.Button, Count = input.Count,
            }),
            ReplyReader.InputSent,
            cancellation);

    /// <summary>Asks the engine to end in good order; it answers first and then closes.</summary>
    public Task<BridgeResult<bool>> QuitAsync(CancellationToken cancellation = default)
        => CallAsync(DevBridgeOp.Quit, default, ReplyReader.Nothing, cancellation);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private static byte[] Request<T>(T head, ReadOnlySpan<byte> tail = default) where T : unmanaged
    {
        byte[] request = new byte[Marshal.SizeOf<T>() + tail.Length];
        MemoryMarshal.Write(request.AsSpan(), in head);
        tail.CopyTo(request.AsSpan(Marshal.SizeOf<T>()));
        return request;
    }

    private Task<BridgeResult<T>> CallAsync<T>(
        DevBridgeOp op, byte[]? request, Func<byte[], T> read, CancellationToken cancellation)
        => SendAsync(op, request, read, Options.ReplyTimeout, Options.LossSettle, cancellation);

    private async Task<BridgeResult<T>> SendAsync<T>(
        DevBridgeOp op,
        byte[]? request,
        Func<byte[], T> read,
        TimeSpan replyTimeout,
        TimeSpan lossSettle,
        CancellationToken cancellation)
    {
        Stopwatch clock = Stopwatch.StartNew();
        int delay = 10;
        while (true)
        {
            BridgeReply reply;
            try
            {
                reply = await _connection.SendAsync(op, request, replyTimeout, cancellation).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return BridgeResult<T>.Unresponsive(
                    $"no reply to {op} within {replyTimeout.TotalSeconds:0.###} seconds", EngineThreads.Of(op));
            }
            catch (ConnectionEndedException ex) when (ex.ProtocolViolation)
            {
                return BridgeResult<T>.Broken(ex.Message, op);
            }
            catch (ConnectionEndedException ex)
            {
                return BridgeResult<T>.Lost(
                    await DescribeAsync(_observer, ex.Message, lossSettle, cancellation).ConfigureAwait(false));
            }

            if (reply.Status == DevBridgeStatus.Ok)
            {
                try
                {
                    T value = read(reply.Payload);
                    Answered?.Invoke(op);
                    return BridgeResult<T>.Ok(value);
                }
                catch (InvalidDataException ex)
                {
                    return BridgeResult<T>.Broken($"the reply to {op} does not fit the contract: {ex.Message}", op);
                }
            }

            Declined?.Invoke();
            string explanation = Encoding.UTF8.GetString(reply.Payload);
            if (reply.Status != DevBridgeStatus.CondPending)
            {
                return BridgeResult<T>.Refused(reply.Status, explanation, op);
            }

            // The engine dropped the request without doing anything, so sending it again is safe.
            if (clock.Elapsed >= Options.PendingDeadline)
            {
                return BridgeResult<T>.NotTaken(
                    $"the engine did not take {op} within {Options.PendingDeadline.TotalSeconds:0.###} seconds" +
                    (explanation.Length == 0 ? string.Empty : ": " + explanation),
                    EngineThreads.Of(op));
            }

            await Task.Delay(delay, cancellation).ConfigureAwait(false);
            delay = Math.Min(delay * 2, 250);
        }
    }

    private static Task<EngineLoss> DescribeAsync(
        IEngineObserver? observer, string detail, TimeSpan settle, CancellationToken cancellation)
        => observer is null
            ? Task.FromResult(new EngineLoss(false, null, Array.Empty<string>(), detail))
            : observer.DescribeLossAsync(detail, settle, cancellation);
}
