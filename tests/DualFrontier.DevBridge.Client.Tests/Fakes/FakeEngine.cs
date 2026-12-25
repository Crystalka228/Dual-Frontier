using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client.Tests.Fakes;

/// <summary>
/// A stand-in for the engine's end of the socket, written from the contract structs with its own
/// framing: one client at a time, a second one closed at once. Every operation has a healthy answer;
/// <see cref="On"/> replaces one.
/// </summary>
internal sealed class FakeEngine : IDisposable
{
    private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly ConcurrentDictionary<DevBridgeOp, Action<FakeRequest, FakeConnection>> _overrides = new();
    private FakeConnection? _current;
    private int _served;

    /// <param name="socketPath">Where it listens.</param>
    /// <param name="prepare">Runs before a client can connect.</param>
    public FakeEngine(string socketPath, Action<FakeEngine>? prepare = null)
    {
        SocketPath = socketPath;
        prepare?.Invoke(this);
        _listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        _listener.Listen(4);
        _ = Task.Run(AcceptAsync);
    }

    public string SocketPath { get; }

    public ConcurrentQueue<FakeRequest> Requests { get; } = new();

    /// <summary>Called when the client asks to quit, after the reply.</summary>
    public Action? Quit { get; set; }

    public int Paused { get; set; }

    /// <summary>No scene runs: the state says so, and what asks the simulation is refused.</summary>
    public bool InMenu { get; set; }

    /// <summary>The number of the scene that runs, when one does.</summary>
    public int Scene { get; set; } = 1;

    /// <summary>
    /// How many connections to close at once before one is served, as an engine does that has not yet
    /// noticed that its last client left.
    /// </summary>
    public int TurnAway { get; set; }

    public long Tick { get; set; } = 7;

    public void On(DevBridgeOp op, Action<FakeRequest, FakeConnection> handler) => _overrides[op] = handler;

    public FakeRequest Last(DevBridgeOp op) => Requests.Last(r => r.Op == op);

