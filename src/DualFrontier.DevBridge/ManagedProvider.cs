using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using DualFrontier.Application.Loop;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.Core.Interop.Marshalling;

namespace DualFrontier.DevBridge;

/// <summary>
/// The provider of everything that has a name, a time or a picture: the groups 0x02xx to 0x04xx of
/// <c>df_devbridge.h</c>, which says what each operation takes, answers and may return. It is reached
/// through <see cref="Table"/>, like the native one, and like it does not check the thread. It lives as long as
/// the bridge; the scenes come and go in <see cref="Scene"/>.
/// </summary>
internal sealed unsafe class ManagedProvider : IDisposable
{
    internal const string NoSceneRuns = "No scene runs, so there is no simulation to ask.";

    // Why the last call on this thread was refused. The table has no place for a text.
    [ThreadStatic]
    private static string? s_explanation;

    private readonly IBridgeScreen _screen;
    private readonly LogLines _log;
    private readonly GCHandle _self;

    // A picture and its header are one message.
    private static readonly int s_maxPicturePixels =
        ((int)DevBridgeContract.MaxPayloadBytes - sizeof(DevBridgeFrame)) / 4;

    // The main thread writes them, any thread reads them.
    private volatile BridgeScene? _scene;
    private volatile int _scenesStarted;

    // The picture belongs to the main thread. It outlives a call whose buffer was too small.
    private bool _pictureRequested;
    private long _pictureTick;
    private ScreenPicture? _picture;

    public ManagedProvider(IBridgeScreen screen, LogLines log)
    {
        _screen = screen;
        _log = log;
        _self = GCHandle.Alloc(this);
        Table = new DevBridgeTable
        {
            StructSize = (uint)sizeof(DevBridgeTable),
            Version = DevBridgeContract.PackedVersion,
            Ctx = (void*)GCHandle.ToIntPtr(_self),
            Call = &Call,
        };
    }

    /// <summary>Must not be called after <see cref="Dispose"/>.</summary>
    public DevBridgeTable Table { get; }

    /// <summary>What the hello reply says about the native provider. Any thread may read it.</summary>
    public bool HasNativeProvider { get; init; }

    /// <summary>
    /// The scene that runs, or null. A call looks once and works on what it found, so the host has to know
    /// that no such call is left before the scene may go.
    /// </summary>
    public BridgeScene? Scene
    {
        get => _scene;
        set
        {
            if (value is not null)
                _scenesStarted++;
            _scene = value;
        }
    }

    /// <summary>Why the last call on this thread did not succeed, for a person; null when nobody said.</summary>
    public static string? LastExplanation => s_explanation;

    /// <summary>
    /// Gives up the picture asked for, so that the next request gets a new one. For the main thread, when
    /// the request behind it is over.
    /// </summary>
    public void ForgetPicture()
    {
        _pictureRequested = false;
        _picture = null;
    }

    /// <summary>
    /// Settles whose ticks an open picture tells. For the main thread, before <see cref="Scene"/> changes: a picture
    /// that is drawn already shows the scene that goes, and one that is not will not show it.
    /// </summary>
    public void SettlePicture()
    {
        if (!_pictureRequested)
            return;
        if (_screen.TryTakePicture(out _picture))
            _pictureRequested = false;
        else
            _pictureTick = 0;
    }

