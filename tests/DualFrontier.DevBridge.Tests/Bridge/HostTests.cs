using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// The way of the requests through the threads, the life of a connection and the end of the bridge.
/// No test measures time: each one holds a thread still and looks at what the others do meanwhile.
/// </summary>
public sealed partial class HostTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100);

    [Fact]
    public void WhileTheSimulationIsBusy_StatusAnswers_AndRequestsOfOneThreadKeepTheirOrder()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        uint pause;
        uint resume;
        using (SimulationBlock block = engine.BlockSimulation())
        {
            resume = tool.Send(DevBridgeOp.SimResume);
            pause = tool.Send(DevBridgeOp.SimPause);
            tool.Ask(DevBridgeOp.Status).Status.Should().Be(DevBridgeStatus.Ok);
            tool.Ask(DevBridgeOp.CameraGet).Status.Should().Be(DevBridgeStatus.Ok);
            block.StillHolds.Should().BeTrue();
        }

        tool.ReceiveNext().Id.Should().Be(resume);
        tool.ReceiveNext().Id.Should().Be(pause);
        engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.Bridge);
    }

    [Fact]
    public void ARequestTheSimulationDoesNotTakeInTime_IsDroppedAndNeverDone()
    {
        using var engine = new EngineFixture(paused: false, requestTimeout: Short);
        using ToolClient tool = engine.Attach();
        using (engine.BlockSimulation())
        {
            ToolClient.Reply late = tool.Ask(DevBridgeOp.SimPause);
            late.Status.Should().Be(DevBridgeStatus.CondPending);
            late.Text.Should().Contain("did nothing");
        }

        // The loop has gone past the place of the request when it runs later work.
        engine.OnSimulation(() => 0);
        engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.None);
    }

    [Fact]
    public void ARequestTheMainThreadDoesNotTakeInTime_IsDroppedAndNeverDone()
    {
        using var engine = new EngineFixture(requestTimeout: Short);
        using ToolClient tool = engine.Attach();
        engine.HoldFrames(true);
        DevBridgeCamera camera = engine.Screen.Camera;

        tool.MoveCamera(50, 50, 5).Status.Should().Be(DevBridgeStatus.CondPending);

        engine.HoldFrames(false);
        ToolClient.Reply after;
        do
        {
            // On a loaded machine this one can be late too, and then it is sent again.
            after = tool.Ask(DevBridgeOp.CameraGet);
        }
        while (after.Status == DevBridgeStatus.CondPending);
        after.As<DevBridgeCamera>().Should().Be(camera);
    }

    [Fact]
    public void ARequestThatHasBegun_IsAnsweredHoweverLongItTakes()
    {
        using var engine = new EngineFixture(requestTimeout: Short);
        using ToolClient tool = engine.Attach();
        engine.Screen.WhenTheCameraIsRead = () => Thread.Sleep(5 * Short);

        ToolClient.Reply camera;
        do
        {
            // One that was late on a loaded machine never reaches the screen.
            camera = tool.Ask(DevBridgeOp.CameraGet);
        }
        while (camera.Status == DevBridgeStatus.CondPending && !engine.Screen.CameraWasRead);

        camera.Status.Should().Be(DevBridgeStatus.Ok);
    }

    /// <summary>
    /// A tick that throws ends the process, so a reply would tell the tool of an engine that goes on. The
    /// test plays the simulation thread, because the throw would end the test process on its own. The
    /// replies go out in the order they were made, so one to the step would come before the status.
    /// </summary>
    [Fact]
    public void ATickThatThrowsInsideAStep_IsNotAnswered_AndLeavesTheSimulationThread()
    {
        using var engine = new EngineFixture(simulate: false);
        engine.RunGap();
        using ToolClient tool = engine.Attach();
        engine.BreakTheTick();
        tool.Send(DevBridgeOp.SimStep, ToolClient.Bytes(new DevBridgeSimStepRequest { Ticks = 5 }));

        Exception? thrown = null;
        SpinWait.SpinUntil(
            () => (thrown = Record.Exception(engine.RunGap)) is not null, EngineFixture.Patience).Should().BeTrue();
        uint status = tool.Send(DevBridgeOp.Status);

        thrown.Should().BeOfType<NullReferenceException>();
        tool.ReceiveNext().Id.Should().Be(status, "the step gets no reply");
        engine.Host.Close();
        tool.IsClosedByEngine().Should().BeTrue();
    }

    /// <summary>Every other throw stays inside its request, and the engine does go on.</summary>
    [Fact]
    public void AThrowOutsideATick_IsAnswered()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.Screen.WhenTheCameraIsRead = () => throw new InvalidOperationException("no camera");

        ToolClient.Reply reply = tool.Ask(DevBridgeOp.CameraGet);

        reply.Status.Should().Be(DevBridgeStatus.FailProvider);
        reply.Text.Should().Be("InvalidOperationException: no camera");
        tool.Ask(DevBridgeOp.SimState).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Fact]
    public void APictureWhoseFramesAreLost_LetsTheOthersPass_AndComesWithTheFirstFrameShown()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.LoseFrames(true);

        uint first = tool.Send(DevBridgeOp.FrameCapture);
        uint second = tool.Send(DevBridgeOp.FrameCapture);
        tool.Ask(DevBridgeOp.CameraGet).Status.Should().Be(DevBridgeStatus.Ok);
        tool.MoveCamera(7, 8, 9).Status.Should().Be(DevBridgeStatus.Ok);
        int lost = engine.Screen.FramesDrawn;
        engine.LoseFrames(false);

        (uint Id, ToolClient.Reply Reply) one = tool.ReceiveNext();
        (uint Id, ToolClient.Reply Reply) two = tool.ReceiveNext();
        one.Id.Should().Be(first);
        one.Reply.As<DevBridgeFrame>().FrameIndex.Should().BeGreaterThanOrEqualTo(lost);
        two.Id.Should().Be(second);
        two.Reply.As<DevBridgeFrame>().FrameIndex.Should().BeGreaterThan(one.Reply.As<DevBridgeFrame>().FrameIndex);
    }

    [Fact]
    public void WhatIsAskedBehindAPicture_IsNotInIt()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.HoldFrames(true);
        DevBridgeCamera before = engine.Screen.Camera;
        uint picture = tool.Send(DevBridgeOp.FrameCapture);
        uint move = tool.Send(DevBridgeOp.CameraSet, ToolClient.Bytes(new DevBridgeCameraSetRequest { X = 77, Zoom = 1 }));
        tool.Ask(DevBridgeOp.Hello);

        engine.HoldFrames(false);

        tool.Receive(picture).Status.Should().Be(DevBridgeStatus.Ok);
        tool.Receive(move).Status.Should().Be(DevBridgeStatus.Ok);
        engine.Screen.CameraInThePicture.Should().Be(before);
    }

    [Fact]
    public void QuitPassesAPictureThatNeverComes()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.LoseFrames(true);
        tool.Send(DevBridgeOp.FrameCapture);

        tool.Ask(DevBridgeOp.Quit).Status.Should().Be(DevBridgeStatus.Ok);

        SpinWait.SpinUntil(() => engine.Host.QuitAsked, EngineFixture.Patience).Should().BeTrue();
    }

    [Fact]
    public void APictureThatNeverComes_IsAnsweredAsPending_AndTheNextOneIsNew()
    {
        using var engine = new EngineFixture(requestTimeout: Short);
        using ToolClient tool = engine.Attach();
        engine.LoseFrames(true);

        ToolClient.Reply late = tool.Ask(DevBridgeOp.FrameCapture);
        late.Status.Should().Be(DevBridgeStatus.CondPending);
        late.Text.Should().Contain("did nothing");
        engine.LoseFrames(false);

        // The window still owes the picture of the request that was dropped.
        int drawn = engine.Screen.FramesDrawn;
        SpinWait.SpinUntil(() => engine.Screen.FramesDrawn > drawn + 2, EngineFixture.Patience).Should().BeTrue();
        int asked;
        ToolClient.Reply picture;
        do
        {
            asked = engine.Screen.FramesDrawn;
            picture = tool.Ask(DevBridgeOp.FrameCapture);
        }
        while (picture.Status == DevBridgeStatus.CondPending);
        picture.As<DevBridgeFrame>().FrameIndex.Should().BeGreaterThanOrEqualTo(asked);
    }

    [Fact]
    public void OneToolAtATime_TheSecondIsClosedAtOnce()
    {
        using var engine = new EngineFixture();
        using ToolClient first = engine.Attach();
        first.Ask(DevBridgeOp.Hello);
        using ToolClient second = engine.Attach();

        second.IsClosedByEngine().Should().BeTrue();
        first.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok);
    }

    /// <summary>A command line connects anew for every call, right after the call before.</summary>
    [Fact]
    public void AToolThatLeaves_MakesRoomAtOnce_AndItsPauseStays()
    {
        using var engine = new EngineFixture(paused: false);
        using (ToolClient tool = engine.Attach())
            tool.Ask(DevBridgeOp.SimPause);
        long tick = engine.OnSimulation(() => engine.Session.Loop.Tick);

        for (int i = 0; i < 200; i++)
        {
            using ToolClient tool = engine.Attach();
            tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().Should().Be(
                new DevBridgeSimState { Tick = tick, PauseOwners = DevBridgeContract.PausedByBridge }, $"call {i}");
        }
    }

    /// <summary>
    /// The bytes nobody has read yet hide the end of the stream from whoever accepts the next one.
    /// </summary>
    [Fact]
    public void AToolThatLeavesInTheMiddleOfAMessage_MakesRoomAtOnceToo()
    {
        using var engine = new EngineFixture();

        for (int i = 0; i < 200; i++)
        {
            using (ToolClient leaving = engine.Attach())
                leaving.SendRaw(Header(100_000), new byte[99_999]);
            using ToolClient next = engine.Attach();
            next.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok, $"round {i}");
        }
    }

    [Fact]
    public void WhatAToolLeavesWaiting_IsNotDone()
    {
        using var engine = new EngineFixture();
        using (engine.BlockSimulation())
        {
            using (ToolClient leaving = engine.Attach())
            {
                leaving.Send(DevBridgeOp.SimResume);
                leaving.Ask(DevBridgeOp.Hello);
            }
            using ToolClient next = engine.Attach();
            next.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok);
        }

        engine.OnSimulation(() => 0);
        engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.Bridge);
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience).Should().BeTrue(
            "what is never done must not count for ever, or the host stops reading one day");
    }

    /// <summary>
    /// The host does not read at the limit, and the bytes in the pipe hide the end of the stream. The
    /// requests in flight end by themselves only after the patience of the fixture.
    /// </summary>
    [Fact]
    public void AToolThatLeavesWithAFullPipe_MakesRoomToo()
    {
        using var engine = new EngineFixture();
        using SimulationBlock block = engine.BlockSimulation();
        using (ToolClient leaving = engine.Attach())
        {
            for (int i = 0; i < 2 * DevBridgeHost.MaxRequestsInFlight; i++)
                leaving.Send(DevBridgeOp.SimState);
            SpinWait.SpinUntil(() => InFlight(engine.Host) == DevBridgeHost.MaxRequestsInFlight, EngineFixture.Patience)
                .Should().BeTrue();
        }

        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience / 4).Should().BeTrue();

        block.StillHolds.Should().BeTrue();
        using ToolClient next = engine.Attach();
        next.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok);
    }

    /// <summary>The replies are larger than what the socket takes, so the write waits for the tool.</summary>
    [Fact]
    public void AToolThatDoesNotRead_LosesItsConnection()
    {
        using var engine = new EngineFixture(requestTimeout: Short);
        using ToolClient silent = engine.Attach();
        for (int i = 0; i < LogLines.MaxLines; i++)
            engine.Log.Add(new string('x', LogLines.MaxLineLength));
        byte[] all = ToolClient.Bytes(new DevBridgeLogTailRequest { MaxLines = uint.MaxValue });
        for (int i = 0; i < 4; i++)
            silent.Send(DevBridgeOp.LogTail, all);
        SpinWait.SpinUntil(() => InFlight(engine.Host) > 0, EngineFixture.Patience).Should().BeTrue();

        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience / 4).Should().BeTrue();

        using ToolClient next = engine.Attach();
        next.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Fact]
    public void APictureItsToolDidNotWaitFor_BlocksNobody_AndIsNotGivenToTheNext()
    {
        using var engine = new EngineFixture();
        engine.LoseFrames(true);
        using (ToolClient leaving = engine.Attach())
        {
            leaving.Send(DevBridgeOp.FrameCapture);
            leaving.Ask(DevBridgeOp.Hello);
            int drawn = engine.Screen.FramesDrawn;
            SpinWait.SpinUntil(() => engine.Screen.FramesDrawn > drawn + 2, EngineFixture.Patience).Should().BeTrue();
        }
        using ToolClient next = engine.Attach();
        next.Ask(DevBridgeOp.CameraGet).Status.Should().Be(DevBridgeStatus.Ok);
        int asked = engine.Screen.FramesDrawn;
        engine.LoseFrames(false);

        var frame = next.Ask(DevBridgeOp.FrameCapture).As<DevBridgeFrame>();

        frame.FrameIndex.Should().BeGreaterThan(asked);
    }

    /// <summary>
    /// The end of the connection finds only what waits, and this request is in the hand of the main thread
    /// then. Put back, it would wait for its frame ahead of the next tool until its deadline.
    /// </summary>
    [Fact]
    public void APictureWhoseToolLeavesWhileItIsLookedFor_IsForgotten()
    {
        using var engine = new EngineFixture();
        engine.LoseFrames(true);

        LeaveWhileThePictureIsLookedFor(engine);

        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience / 4).Should().BeTrue();
        engine.LoseFrames(false);
        using ToolClient next = engine.Attach();
        next.Ask(DevBridgeOp.FrameCapture).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Theory]
    [InlineData("too long")]
    [InlineData("a status in a request")]
    [InlineData("cut in the header")]
    [InlineData("cut in the payload")]
    public void AMalformedMessage_EndsTheConnectionAndNothingElse(string kind)
    {
        using var engine = new EngineFixture();
        using (ToolClient tool = engine.Attach())
        {
            tool.Ask(DevBridgeOp.Hello);
            switch (kind)
            {
                case "too long":
                    tool.SendRaw(Header(DevBridgeContract.MaxPayloadBytes + 1));
                    tool.IsClosedByEngine().Should().BeTrue();
                    break;
                case "a status in a request":
                    tool.SendRaw(Header(0, DevBridgeStatus.CondPending));
                    tool.IsClosedByEngine().Should().BeTrue();
                    break;
                case "cut in the header":
                    tool.SendRaw(new byte[7]);
                    break;
                default:
                    tool.SendRaw(Header(100), new byte[99]);
                    break;
            }
        }

        using ToolClient next = engine.Attach();
        next.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().Should().Be(
            new DevBridgeSimState { PauseOwners = DevBridgeContract.PausedByBridge });
    }

    [Fact]
    public void ALongRequestThatTheContractAllows_IsRefusedAndTheConnectionGoesOn()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        tool.Ask(DevBridgeOp.SimPause, new byte[BridgeClient.MaxRequestBytes + 1]).Status
            .Should().Be(DevBridgeStatus.ErrSizeMismatch);
        tool.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Fact]
    public void TheRequestsInFlightAreBounded_AndEveryOneIsAnswered()
    {
        const int Count = 5 * DevBridgeHost.MaxRequestsInFlight;
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        var sent = new HashSet<uint>();
        using (engine.BlockSimulation())
        {
            for (int i = 0; i < Count; i++)
                sent.Add(tool.Send(DevBridgeOp.SimState));
            SpinWait.SpinUntil(() => InFlight(engine.Host) >= DevBridgeHost.MaxRequestsInFlight, EngineFixture.Patience)
                .Should().BeTrue();

            // The host has the bytes of all of them within reach and may take no more.
            Thread.Sleep(Short);
            InFlight(engine.Host).Should().Be(DevBridgeHost.MaxRequestsInFlight);
        }

        for (int i = 0; i < Count; i++)
            sent.Remove(tool.ReceiveNext().Id).Should().BeTrue();
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience).Should().BeTrue();
    }

    [Fact]
    public void AnEngineStartedPaused_HasRunNoTick()
    {
        using var engine = new EngineFixture(paused: true);
        using ToolClient tool = engine.Attach();

        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().Should().Be(
            new DevBridgeSimState { Tick = 0, PauseOwners = DevBridgeContract.PausedByBridge });
    }

    /// <summary>
    /// The simulation thread is still held when Close has returned: the release of the session, which
    /// tells it to stop, comes after.
    /// </summary>
    [Fact]
    public void Close_DoesNotWaitForTheSimulation_AndLeavesNoSocketAndNoConnection()
    {
        using var engine = new EngineFixture(paused: false);
        using ToolClient tool = engine.Attach();
        tool.Ask(DevBridgeOp.Hello);
        using (SimulationBlock block = engine.BlockSimulation())
        {
            tool.Send(DevBridgeOp.SimPause);
            engine.Host.Close();
            block.StillHolds.Should().BeTrue();
            tool.IsClosedByEngine().Should().BeTrue();
        }

        File.Exists(engine.SocketPath).Should().BeFalse();
        engine.OnSimulation(() => 0);
        engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.None);
        engine.Host.Close();
    }

    /// <summary>A long step uses the managed provider while the bridge closes around it.</summary>
    [Fact]
    public void Close_DuringAStep_LetsItEndSafely()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();

        tool.Send(DevBridgeOp.SimStep, ToolClient.Bytes(new DevBridgeSimStepRequest { Ticks = 1000 }));
        SpinWait.SpinUntil(() => engine.Session.Loop.Tick > 0, EngineFixture.Patience).Should().BeTrue();
        engine.Host.Close();

        engine.OnSimulation(() => engine.Session.Loop.Tick).Should().Be(1000);
    }

    [Fact]
    public void Close_IsNotHeldUpByAToolThatDoesNotRead()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        for (int i = 0; i < LogLines.MaxLines; i++)
            engine.Log.Add(new string('x', LogLines.MaxLineLength));
        byte[] all = ToolClient.Bytes(new DevBridgeLogTailRequest { MaxLines = uint.MaxValue });
        for (int i = 0; i < 4; i++)
            tool.Send(DevBridgeOp.LogTail, all);
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 4, EngineFixture.Patience).Should().BeTrue();

        // The write would wait for the whole patience of the fixture.
        var closing = new Thread(engine.Host.Close);
        closing.Start();
        closing.Join(EngineFixture.Patience / 2).Should().BeTrue();
    }

    /// <summary>
    /// The table that native code sees holds the provider by a handle, so a handle that is not given back
    /// keeps the provider, and with it the session, for the life of the process.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterTheClose_NothingHoldsTheProvider(bool aToolLeftInTheMiddle)
    {
        WeakReference provider = ProviderOfAClosedBridge(aToolLeftInTheMiddle);

        for (int i = 0; i < 10 && provider.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        provider.IsAlive.Should().BeFalse();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ProviderOfAClosedBridge(bool aToolLeftInTheMiddle)
    {
        using var engine = new EngineFixture();
        if (aToolLeftInTheMiddle)
        {
            engine.LoseFrames(true);
            LeaveWhileThePictureIsLookedFor(engine);
        }
        using ToolClient tool = engine.Attach();
        tool.Ask(DevBridgeOp.SimState).Status.Should().Be(DevBridgeStatus.Ok);
        return new WeakReference(typeof(DevBridgeHost)
            .GetField("_managed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(engine.Host));
    }

    /// <summary>Asks for a picture and leaves while the main thread works on that request.</summary>
    private static void LeaveWhileThePictureIsLookedFor(EngineFixture engine)
    {
        using ToolClient leaving = engine.Attach();
        using var left = new ManualResetEventSlim();
        engine.Screen.WhenAPictureIsLookedFor = () =>
        {
            engine.Screen.WhenAPictureIsLookedFor = () => { };
            leaving.Dispose();
            if (SpinWait.SpinUntil(() => !IsAttached(engine.Host), EngineFixture.Patience))
                left.Set();
        };
        leaving.Send(DevBridgeOp.FrameCapture);
        left.Wait(EngineFixture.Patience).Should().BeTrue();
    }

    private static bool IsAttached(DevBridgeHost host)
        => typeof(DevBridgeHost).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host) is not null;

    private static byte[] Header(uint length, DevBridgeStatus status = DevBridgeStatus.Ok)
        => ToolClient.Bytes(new DevBridgeMessage
        {
            PayloadLength = length, Op = DevBridgeOp.LogTail, RequestId = 9, Status = status,
        });

    private static int InFlight(DevBridgeHost host)
        => (int)typeof(DevBridgeHost).GetField("_inFlight", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
}