    public void Dispose()
    {
        _listener.Dispose();
        _current?.Close();
        try
        {
            File.Delete(SocketPath);
        }
        catch (IOException)
        {
        }
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            Socket socket;
            try
            {
                socket = await _listener.AcceptAsync();
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                return;
            }

            if (TurnAway > 0)
            {
                TurnAway--;
                socket.Dispose();
                continue;
            }

            if (Interlocked.CompareExchange(ref _served, 1, 0) != 0)
            {
                socket.Dispose();
                continue;
            }

            _current = new FakeConnection(socket);
            _ = Task.Run(() => Serve(socket, _current));
        }
    }

    private void Serve(Socket socket, FakeConnection connection)
    {
        try
        {
            byte[] header = new byte[16];
            while (Fill(socket, header))
            {
                DevBridgeMessage message = MemoryMarshal.Read<DevBridgeMessage>(header);
                byte[] payload = new byte[message.PayloadLength];
                if (!Fill(socket, payload))
                {
                    break;
                }

                FakeRequest request = new(message.Op, message.RequestId, payload);
                Requests.Enqueue(request);
                if (_overrides.TryGetValue(message.Op, out Action<FakeRequest, FakeConnection>? handler))
                {
                    handler(request, connection);
                }
                else
                {
                    Healthy(request, connection);
                }
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
        }
        finally
        {
            connection.Close();
            Interlocked.Exchange(ref _served, 0);
        }
    }

    private static bool Fill(Socket socket, byte[] buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = socket.Receive(buffer.AsSpan(total));
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    public void Healthy(FakeRequest request, FakeConnection connection)
    {
        if (InMenu
            && DevBridgeContract.GroupOf(request.Op) is DevBridgeContract.GroupSim or DevBridgeContract.GroupNativeSim)
        {
            connection.Refuse(request, DevBridgeStatus.ErrInvalidState, "No scene runs.");
            return;
        }

        switch (request.Op)
        {
            case DevBridgeOp.Hello:
                connection.Reply(request, Bytes(new DevBridgeHello
                {
                    ContractVersion = DevBridgeContract.PackedVersion,
                    AbiVersion = 0x00010000,
                    ProcessId = 4242,
                    HasNativeProvider = 1,
                }));
                break;
            case DevBridgeOp.Status:
                connection.Reply(request, Utf8(StatusJson(Tick, Paused != 0, scene: InMenu ? NoScene : SceneJson(Scene))));
                break;
            case DevBridgeOp.LogTail:
                connection.Reply(request, Utf8("[Mod:a] loaded\n[Mod:b] loaded\n"));
                break;
            case DevBridgeOp.SimState:
                connection.Reply(request, Sim(Tick, (uint)Paused, 0));
                break;
            case DevBridgeOp.SimPause:
                Paused = 1;
                connection.Reply(request, Sim(Tick, 1, 0));
                break;
            case DevBridgeOp.SimResume:
                Paused = 0;
                connection.Reply(request, Sim(Tick, 0, 0));
                break;
            case DevBridgeOp.SimStep:
                uint ticks = MemoryMarshal.Read<DevBridgeSimStepRequest>(request.Payload).Ticks;
                Tick += ticks;
                connection.Reply(request, Sim(Tick, 1, ticks));
                break;
            case DevBridgeOp.ComponentRead:
                connection.Reply(request, Utf8(
                    "{\"entity\":{\"index\":3,\"version\":2},\"component\":\"Game.PositionComponent\"," +
                    "\"owner\":\"mod.core\",\"fields\":{\"X\":4,\"Y\":\"NaN\"},\"later\":true}"));
                break;
            case DevBridgeOp.EntityQuery:
                connection.Reply(request, Entities(12, Packed(1, 1), Packed(5, 3)));
                break;
            case DevBridgeOp.ComponentList:
                connection.Reply(request, Utf8(
                    "[{\"id\":1,\"name\":\"Game.PositionComponent\",\"owner\":\"mod.core\",\"size\":8,\"rows\":50}]"));
                break;
            case DevBridgeOp.WorldEntityCount:
                connection.Reply(request, Bytes(new DevBridgeEntityCount { Alive = 51 }));
                break;
            case DevBridgeOp.WorldComponentTypes:
                connection.Reply(request, ListOf(
                    2,
                    new DevBridgeComponentType { TypeId = 1, ComponentSize = 8, RowCount = 50 },
                    new DevBridgeComponentType { TypeId = 2, ComponentSize = 4, RowCount = 3 }));
                break;
            case DevBridgeOp.WorldEntitiesWith:
                connection.Reply(request, Entities(2, Packed(9, 1)));
                break;
            case DevBridgeOp.WorldComponentBytes:
                connection.Reply(request, new byte[] { 1, 2, 3, 4 });
                break;
            case DevBridgeOp.WorldFields:
                connection.Reply(request, FieldList(("heat", 4u, 3u, 4u), ("oxygen", 2u, 2u, 1u)));
                break;
            case DevBridgeOp.FrameCapture:
                connection.Reply(request, Frame(2, 2, Tick, 100, DevBridgeContract.FormatBgra8Srgb));
                break;
            case DevBridgeOp.CameraGet:
                connection.Reply(request, Camera(10, 20, 2));
                break;
            case DevBridgeOp.CameraSet:
                DevBridgeCameraSetRequest set = MemoryMarshal.Read<DevBridgeCameraSetRequest>(request.Payload);
                connection.Reply(request, Camera(set.X, set.Y, set.Zoom));
                break;
            case DevBridgeOp.InputKey:
                connection.Reply(request, Bytes(new DevBridgeInputSent { Events = 2, Taken = 0 }));
                break;
            case DevBridgeOp.InputMouse:
                connection.Reply(request, Bytes(new DevBridgeInputSent { Events = 3, Taken = 3 }));
                break;
            case DevBridgeOp.Quit:
                connection.Reply(request);
                connection.Close();
                Quit?.Invoke();
                break;
            default:
                connection.Refuse(request, DevBridgeStatus.ErrUnsupported, "unknown");
                break;
        }
    }

    public const string FirstScene = "\"scene\":{\"running\":true,\"started\":1},";

    public static string SceneJson(int started) => $"\"scene\":{{\"running\":true,\"started\":{started}}},";

    public const string NoScene = "\"scene\":{\"running\":false,\"started\":0},";

    /// <summary>The scene is empty for an engine that does not know the key.</summary>
    public static string StatusJson(
        long tick, bool paused, string health = "normal", string reasons = "[]", string scene = FirstScene)
        => $"{{{scene}\"tick\":{tick},\"paused\":{(paused ? "true" : "false")},\"health\":\"{health}\",\"reasons\":{reasons}," +
           "\"mods\":[{\"id\":\"mod.core\",\"version\":\"1.0.0\",\"state\":\"active\",\"fault\":null}]," +
           "\"systems\":[{\"name\":\"Needs\",\"phase\":0,\"owner\":\"mod.core\"}]}";

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    public static ulong Packed(uint index, uint version) => ((ulong)version << 32) | index;

    public static byte[] Bytes<T>(T value) where T : unmanaged
    {
        byte[] bytes = new byte[Marshal.SizeOf<T>()];
        MemoryMarshal.Write(bytes.AsSpan(), in value);
        return bytes;
    }

    public static byte[] Sim(long tick, uint owners, uint ran)
        => Bytes(new DevBridgeSimState { Tick = tick, PauseOwners = owners, TicksRun = ran });

    public static byte[] Camera(float x, float y, float zoom)
        => Bytes(new DevBridgeCamera { X = x, Y = y, Zoom = zoom, ViewportWidth = 1280, ViewportHeight = 720 });

    public static byte[] ListOf<T>(uint total, params T[] items) where T : unmanaged
    {
        System.Collections.Generic.List<byte> parts = new(
            Bytes(new DevBridgeList { Count = (uint)items.Length, Total = total }));
        foreach (T item in items)
        {
            parts.AddRange(Bytes(item));
        }

        return parts.ToArray();
    }

    public static byte[] Entities(uint total, params ulong[] entities) => ListOf(total, entities);

    public static byte[] FieldList(params (string Name, uint Width, uint Height, uint Cell)[] fields)
    {
        System.Collections.Generic.List<byte> parts = new(
            Bytes(new DevBridgeList { Count = (uint)fields.Length, Total = (uint)fields.Length }));
        foreach ((string name, uint width, uint height, uint cell) in fields)
        {
            byte[] text = Utf8(name);
            int record = (20 + text.Length + 3) / 4 * 4;
            parts.AddRange(Bytes(new DevBridgeField
            {
                RecordSize = (uint)record, Width = width, Height = height, CellSize = cell, NameLength = (uint)text.Length,
            }));
            parts.AddRange(text);
            parts.AddRange(new byte[record - 20 - text.Length]);
        }

        return parts.ToArray();
    }

    /// <summary>A frame whose pixel (x, y) is red 10x, green 20y and blue 200, with a row padding of 4.</summary>
    public static byte[] Frame(int width, int height, long tick, long index, uint format)
    {
        int row = width * 4 + 4;
        byte[] pixels = new byte[row * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = y * row + x * 4;
                bool bgra = format == DevBridgeContract.FormatBgra8Srgb;
                pixels[at + (bgra ? 2 : 0)] = (byte)(10 * x);
                pixels[at + 1] = (byte)(20 * y);
                pixels[at + (bgra ? 0 : 2)] = 200;
                pixels[at + 3] = 17;
            }
        }

        byte[] head = Bytes(new DevBridgeFrame
        {
            Width = (uint)width, Height = (uint)height, RowBytes = (uint)row, Format = format, Tick = tick, FrameIndex = index,
        });
        return head.Concat(pixels).ToArray();
    }
}