    public void Dispose() => _self.Free();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Call(
        void* ctx, uint op, void* request, uint requestLength, void* reply, uint capacity, uint* replyLength)
    {
        s_explanation = null;
        if (replyLength == null)
            return (int)DevBridgeStatus.ErrInvalidArgument;
        *replyLength = 0;
        if (ctx == null)
            return (int)DevBridgeStatus.ErrInvalidHandle;
        if ((request == null && requestLength > 0) || (reply == null && capacity > 0))
            return (int)DevBridgeStatus.ErrInvalidArgument;

        try
        {
            var provider = (ManagedProvider)GCHandle.FromIntPtr((IntPtr)ctx).Target!;
            var buffer = new ReplyBuffer(new Span<byte>(reply, (int)Math.Min(capacity, int.MaxValue)));
            DevBridgeStatus status = provider.Answer(
                (DevBridgeOp)op,
                new ReadOnlySpan<byte>(request, (int)Math.Min(requestLength, int.MaxValue)),
                ref buffer);
            if (status is DevBridgeStatus.Ok or DevBridgeStatus.CondBufferTooSmall)
                *replyLength = (uint)buffer.Length;
            return (int)status;
        }
        catch (Exception ex)
        {
            // The text and not the object: an exception out of a mod holds the load context of the mod.
            s_explanation = $"{ex.GetType().Name}: {ex.Message}";
            return (int)DevBridgeStatus.FailProvider;
        }
    }

    private DevBridgeStatus Answer(DevBridgeOp op, ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (DevBridgeContract.GroupOf(op) != DevBridgeContract.GroupSim)
            return AnswerWithoutTheSimulation(op, request, ref reply);
        return _scene is { } scene
            ? AnswerOfTheSimulation(scene, op, request, ref reply)
            : Refuse(DevBridgeStatus.ErrInvalidState, NoSceneRuns);
    }

    private static DevBridgeStatus AnswerOfTheSimulation(
        BridgeScene scene, DevBridgeOp op, ReadOnlySpan<byte> request, ref ReplyBuffer reply) => op switch
    {
        DevBridgeOp.SimState => SimState(request, ref reply, scene.Loop.ReadState),
        DevBridgeOp.SimPause => SimState(request, ref reply, scene.Loop.PauseForBridge),
        DevBridgeOp.SimResume => SimState(request, ref reply, scene.Loop.ResumeForBridge),
        DevBridgeOp.SimStep => SimStep(scene.Loop, request, ref reply),
        DevBridgeOp.ComponentRead => ComponentRead(scene.Probe, request, ref reply),
        DevBridgeOp.EntityQuery => EntityQuery(scene.Probe, request, ref reply),
        DevBridgeOp.ComponentList => ComponentList(scene.Probe, request, ref reply),
        _ => DevBridgeStatus.ErrUnsupported,
    };

    private DevBridgeStatus AnswerWithoutTheSimulation(
        DevBridgeOp op, ReadOnlySpan<byte> request, ref ReplyBuffer reply) => op switch
    {
        DevBridgeOp.Hello => Hello(request, ref reply),
        DevBridgeOp.Status => Status(request, ref reply),
        DevBridgeOp.LogTail => LogTail(request, ref reply),
        DevBridgeOp.FrameCapture => FrameCapture(request, ref reply),
        DevBridgeOp.CameraGet => CameraGet(request, ref reply),
        DevBridgeOp.CameraSet => CameraSet(request, ref reply),
        DevBridgeOp.InputKey => InputKey(request, ref reply),
        DevBridgeOp.InputMouse => InputMouse(request, ref reply),
        DevBridgeOp.Quit => request.IsEmpty ? DevBridgeStatus.Ok : DevBridgeStatus.ErrSizeMismatch,
        _ => DevBridgeStatus.ErrUnsupported,
    };

