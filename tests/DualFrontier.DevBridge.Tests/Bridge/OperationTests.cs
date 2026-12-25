using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Loop;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// The operations as <c>df_devbridge.h</c> states them, asked through the socket of a running engine.
/// </summary>
public sealed class OperationTests
{
    public static TheoryData<DevBridgeOp> AllOperations => new(Enum.GetValues<DevBridgeOp>());

    [Fact]
    public void Hello_SaysWhoIsThere()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        var hello = tool.Ask(DevBridgeOp.Hello).As<DevBridgeHello>();

        hello.ContractVersion.Should().Be((1u << 16) | 2u);
        hello.ProcessId.Should().Be((uint)Environment.ProcessId);
        hello.HasNativeProvider.Should().Be(1);
        hello.AbiVersion.Should().Be(AbiVersionOfTheLoadedLibrary());

        // The bootstrap refuses a library of another major, and this engine is running.
        (hello.AbiVersion >> 16).Should().Be(1);
    }

    /// <summary>
    /// The request is one byte longer than any the operation knows, which proves for each one that it is
    /// there, on some thread, and holds to the exact length.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllOperations))]
    public void EveryOperationOfTheHeader_IsAnswered_AndRefusesAnotherLength(DevBridgeOp op)
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        ToolClient.Reply reply = tool.Ask(op, new byte[21]);

        reply.Status.Should().Be(DevBridgeStatus.ErrSizeMismatch);
        reply.Op.Should().Be(op);
        reply.Text.Should().NotBeEmpty();
        engine.Host.QuitAsked.Should().BeFalse();
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(0x0106u)]
    [InlineData(0x0204u)]
    [InlineData(0x0308u)]
    [InlineData(0x0407u)]
    [InlineData(0x0501u)]
    [InlineData(0x10201u)]
    public void AnOperationNobodyHas_IsUnsupported_AndTheConnectionGoesOn(uint op)
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        tool.Ask((DevBridgeOp)op).Status.Should().Be(DevBridgeStatus.ErrUnsupported);
        tool.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Fact]
    public void Status_ShowsTimeHealthAndTheReasons()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        JsonElement healthy = tool.Ask(DevBridgeOp.Status).Json;
        engine.Session.ReportDegraded(DegradedReason.ForQuarantinedMod("some.mod", 7));
        engine.Session.ReportDegraded(new DegradedReason(DegradedSource.Core, "core \"fault\"", 8, "wait"));
        tool.Step(3);
        JsonElement degraded = tool.Ask(DevBridgeOp.Status).Json;

        healthy.GetRawText().Should().Be(
            """{"scene":{"running":true,"started":1},"tick":0,"paused":true,"health":"normal","reasons":[],"mods":[],"systems":[]}""");
        degraded.GetProperty("tick").GetInt64().Should().Be(3);
        degraded.GetProperty("health").GetString().Should().Be("degraded");
        degraded.GetProperty("reasons").GetRawText().Should().Be(
            """[{"source":"mod","mod":"some.mod","fault":"mod fault (quarantined)","tick":7,"advice":"reload or remove mod 'some.mod'"},""" +
            """{"source":"core","mod":null,"fault":"core \"fault\"","tick":8,"advice":"wait"}]""");
    }

    [Fact]
    public void Status_IsPausedWhoeverHoldsThePause()
    {
        using var engine = new EngineFixture(paused: false);
        using ToolClient tool = engine.Attach();

        tool.Ask(DevBridgeOp.Status).Json.GetProperty("paused").GetBoolean().Should().BeFalse();
        engine.Session.Loop.SetPaused(true);

        tool.Ask(DevBridgeOp.Status).Json.GetProperty("paused").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void LogTail_GivesTheLastLinesThatFit()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.Log.Add("one: \u0436");
        engine.Log.Add("two");
        engine.Log.Add("three: \u0436");

        tool.LogTail(2).Text.Should().Be("two\nthree: \u0436\n");
        tool.LogTail(9, "\u0436").Text.Should().Be("one: \u0436\nthree: \u0436\n");
        ToolClient.Reply none = tool.LogTail(9, "four");
        none.Status.Should().Be(DevBridgeStatus.Ok);
        none.Payload.Should().BeEmpty();
    }

    [Fact]
    public void TimeStandsStill_StepsExactly_AndRunsOnOnlyWhenNobodyHoldsIt()
    {
        using var engine = new EngineFixture(paused: false);
        using ToolClient tool = engine.Attach();

        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().PauseOwners.Should().Be(0);
        tool.Step(1).Status.Should().Be(DevBridgeStatus.ErrInvalidState);
        long tick = tool.Ask(DevBridgeOp.SimPause).As<DevBridgeSimState>().Tick;
        tool.Ask(DevBridgeOp.SimPause).As<DevBridgeSimState>()
            .Should().Be(new DevBridgeSimState { Tick = tick, PauseOwners = DevBridgeContract.PausedByBridge });

        tool.Step(30).As<DevBridgeSimState>().Should().Be(new DevBridgeSimState
        {
            Tick = tick + 30, PauseOwners = DevBridgeContract.PausedByBridge, TicksRun = 30,
        });
        tool.Step(0).Status.Should().Be(DevBridgeStatus.ErrInvalidArgument);
        tool.Step(DevBridgeContract.MaxStepTicks + 1).Status.Should().Be(DevBridgeStatus.ErrInvalidArgument);
        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().Tick.Should().Be(tick + 30);

        engine.Session.Loop.SetPaused(true);
        ToolClient.Reply held = tool.Step(1);
        held.Status.Should().Be(DevBridgeStatus.CondBusy);
        held.Text.Should().Contain("mods");
        tool.Ask(DevBridgeOp.SimResume).As<DevBridgeSimState>().PauseOwners
            .Should().Be(DevBridgeContract.PausedByEngine);
        engine.Session.Loop.SetPaused(false);
        tool.Ask(DevBridgeOp.SimResume).As<DevBridgeSimState>().PauseOwners.Should().Be(0);
    }

    /// <summary>The main thread owns the world then, so the simulation thread may not read it.</summary>
    [Fact]
    public void WhileModsAreEdited_WhateverReadsTheWorldIsBusy_AndTheRestAnswers()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.Session.Controller.BeginEditing();

        foreach (DevBridgeOp op in new[]
                 {
                     DevBridgeOp.WorldEntityCount, DevBridgeOp.WorldComponentTypes, DevBridgeOp.WorldFields,
                     DevBridgeOp.ComponentList,
                 })
        {
            tool.Ask(op).Status.Should().Be(DevBridgeStatus.CondBusy, op.ToString());
        }
        tool.Read(1, "Any").Status.Should().Be(DevBridgeStatus.CondBusy);
        tool.Query("Any").Status.Should().Be(DevBridgeStatus.CondBusy);
        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().PauseOwners.Should().Be(
            DevBridgeContract.PausedByBridge | DevBridgeContract.PausedByEngine);
        tool.Ask(DevBridgeOp.Status).Status.Should().Be(DevBridgeStatus.Ok);

        engine.Session.Controller.Cancel();
        tool.Ask(DevBridgeOp.WorldEntityCount).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Fact]
    public void TheNativeGroup_IsAnsweredByTheNativeProvider()
    {
        EntityId second = default;
        using var engine = new EngineFixture(prepare: e =>
        {
            e.World.CreateEntity();
            second = e.World.CreateEntity();
            e.World.AddComponent(second, new Position { X = 5, Y = -1 });
        });
        using ToolClient tool = engine.Attach();

        tool.Ask(DevBridgeOp.WorldEntityCount).As<DevBridgeEntityCount>().Alive.Should().Be(2);
        ToolClient.Reply types = tool.Ask(DevBridgeOp.WorldComponentTypes);
        var type = MemoryMarshal.Read<DevBridgeComponentType>(types.Payload.AsSpan(8));
        type.Should().Be(new DevBridgeComponentType { TypeId = 1, ComponentSize = 8, RowCount = 1 });
        ToolClient.Reply bytes = tool.Ask(DevBridgeOp.WorldComponentBytes, ToolClient.Bytes(
            new DevBridgeComponentBytesRequest { Entity = Pack(second), TypeId = 1 }));
        bytes.As<Position>().Should().Be(new Position { X = 5, Y = -1 });
        ToolClient.Reply unknown = tool.Ask(DevBridgeOp.WorldEntitiesWith, ToolClient.Bytes(
            new DevBridgeEntitiesWithRequest { TypeId = 99, Limit = 1 }));
        unknown.Status.Should().Be(DevBridgeStatus.CondNotFound);
        unknown.Text.Should().NotBeEmpty();
    }

    [Fact]
    public void ThePicture_IsOfAFrameDrawnAfterTheRequest_AndNamesItsTick()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        tool.Step(4);
        engine.HoldFrames(true);
        int before = engine.Screen.FramesDrawn;
        engine.Screen.FramesToLose = 2;

        uint request = tool.Send(DevBridgeOp.FrameCapture);
        tool.Ask(DevBridgeOp.Hello);
        engine.HoldFrames(false);
        ToolClient.Reply picture = tool.Receive(request);

        picture.Status.Should().Be(DevBridgeStatus.Ok);
        var frame = picture.As<DevBridgeFrame>();
        frame.FrameIndex.Should().BeGreaterThanOrEqualTo(before + 2);
        frame.Should().Be(new DevBridgeFrame
        {
            Width = 2, Height = 1, RowBytes = 8, Format = DevBridgeContract.FormatRgba8Srgb, Tick = 4,
            FrameIndex = frame.FrameIndex,
        });
        picture.Payload.AsSpan(32).ToArray().Should().Equal(Enumerable.Repeat((byte)frame.FrameIndex, 8));
    }

    [Fact]
    public void AWindowThatCannotBeReadBack_IsUnsupported()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.Screen.CanCapture = false;

        tool.Ask(DevBridgeOp.FrameCapture).Status.Should().Be(DevBridgeStatus.ErrUnsupported);
        tool.Ask(DevBridgeOp.CameraGet).Status.Should().Be(DevBridgeStatus.Ok);
    }

    /// <summary>
    /// The largest picture is one message with its header: 16,777,208 pixels. The window is only asked for a
    /// picture that fits, because taking one is what needs the memory.
    /// </summary>
    [Theory]
    [InlineData(5000, 3600)]
    [InlineData(4096, 4096)]
    [InlineData(16_777_209, 1)]
    [InlineData(65_536, 65_536)]
    public void AWindowTooLargeForAPicture_IsUnsupported_AndTheBoundIsNamed(int width, int height)
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.Screen.PictureSize = (width, height);

        ToolClient.Reply reply = tool.Ask(DevBridgeOp.FrameCapture);

        reply.Status.Should().Be(DevBridgeStatus.ErrUnsupported);
        reply.Text.Should().Contain($"{width} by {height}").And.Contain("16777208 pixels");
        engine.Screen.PicturesAskedFor.Should().Be(0);
        engine.Screen.PictureSize = (16_777_208, 1);
        tool.Ask(DevBridgeOp.FrameCapture).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Fact]
    public void AWindowThatGrowsTooLargeBeforeThePictureIsTaken_IsUnsupported_AndTheNextPictureIsNew()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.LoseFrames(true);
        uint picture = tool.Send(DevBridgeOp.FrameCapture);
        SpinWait.SpinUntil(() => engine.Screen.PictureIsRequested, EngineFixture.Patience).Should().BeTrue();

        engine.HoldFrames(true);
        engine.Screen.PictureSize = (5000, 3600);
        engine.HoldFrames(false);
        tool.Receive(picture).Status.Should().Be(DevBridgeStatus.ErrUnsupported);

        engine.HoldFrames(true);
        engine.Screen.PictureSize = (2, 1);
        engine.Screen.FramesToLose = 0;
        engine.HoldFrames(false);
        int drawn = engine.Screen.FramesDrawn;
        SpinWait.SpinUntil(() => engine.Screen.FramesDrawn > drawn + 2, EngineFixture.Patience).Should().BeTrue();
        int asked = engine.Screen.FramesDrawn;
        tool.Ask(DevBridgeOp.FrameCapture).As<DevBridgeFrame>().FrameIndex.Should().BeGreaterThanOrEqualTo(asked);
    }

    [Fact]
    public void TheCamera_MovesToFiniteValuesOnly()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        var moved = new DevBridgeCamera { X = -8, Y = 9.5f, Zoom = 0.25f, ViewportWidth = 2, ViewportHeight = 1 };

        tool.MoveCamera(-8, 9.5f, 0.25f).As<DevBridgeCamera>().Should().Be(moved);
        foreach ((float x, float y, float zoom) in new[]
                 {
                     (float.NaN, 0f, 1f), (0f, float.PositiveInfinity, 1f), (0f, 0f, float.NaN),
                     (0f, 0f, 0f), (0f, 0f, -1f),
                 })
        {
            tool.MoveCamera(x, y, zoom).Status.Should().Be(DevBridgeStatus.ErrInvalidArgument);
        }
        tool.Ask(DevBridgeOp.CameraGet).As<DevBridgeCamera>().Should().Be(moved);
    }

    /// <summary>Replies nobody reads stand before the one of the quit and keep it from going out.</summary>
    [Fact]
    public void Quit_EndsTheFrameLoopOnlyAfterItsReplyIsOut()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        for (int i = 0; i < LogLines.MaxLines; i++)
            engine.Log.Add(new string('x', LogLines.MaxLineLength));
        var before = new uint[3];
        for (int i = 0; i < before.Length; i++)
        {
            before[i] = tool.Send(DevBridgeOp.LogTail, ToolClient.Bytes(
                new DevBridgeLogTailRequest { MaxLines = uint.MaxValue }));
        }
        tool.Send(DevBridgeOp.CameraSet, ToolClient.Bytes(new DevBridgeCameraSetRequest { X = 77, Zoom = 1 }));
        uint quit = tool.Send(DevBridgeOp.Quit);
        SpinWait.SpinUntil(() => engine.Screen.Camera.X == 77, EngineFixture.Patience).Should().BeTrue();
        int drawn = engine.Screen.FramesDrawn;
        SpinWait.SpinUntil(() => engine.Screen.FramesDrawn > drawn + 5, EngineFixture.Patience).Should().BeTrue();

        engine.Host.QuitAsked.Should().BeFalse("the reply is still in the engine");
        foreach (uint id in before)
            tool.Receive(id).Status.Should().Be(DevBridgeStatus.Ok);
        ToolClient.Reply reply = tool.Receive(quit);

        reply.Status.Should().Be(DevBridgeStatus.Ok);
        reply.Payload.Should().BeEmpty();
        SpinWait.SpinUntil(() => engine.Host.QuitAsked, EngineFixture.Patience).Should().BeTrue();
    }

    private static ulong Pack(EntityId id) => ((ulong)(uint)id.Version << 32) | (uint)id.Index;

    private static unsafe uint AbiVersionOfTheLoadedLibrary()
    {
        IntPtr library = NativeLibrary.Load("DualFrontier.Core.Native", typeof(NativeWorld).Assembly, null);
        return (uint)((delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(library, "df_abi_version"))();
    }

    private struct Position : IComponent
    {
        public int X;
        public int Y;
    }
}
