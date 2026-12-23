using System;
using AwesomeAssertions;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// The rules of the table that the socket hides, because the host always finds a buffer
/// (<c>df_devbridge.h</c>, a buffer that is too small).
/// </summary>
public sealed unsafe class ProviderTableTests
{
    [Fact]
    public void ABufferThatIsTooSmall_GetsTheSizeAndNothingHappens()
    {
        using var engine = new EngineFixture(paused: false);
        using var managed = new ManagedProvider(engine.Session.Loop, engine.Session.OpenProbe(), engine.Screen, engine.Log);
        var table = new DevBridgeProvider(managed.Table);

        engine.OnSimulation(() =>
        {
            Expect(table, DevBridgeOp.SimPause, default, 15, DevBridgeStatus.CondBufferTooSmall, 16);
            engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.None);

            engine.Session.Loop.PauseForBridge();
            long tick = engine.Session.Loop.Tick;
            Expect(table, DevBridgeOp.SimResume, default, 0, DevBridgeStatus.CondBufferTooSmall, 16);
            Expect(table, DevBridgeOp.SimStep, [2, 0, 0, 0], 15, DevBridgeStatus.CondBufferTooSmall, 16);
            engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.Bridge);
            engine.Session.Loop.Tick.Should().Be(tick);
            Expect(table, DevBridgeOp.SimStep, [2, 0, 0, 0], 16, DevBridgeStatus.Ok, 16);
            engine.Session.Loop.Tick.Should().Be(tick + 2);
            return 0;
        });

        engine.HoldFrames(true);
        DevBridgeCamera camera = engine.Screen.Camera;
        Expect(table, DevBridgeOp.CameraSet, new byte[8].Join(ToolClient.Bytes(1f)), 19, DevBridgeStatus.CondBufferTooSmall, 20);
        engine.Screen.Camera.Should().Be(camera);
        Expect(table, DevBridgeOp.InputKey,
            ToolClient.Bytes(new DevBridgeInputKeyRequest { Action = 3, Count = 1, NameLength = 1 }).Join([(byte)'A']),
            7, DevBridgeStatus.CondBufferTooSmall, 8);
        Expect(table, DevBridgeOp.InputMouse, ToolClient.Bytes(new DevBridgeInputMouseRequest { Action = 1 }),
            7, DevBridgeStatus.CondBufferTooSmall, 8);
        engine.Screen.Input.Seen.Should().BeEmpty();
        engine.HoldFrames(false);
    }

    [Fact]
    public void APictureThatDoesNotFit_IsKeptForTheNextCall()
    {
        using var engine = new EngineFixture();
        engine.HoldFrames(true);
        using var managed = new ManagedProvider(engine.Session.Loop, engine.Session.OpenProbe(), engine.Screen, engine.Log);
        var table = new DevBridgeProvider(managed.Table);

        Expect(table, DevBridgeOp.FrameCapture, default, 0, DevBridgeStatus.CondPending, 0);
        engine.Screen.DrawFrame();
        Expect(table, DevBridgeOp.FrameCapture, default, 39, DevBridgeStatus.CondBufferTooSmall, 40);
        Expect(table, DevBridgeOp.FrameCapture, default, 40, DevBridgeStatus.Ok, 40);

        // It was given away, so the next call asks for a new one.
        Expect(table, DevBridgeOp.FrameCapture, default, 40, DevBridgeStatus.CondPending, 0);
        engine.HoldFrames(false);
    }

    [Fact]
    public void NullArguments_AreRefusedAndNeverRead()
    {
        using var engine = new EngineFixture();
        using var managed = new ManagedProvider(engine.Session.Loop, engine.Session.OpenProbe(), engine.Screen, engine.Log);
        DevBridgeTable table = managed.Table;
        uint length = 7;
        byte one = 0;

        table.Call(table.Ctx, 0x0201, null, 0, null, 0, null).Should().Be((int)DevBridgeStatus.ErrInvalidArgument);
        table.Call(null, 0x0201, null, 0, null, 0, &length).Should().Be((int)DevBridgeStatus.ErrInvalidHandle);
        length.Should().Be(0);
        table.Call(table.Ctx, 0x0201, null, 1, null, 0, &length).Should().Be((int)DevBridgeStatus.ErrInvalidArgument);
        table.Call(table.Ctx, 0x0201, &one, 0, null, 1, &length).Should().Be((int)DevBridgeStatus.ErrInvalidArgument);
    }

    [Fact]
    public void AThrowInside_IsAStatusAndATextAndNoException()
    {
        using var engine = new EngineFixture();
        using var managed = new ManagedProvider(engine.Session.Loop, engine.Session.OpenProbe(), engine.Screen, engine.Log);
        var table = new DevBridgeProvider(managed.Table);

        // The loop throws, because this is no work it runs.
        Expect(table, DevBridgeOp.SimPause, default, 64, DevBridgeStatus.FailProvider, 0);
        ManagedProvider.LastExplanation.Should().StartWith("InvalidOperationException: ");
        Expect(table, DevBridgeOp.Hello, default, 64, DevBridgeStatus.Ok, 16);
        ManagedProvider.LastExplanation.Should().BeNull();
    }

    private static void Expect(
        DevBridgeProvider table, DevBridgeOp op, ReadOnlySpan<byte> request, int capacity,
        DevBridgeStatus status, int length)
    {
        var buffer = new byte[capacity];
        table.Call(op, request, buffer, out int written).Should().Be(status);
        written.Should().Be(length);
        if (status != DevBridgeStatus.Ok)
            buffer.Should().OnlyContain(value => value == 0);
    }
}

internal static class ByteArrays
{
    internal static byte[] Join(this byte[] first, byte[] second) => [.. first, .. second];
}