    private DevBridgeStatus Hello(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
        => !request.IsEmpty
            ? DevBridgeStatus.ErrSizeMismatch
            : reply.Write(new DevBridgeHello
            {
                ContractVersion = DevBridgeContract.PackedVersion,
                AbiVersion = DevBridgeNative.LibraryAbiVersion,
                ProcessId = (uint)Environment.ProcessId,
                HasNativeProvider = HasNativeProvider ? 1u : 0u,
            });

    private DevBridgeStatus Status(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
        => request.IsEmpty ? reply.Write(StatusJson.Write(_scene, _scenesStarted)) : DevBridgeStatus.ErrSizeMismatch;

    private DevBridgeStatus LogTail(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
        => TryReadHead(request, out DevBridgeLogTailRequest ask, out ReadOnlySpan<byte> text)
           && text.Length == ask.FilterLength
            ? reply.Write(Encoding.UTF8.GetBytes(_log.Tail(ask.MaxLines, Encoding.UTF8.GetString(text))))
            : DevBridgeStatus.ErrSizeMismatch;

    private static DevBridgeStatus SimState(
        ReadOnlySpan<byte> request, ref ReplyBuffer reply, Func<SimulationState> act)
    {
        if (!request.IsEmpty)
            return DevBridgeStatus.ErrSizeMismatch;
        DevBridgeStatus status = reply.Reserve(sizeof(DevBridgeSimState));
        if (status == DevBridgeStatus.Ok)
            reply.Append(ToReply(act(), ticksRun: 0));
        return status;
    }

    private static DevBridgeStatus SimStep(GameLoop loop, ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!TryReadHead(request, out DevBridgeSimStepRequest ask, out ReadOnlySpan<byte> rest) || !rest.IsEmpty)
            return DevBridgeStatus.ErrSizeMismatch;
        if (ask.Ticks is 0 or > DevBridgeContract.MaxStepTicks)
        {
            return Refuse(DevBridgeStatus.ErrInvalidArgument,
                $"A step runs 1 to {DevBridgeContract.MaxStepTicks} ticks, not {ask.Ticks}.");
        }
        DevBridgeStatus status = reply.Reserve(sizeof(DevBridgeSimState));
        if (status != DevBridgeStatus.Ok)
            return status;

        StepResult step = loop.Step((int)ask.Ticks);
        switch (step.Status)
        {
            case StepStatus.Stepped:
                reply.Append(ToReply(step.State, step.TicksRun));
                return DevBridgeStatus.Ok;
            case StepStatus.NotPaused:
                return Refuse(DevBridgeStatus.ErrInvalidState,
                    "The bridge does not hold the pause. Pause the simulation first.");
            default:
                return DevBridgeStatus.CondBusy;
        }
    }

    private static DevBridgeStatus ComponentRead(EngineProbe probe, ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!TryReadHead(request, out DevBridgeComponentReadRequest ask, out ReadOnlySpan<byte> text)
            || text.Length != ask.NameLength)
        {
            return DevBridgeStatus.ErrSizeMismatch;
        }
        if (ask.Reserved != 0)
            return DevBridgeStatus.ErrInvalidArgument;
        DevBridgeStatus status = Borrow(probe, text, out NativeWorld? world, out NamedComponent component);
        if (status != DevBridgeStatus.Ok)
            return status;

        EntityId entity = EntityIdPacking.Unpack(ask.Entity);
        if (!world!.IsAlive(entity))
            return Refuse(DevBridgeStatus.CondNotFound, $"No living entity {entity.Index} of version {entity.Version}.");
        if (!ComponentTypes.TryFindLoaded(world.Registry!, component, out Type? type))
            return RefuseUnloaded(component);
        object? value = ComponentAccess.Read(type, world, entity);
        return value is null
            ? Refuse(DevBridgeStatus.CondNotFound, $"Entity {entity.Index} has no {component.Name}.")
            : reply.Write(ComponentJson.WriteComponent(world, entity, component, value));
    }

    private static DevBridgeStatus EntityQuery(EngineProbe probe, ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!TryReadHead(request, out DevBridgeEntityQueryRequest ask, out ReadOnlySpan<byte> text)
            || text.Length != ask.NameLength)
        {
            return DevBridgeStatus.ErrSizeMismatch;
        }
        if (ask.Reserved != 0)
            return DevBridgeStatus.ErrInvalidArgument;
        DevBridgeStatus status = Borrow(probe, text, out NativeWorld? world, out NamedComponent component);
        if (status != DevBridgeStatus.Ok)
            return status;
        if (!ComponentTypes.TryFindLoaded(world!.Registry!, component, out Type? type))
            return RefuseUnloaded(component);

        ulong[] alive = ComponentAccess.LivingHolders(type, world);
        int first = (int)Math.Min(ask.Offset, (uint)alive.Length);
        int count = (int)Math.Min(ask.Limit, (uint)(alive.Length - first));
        status = reply.Reserve(sizeof(DevBridgeList) + ((long)count * sizeof(ulong)));
        if (status != DevBridgeStatus.Ok)
            return status;
        reply.Append(new DevBridgeList { Count = (uint)count, Total = (uint)alive.Length });
        reply.Append(MemoryMarshal.AsBytes(alive.AsSpan(first, count)));
        return DevBridgeStatus.Ok;
    }

    private static DevBridgeStatus ComponentList(EngineProbe probe, ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!request.IsEmpty)
            return DevBridgeStatus.ErrSizeMismatch;
        return probe.TryGetWorld(out NativeWorld? world)
            ? reply.Write(ComponentJson.WriteList(world))
            : DevBridgeStatus.CondBusy;
    }

    private DevBridgeStatus FrameCapture(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!request.IsEmpty)
            return DevBridgeStatus.ErrSizeMismatch;
        if (!_screen.CanCapture)
            return Refuse(DevBridgeStatus.ErrUnsupported, "The engine was started without capture.");

        // On every turn, because the window can grow while its picture is open.
        (int width, int height) = _screen.PictureSize;
        if ((long)width * height > s_maxPicturePixels)
        {
            return Refuse(DevBridgeStatus.ErrUnsupported,
                $"The window is {width} by {height} pixels, and a picture has at most {s_maxPicturePixels} pixels. " +
                "Make the window smaller.");
        }

        if (_picture is null)
        {
            if (!_pictureRequested)
            {
                _screen.RequestPicture();
                _pictureRequested = true;
            }
            else if (_screen.TryTakePicture(out _picture))
            {
                _pictureRequested = false;
            }

            if (_picture is null)
            {
                // The frame that follows this call may be the one of the picture, and it shows at least
                // the ticks finished by now.
                _pictureTick = _scene?.Loop.Tick ?? 0;
                return DevBridgeStatus.CondPending;
            }
        }

        DevBridgeStatus status = reply.Reserve(sizeof(DevBridgeFrame) + (long)_picture.PixelsRgba8.Length);
        if (status != DevBridgeStatus.Ok)
            return status;
        reply.Append(new DevBridgeFrame
        {
            Width = (uint)_picture.Width,
            Height = (uint)_picture.Height,
            RowBytes = (uint)_picture.Width * 4,
            Format = DevBridgeContract.FormatRgba8Srgb,
            Tick = _pictureTick,
            FrameIndex = _picture.FrameIndex,
        });
        reply.Append(_picture.PixelsRgba8);
        _picture = null;
        return DevBridgeStatus.Ok;
    }

    private DevBridgeStatus CameraGet(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
        => request.IsEmpty ? reply.Write(_screen.ReadCamera()) : DevBridgeStatus.ErrSizeMismatch;

    private DevBridgeStatus CameraSet(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!TryReadHead(request, out DevBridgeCameraSetRequest ask, out ReadOnlySpan<byte> rest) || !rest.IsEmpty)
            return DevBridgeStatus.ErrSizeMismatch;
        if (!float.IsFinite(ask.X) || !float.IsFinite(ask.Y) || !float.IsFinite(ask.Zoom) || ask.Zoom <= 0f)
        {
            return Refuse(DevBridgeStatus.ErrInvalidArgument,
                "The place of the camera must be finite and its zoom above 0.");
        }
        DevBridgeStatus status = reply.Reserve(sizeof(DevBridgeCamera));
        if (status != DevBridgeStatus.Ok)
            return status;
        _screen.MoveCamera(ask.X, ask.Y, ask.Zoom);
        reply.Append(_screen.ReadCamera());
        return DevBridgeStatus.Ok;
    }

    private DevBridgeStatus InputKey(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!TryReadHead(request, out DevBridgeInputKeyRequest ask, out ReadOnlySpan<byte> text)
            || text.Length != ask.NameLength)
        {
            return DevBridgeStatus.ErrSizeMismatch;
        }

        const uint Modifiers =
            DevBridgeContract.ModifierShift | DevBridgeContract.ModifierControl | DevBridgeContract.ModifierAlt;
        if (ask.Action is < DevBridgeContract.KeyPress or > DevBridgeContract.KeyPressAndRelease)
            return Refuse(DevBridgeStatus.ErrInvalidArgument, $"There is no action {ask.Action} of a key.");
        if ((ask.Modifiers & ~Modifiers) != 0)
            return Refuse(DevBridgeStatus.ErrInvalidArgument, $"{ask.Modifiers} is no set of modifiers.");
        if (ask.Count is 0 or > DevBridgeContract.MaxInputCount)
        {
            return Refuse(DevBridgeStatus.ErrInvalidArgument,
                $"A key is sent 1 to {DevBridgeContract.MaxInputCount} times, not {ask.Count}.");
        }
        if (ask.Action == DevBridgeContract.KeyRelease && (ask.Modifiers != 0 || ask.Count != 1))
            return Refuse(DevBridgeStatus.ErrInvalidArgument, "A key is released once and without modifiers.");

        string name = Encoding.UTF8.GetString(text);
        if (_screen.FindKey(name) is not { } key)
        {
            return Refuse(DevBridgeStatus.CondNotFound,
                $"No key has the name '{name}'. A key is A to Z, Digit0 to Digit9, F1 to F12, Left, Right, Up, Down, " +
                "Enter, Escape, Space, Tab, Backspace, Delete, Home, End, PageUp, PageDown, Shift, Control or Alt.");
        }

        DevBridgeStatus status = reply.Reserve(sizeof(DevBridgeInputSent));
        if (status != DevBridgeStatus.Ok)
            return status;
        DevBridgeInputSent sent = _screen.SendKey(key, ask);
        string action = ask.Action switch
        {
            DevBridgeContract.KeyPress => "press",
            DevBridgeContract.KeyRelease => "release",
            _ => "press and release",
        };
        LogInput($"key {ModifiersText(ask.Modifiers)}{key}, {action}, count {ask.Count}", sent);
        reply.Append(sent);
        return DevBridgeStatus.Ok;
    }

    private DevBridgeStatus InputMouse(ReadOnlySpan<byte> request, ref ReplyBuffer reply)
    {
        if (!TryReadHead(request, out DevBridgeInputMouseRequest ask, out ReadOnlySpan<byte> rest) || !rest.IsEmpty)
            return DevBridgeStatus.ErrSizeMismatch;

        (int width, int height) = _screen.WindowSize;
        if (ask.X < 0 || ask.X >= width || ask.Y < 0 || ask.Y >= height)
        {
            return Refuse(DevBridgeStatus.ErrInvalidArgument,
                $"The place {ask.X}, {ask.Y} is outside the window of {width} by {height} pixels.");
        }

        const int Most = (int)DevBridgeContract.MaxInputCount;
        string? why = ask.Action switch
        {
            DevBridgeContract.MouseMove => ask.Count == 0 ? null : "A move has the count 0.",
            DevBridgeContract.MouseClick => ask.Count is >= 1 and <= Most
                ? null
                : $"A button is clicked 1 to {Most} times, not {ask.Count}.",
            DevBridgeContract.MouseWheel => ask.Count is not 0 and >= -Most and <= Most
                ? null
                : $"The wheel turns 1 to {Most} notches either way, not {ask.Count}.",
            _ => $"There is no action {ask.Action} of the mouse.",
        };
        bool fits = ask.Action == DevBridgeContract.MouseClick
            ? ask.Button is >= DevBridgeContract.ButtonLeft and <= DevBridgeContract.ButtonMiddle
            : ask.Button == 0;
        why ??= fits
            ? null
            : $"The button {ask.Button} does not fit the action: a click has 1, 2 or 3, the others 0.";
        if (why is not null)
            return Refuse(DevBridgeStatus.ErrInvalidArgument, why);

        DevBridgeStatus status = reply.Reserve(sizeof(DevBridgeInputSent));
        if (status != DevBridgeStatus.Ok)
            return status;
        DevBridgeInputSent sent = _screen.SendMouse(ask);
        string did = ask.Action switch
        {
            DevBridgeContract.MouseMove => "move",
            DevBridgeContract.MouseWheel => $"wheel {ask.Count}",
            _ => $"click {ask.Button switch
            {
                DevBridgeContract.ButtonLeft => "left",
                DevBridgeContract.ButtonRight => "right",
                _ => "middle",
            }}, count {ask.Count}",
        };
        LogInput($"mouse at {ask.X}, {ask.Y}, {did}", sent);
        reply.Append(sent);
        return DevBridgeStatus.Ok;
    }

    /// <summary>
    /// The mark in the log of the run: this input came from a tool and not from a hand. The line is out before the
    /// answer, so that the tool finds it when it asks for the log next.
    /// </summary>
    private static void LogInput(string what, DevBridgeInputSent sent)
    {
        EngineLog.Shared.Write(
            EngineLogLevel.Info, "devbridge", $"input: {what}; {sent.Events} events, {sent.Taken} taken", mark: "[DEVBRIDGE]");
        EngineLog.Shared.Flush();
    }

    private static string ModifiersText(uint modifiers)
        => ((modifiers & DevBridgeContract.ModifierControl) != 0 ? "Control+" : "")
           + ((modifiers & DevBridgeContract.ModifierAlt) != 0 ? "Alt+" : "")
           + ((modifiers & DevBridgeContract.ModifierShift) != 0 ? "Shift+" : "");

    /// <summary>The world and the component a request names. The world is lent for this call.</summary>
    private static DevBridgeStatus Borrow(
        EngineProbe probe, ReadOnlySpan<byte> name, out NativeWorld? world, out NamedComponent component)
    {
        component = default;
        if (!probe.TryGetWorld(out world))
            return DevBridgeStatus.CondBusy;

        string asked = Encoding.UTF8.GetString(name);
        List<NamedComponent> found = ComponentTypes.Named(world.Registry!, asked);
        if (found.Count == 1)
        {
            component = found[0];
            return DevBridgeStatus.Ok;
        }
        if (found.Count == 0)
            return Refuse(DevBridgeStatus.CondNotFound, $"No component has the name '{asked}'.");
        return Refuse(DevBridgeStatus.ErrInvalidArgument,
            $"The name '{asked}' fits several components: {string.Join(", ", found)}.");
    }

    private static DevBridgeStatus RefuseUnloaded(NamedComponent component)
        => Refuse(DevBridgeStatus.CondNotFound, $"The mod that defines {component} is not loaded.");

    private static DevBridgeStatus Refuse(DevBridgeStatus status, string why)
    {
        s_explanation = why;
        return status;
    }

    private static DevBridgeSimState ToReply(SimulationState state, int ticksRun) => new()
    {
        Tick = state.Tick,
        PauseOwners = (uint)state.PauseOwners,
        TicksRun = (uint)ticksRun,
    };

    /// <summary>Splits a request into its struct and the text behind it.</summary>
    private static bool TryReadHead<T>(ReadOnlySpan<byte> request, out T head, out ReadOnlySpan<byte> rest)
        where T : unmanaged
    {
        bool whole = MemoryMarshal.TryRead(request, out head);
        rest = whole ? request[sizeof(T)..] : default;
        return whole;
    }
}
