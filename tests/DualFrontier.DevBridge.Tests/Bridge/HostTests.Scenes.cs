using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// An engine without a scene, and scenes that come and go under one connection. As in the tests of the host, a
/// thread is held still, and nothing is measured by time.
/// </summary>
public sealed partial class HostTests
{
    // Far below the time a request may wait for its thread, and far above what an answer takes on a loaded machine.
    private static readonly TimeSpan AnswerAtOnce = TimeSpan.FromSeconds(10);

    [Fact]
    public void WithoutAScene_PicturesAndKeysWork_AndASimRequestSaysThatNoSceneRuns()
    {
        using var engine = new EngineFixture(scene: false, inMenu: true);
        using ToolClient tool = engine.Attach();

        ToolClient.Reply picture = tool.Ask(DevBridgeOp.FrameCapture);
        picture.Status.Should().Be(DevBridgeStatus.Ok);
        picture.As<DevBridgeFrame>().Tick.Should().Be(0);
        ToolClient.Reply key = tool.Ask(
            DevBridgeOp.InputKey,
            ToolClient.Bytes(new DevBridgeInputKeyRequest { Action = DevBridgeContract.KeyPressAndRelease, Count = 1, NameLength = 3 }),
            Encoding.UTF8.GetBytes("F10"));
        key.Status.Should().Be(DevBridgeStatus.Ok);
        key.As<DevBridgeInputSent>().Events.Should().Be(2);
        tool.Ask(DevBridgeOp.CameraGet).Status.Should().Be(DevBridgeStatus.Ok);
        tool.LogTail(1).Status.Should().Be(DevBridgeStatus.Ok);
        tool.Ask(DevBridgeOp.Status).Text.Should().Be(
            """{"scene":{"running":false,"started":0},"tick":0,"paused":false,"health":"normal","reasons":[],"mods":[],"systems":[]}""");

        foreach (DevBridgeOp op in Enum.GetValues<DevBridgeOp>())
        {
            if (DevBridgeContract.GroupOf(op) is not (DevBridgeContract.GroupSim or DevBridgeContract.GroupNativeSim))
                continue;
            ToolClient.Reply refused = tool.Ask(op);
            refused.Status.Should().Be(DevBridgeStatus.ErrInvalidState, op.ToString());
            refused.Text.Should().StartWith("No scene runs", op.ToString());
        }
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience).Should().BeTrue();
        EngineFixture.Field<int>(engine.Host, "_running").Should().Be(0);
        EngineFixture.Field<List<BridgeRequest>>(engine.Host, "_waiting").Should().BeEmpty("each got its one answer");
    }

    [Fact]
    public void WithoutAScene_HelloStillKnowsTheNativeProvider()
    {
        using var engine = new EngineFixture(scene: false, inMenu: true);
        using ToolClient tool = engine.Attach();

        tool.Ask(DevBridgeOp.Hello).As<DevBridgeHello>().HasNativeProvider.Should().Be(1);
    }

    [Fact]
    public void ASecondScene_IsServedOverTheSameConnection()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        tool.Step(3).Status.Should().Be(DevBridgeStatus.Ok);
        SceneOf(tool).Should().Be((true, 1));

        engine.EndScene();
        SceneOf(tool).Should().Be((false, 1));
        tool.Ask(DevBridgeOp.SimState).Status.Should().Be(DevBridgeStatus.ErrInvalidState);

        engine.StartScene();
        SceneOf(tool).Should().Be((true, 2));
        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().Tick.Should().Be(0, "it is another simulation");
        tool.Step(2).As<DevBridgeSimState>().Tick.Should().Be(2);
        tool.Ask(DevBridgeOp.WorldEntityCount).Status.Should().Be(DevBridgeStatus.Ok);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePauseOfTheTool_IsHeldOverTheNextScene(bool held)
    {
        using var engine = new EngineFixture(paused: !held);
        using ToolClient tool = engine.Attach();
        tool.Ask(held ? DevBridgeOp.SimPause : DevBridgeOp.SimResume).Status.Should().Be(DevBridgeStatus.Ok);

        engine.EndScene();
        engine.StartScene();

        var state = tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>();
        state.PauseOwners.Should().Be(held ? DevBridgeContract.PausedByBridge : 0);
        if (held)
            state.Tick.Should().Be(0);
    }

    /// <summary>Only the hold of the tool passes on, although the tool sees both as a pause.</summary>
    [Fact]
    public void ThePauseOfThePlayer_IsNotHeldOverTheNextScene()
    {
        using var engine = new EngineFixture(paused: false);
        using ToolClient tool = engine.Attach();
        engine.Session.Loop.SetPaused(true);
        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().PauseOwners.Should().Be(DevBridgeContract.PausedByEngine);

        engine.EndScene();
        engine.StartScene();

        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().PauseOwners.Should().Be(0);
    }

    [Fact]
    public void AStartIntoTheMenuThatWasAskedToPause_HoldsTheFirstScene()
    {
        using var engine = new EngineFixture(scene: false, inMenu: true, paused: true);
        using ToolClient tool = engine.Attach();
        tool.Ask(DevBridgeOp.SimState).Status.Should().Be(DevBridgeStatus.ErrInvalidState);

        engine.StartScene();

        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().Should().Be(
            new DevBridgeSimState { Tick = 0, PauseOwners = DevBridgeContract.PausedByBridge });
    }

    /// <summary>The hold is taken in the first turn of the simulation thread, and no tick comes before it.</summary>
    [Fact]
    public void ASceneThatWillStartHeld_IsPausedInTheStatusFromTheStart()
    {
        using var engine = new EngineFixture(scene: false, inMenu: true, paused: true);
        using ToolClient tool = engine.Attach();
        engine.StartScene(simulate: false);

        tool.Ask(DevBridgeOp.Status).Json.GetProperty("paused").GetBoolean().Should().BeTrue();

        engine.RunGap();
        engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.Bridge);
    }

    /// <summary>A tool that looks at the state right after the start would take the answer for a failed start.</summary>
    [Fact]
    public void AToolThatComesBeforeTheFirstScene_IsNotToldThatNoneRuns()
    {
        using var engine = new EngineFixture(scene: false, inMenu: false);
        using ToolClient tool = engine.Attach();
        uint state = tool.Send(DevBridgeOp.SimState);
        Thread.Sleep(Short);

        engine.StartScene();

        tool.Receive(state).Status.Should().Be(DevBridgeStatus.Ok);
    }

    /// <summary>Its loop is never started, as when the start of the scene fails. The menu can then say why.</summary>
    [Fact]
    public void AFirstSceneThatEndsWithoutATurn_LetsTheToolIn()
    {
        using var engine = new EngineFixture(scene: false, inMenu: false);
        using ToolClient tool = engine.Attach();
        tool.LongestWait = AnswerAtOnce;
        engine.StartScene(simulate: false);

        engine.EndScene();

        tool.Ask(DevBridgeOp.Hello).Status.Should().Be(DevBridgeStatus.Ok);
        SceneOf(tool).Should().Be((false, 1));
    }

    /// <summary>
    /// The answer comes from the end of the scene. Without that it would still come, at the deadline of the request,
    /// so the tool here waits much shorter than that.
    /// </summary>
    [Fact]
    public void DetachingWhileARequestWaits_AnswersIt()
    {
        using var engine = new EngineFixture(paused: false);
        using ToolClient tool = engine.Attach();
        tool.LongestWait = AnswerAtOnce;
        GameLoop loop = engine.Session.Loop;
        using (SimulationBlock block = engine.BlockSimulation())
        {
            uint pause = tool.Send(DevBridgeOp.SimPause);
            uint count = tool.Send(DevBridgeOp.WorldEntityCount);
            tool.Ask(DevBridgeOp.Hello);
            engine.HoldFrames(true);

            engine.Host.Detach();

            foreach (uint id in new[] { pause, count })
            {
                ToolClient.Reply reply = tool.Receive(id);
                reply.Status.Should().Be(DevBridgeStatus.ErrInvalidState);
                reply.Text.Should().Contain("The scene ended").And.Contain("did nothing");
            }
            block.StillHolds.Should().BeTrue("the simulation is not waited for");
            engine.HoldFrames(false);
        }

        engine.OnSimulation(() => 0);
        loop.PauseOwners.Should().Be(PauseOwners.None);
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience).Should().BeTrue();
    }

    /// <summary>It is neither waited for nor lost, and the hold it works under passes on.</summary>
    [Fact]
    public void AStepThatRunsWhenItsSceneEnds_IsAnswered_AndTheNextSceneIsHeld()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        uint step = tool.Send(DevBridgeOp.SimStep, ToolClient.Bytes(new DevBridgeSimStepRequest { Ticks = 1000 }));
        SpinWait.SpinUntil(() => engine.Session.Loop.Tick > 0, EngineFixture.Patience).Should().BeTrue();

        engine.EndScene();
        engine.StartScene();

        ToolClient.Reply reply = tool.Receive(step);
        reply.Status.Should().Be(DevBridgeStatus.Ok);
        reply.As<DevBridgeSimState>().Tick.Should().BePositive();
        tool.Ask(DevBridgeOp.SimState).As<DevBridgeSimState>().Should().Be(
            new DevBridgeSimState { Tick = 0, PauseOwners = DevBridgeContract.PausedByBridge });
    }

    /// <summary>
    /// The reading thread is stopped in the middle of its work by a lock that the test holds: in the health of
    /// the session, or on the way into the queue of the loop. The scene may not end around it, and a request that is
    /// read during that wait no longer finds the scene.
    /// </summary>
    [Theory]
    [InlineData(DevBridgeOp.Status)]
    [InlineData(DevBridgeOp.SimPause)]
    public void Detach_WaitsForAReaderThatIsStillInTheScene(DevBridgeOp op)
    {
        using var engine = new EngineFixture(paused: false);
        using ToolClient tool = engine.Attach();
        engine.HoldFrames(true);
        object held = op == DevBridgeOp.Status
            ? EngineFixture.Field<object>(engine.Session, "_healthLock")
            : EngineFixture.Field<object>(EngineFixture.Field<object>(engine.Session.Loop, "_requests"), "_lock");
        ManagedProvider managed = EngineFixture.Field<ManagedProvider>(engine.Host, "_managed");
        var detaching = new Thread(engine.Host.Detach);
        uint asked;
        uint later;
        lock (held)
        {
            asked = tool.Send(op);
            SpinWait.SpinUntil(() => InFlight(engine.Host) == 1, EngineFixture.Patience).Should().BeTrue();
            detaching.Start();
            SpinWait.SpinUntil(() => managed.Scene is null, AnswerAtOnce)
                .Should().BeTrue("nobody enters the scene once its end has begun");
            later = tool.Send(DevBridgeOp.Status);
            detaching.Join(5 * Short).Should().BeFalse("a reader is in the scene");
        }

        detaching.Join(EngineFixture.Patience).Should().BeTrue();
        tool.Receive(asked).Status.Should().Be(
            op == DevBridgeOp.Status ? DevBridgeStatus.Ok : DevBridgeStatus.ErrInvalidState);
        tool.Receive(later).Json.GetProperty("scene").GetProperty("running").GetBoolean().Should().BeFalse();
        engine.HoldFrames(false);
        engine.OnSimulation(() => 0);
        engine.Session.Loop.PauseOwners.Should().Be(PauseOwners.None, "a request that was answered so did nothing");
    }

    /// <summary>A key that a tool sends can end the scene, and it does so inside the request.</summary>
    [Fact]
    public void ARequestThatEndsTheScene_IsAnswered()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        engine.Screen.WhenTheCameraIsRead = engine.Host.Detach;

        tool.Ask(DevBridgeOp.CameraGet).Status.Should().Be(DevBridgeStatus.Ok);

        SceneOf(tool).Should().Be((false, 1));
    }

    [Fact]
    public void APictureThatIsOpenWhenTheSceneEnds_StillComes()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        tool.Step(4);
        engine.LoseFrames(true);
        uint picture = tool.Send(DevBridgeOp.FrameCapture);
        SpinWait.SpinUntil(() => engine.Screen.PictureIsRequested, EngineFixture.Patience).Should().BeTrue();

        engine.EndScene();
        engine.LoseFrames(false);

        ToolClient.Reply reply = tool.Receive(picture);
        reply.Status.Should().Be(DevBridgeStatus.Ok);
        reply.As<DevBridgeFrame>().Tick.Should().Be(0, "it shows no scene");
    }

    [Fact]
    public void APictureWhoseFrameWasLost_SaysTheTickOfTheFrameThatCame()
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        tool.Step(4);
        engine.LoseFrames(true);
        uint picture = tool.Send(DevBridgeOp.FrameCapture);
        SpinWait.SpinUntil(() => engine.Screen.PictureIsRequested, EngineFixture.Patience).Should().BeTrue();
        tool.Step(3).Status.Should().Be(DevBridgeStatus.Ok);

        engine.LoseFrames(false);

        tool.Receive(picture).As<DevBridgeFrame>().Tick.Should().Be(7);
    }

    /// <summary>
    /// The scene changes in the gap between two frames. A picture that is drawn by then shows the old scene, though
    /// nobody has taken it yet; one that is drawn afterwards does not.
    /// </summary>
    [Theory]
    [InlineData(true, false, 4)]
    [InlineData(true, true, 4)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 0)]
    public void APictureOverAChangeOfScene_SaysTheTickOfTheSceneItShows(bool drawnBefore, bool another, long tick)
    {
        using var engine = new EngineFixture();
        using ToolClient tool = engine.Attach();
        tool.Step(4);
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience).Should().BeTrue();
        engine.HoldFrames(true);
        uint picture = tool.Send(DevBridgeOp.FrameCapture);
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 1, EngineFixture.Patience).Should().BeTrue();
        engine.Host.ServeMainThread();
        engine.Screen.PictureIsRequested.Should().BeTrue();

        if (drawnBefore)
            engine.Screen.DrawFrame();
        engine.Host.Detach();
        using EngineSession next = EngineFixture.NewSession();
        if (another)
            engine.Host.Attach(next);
        if (!drawnBefore)
            engine.Screen.DrawFrame();

        engine.HoldFrames(false);
        ToolClient.Reply reply = tool.Receive(picture);
        engine.HoldFrames(true);
        engine.Host.Detach();
        engine.HoldFrames(false);
        reply.Status.Should().Be(DevBridgeStatus.Ok);
        reply.As<DevBridgeFrame>().Tick.Should().Be(tick);
    }

    [Fact]
    public void Attach_RefusesALoopThatRuns_AndASecondScene_AndCloseLetsGoOfTheScene()
    {
        using var engine = new EngineFixture(scene: false, inMenu: true);
        engine.HoldFrames(true);
        engine.Host.Detach();
        using EngineSession first = EngineFixture.NewSession();
        first.Loop.Start();
        engine.Host.Invoking(host => host.Attach(first)).Should().Throw<InvalidOperationException>();
        first.Dispose();
        using EngineSession second = EngineFixture.NewSession();
        engine.Host.Attach(second);
        engine.Host.Invoking(host => host.Attach(second)).Should().Throw<InvalidOperationException>();
        engine.Host.Detach();
        engine.Host.Detach();
        engine.Host.Attach(second);
        ManagedProvider managed = EngineFixture.Field<ManagedProvider>(engine.Host, "_managed");
        managed.Scene.Should().NotBeNull();

        engine.Host.Close();
        managed.Scene.Should().BeNull("a bridge that closes lets go too");
        engine.Host.Attach(second);
        managed.Scene.Should().BeNull("the bridge is closed");
        engine.HoldFrames(false);
    }

    /// <summary>The caller gets no host then, so nobody else could close it.</summary>
    [Fact]
    public void OpeningWithALoopThatRuns_LeavesNothingOpen()
    {
        using var directory = new TempDirectory();
        var options = new DevBridgeOptions(directory.File("engine.sock"), StartPaused: false, StartInMenu: false);
        var screen = new FakeScreen();
        var log = new LogLines();
        using EngineSession session = EngineFixture.NewSession();
        session.Loop.Start();

        FluentActions.Invoking(() => DevBridgeHost.Open(options, session, screen, log))
            .Should().Throw<InvalidOperationException>().WithMessage("*before its loop starts*");

        File.Exists(options.SocketPath).Should().BeFalse();
        DevBridgeHost second = DevBridgeHost.Open(options, screen, log);
        second.Close();
    }

    /// <summary>
    /// A tool that never stops asking, over scenes that end at any moment of it. Every request gets one reply, and
    /// each is a full answer or the word that no scene runs.
    /// </summary>
    [Fact]
    public void ScenesThatComeAndGoUnderAFlood_LeaveNoRequestWithoutAnAnswer()
    {
        const int Scenes = 12;
        using var engine = new EngineFixture(scene: false, inMenu: true, paused: false);
        using ToolClient tool = engine.Attach();
        DevBridgeOp[] ops =
            [DevBridgeOp.SimState, DevBridgeOp.Status, DevBridgeOp.WorldEntityCount, DevBridgeOp.CameraGet, DevBridgeOp.ComponentList];
        bool stop = false;
        int answered = 0, inScenes = 0, without = 0;
        Exception? failure = null;
        var asking = new Thread(() => failure = Record.Exception(() =>
        {
            for (int round = 0; !Volatile.Read(ref stop); round++)
            {
                var sent = new uint[20];
                for (int i = 0; i < sent.Length; i++)
                    sent[i] = tool.Send(ops[(round + i) % ops.Length]);
                foreach (uint id in sent)
                {
                    ToolClient.Reply reply = tool.Receive(id);
                    reply.Status.Should().BeOneOf(DevBridgeStatus.Ok, DevBridgeStatus.ErrInvalidState);
                    answered++;
                    if (reply.Op == DevBridgeOp.SimState && reply.Status == DevBridgeStatus.Ok)
                        inScenes++;
                    if (reply.Status == DevBridgeStatus.ErrInvalidState)
                        without++;
                }
            }
        }));
        asking.Start();

        var random = new Random(4711);
        for (int i = 0; i < Scenes; i++)
        {
            engine.StartScene();
            Thread.Sleep(random.Next(0, 120));
            engine.EndScene();
            Thread.Sleep(random.Next(0, 5));
        }
        Volatile.Write(ref stop, true);
        asking.Join(EngineFixture.Patience).Should().BeTrue();

        failure.Should().BeNull();
        answered.Should().BePositive();
        inScenes.Should().BePositive("the flood met a scene");
        without.Should().BePositive("the flood met the time between two");
        SceneOf(tool).Should().Be((false, Scenes));
        SpinWait.SpinUntil(() => InFlight(engine.Host) == 0, EngineFixture.Patience).Should().BeTrue();
    }

    /// <summary>
    /// The bridge lives on in the menu with a silent tool, so what it kept of a scene would stay for as long. The
    /// many connections come first, because the runtime then compiles the way of a request anew and joins its parts:
    /// only that code can leave a scene in the frame of a thread that waits.
    /// </summary>
    [Fact]
    public void ASceneThatEnded_IsHeldByNothingOfTheBridge()
    {
        using var engine = new EngineFixture(scene: false, inMenu: true);
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < 100; i++)
            {
                using ToolClient before = engine.Attach();
                before.Ask(DevBridgeOp.Status);
            }

            // It compiles in the background, once no new code has run for a while.
            Thread.Sleep(3 * Short);
        }
        using ToolClient tool = engine.Attach();
        WeakReference session = SessionOfAServedScene(engine, tool);

        for (int i = 0; i < 10 && session.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        session.IsAlive.Should().BeFalse();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference SessionOfAServedScene(EngineFixture engine, ToolClient tool)
    {
        engine.StartScene();
        tool.Step(2).Status.Should().Be(DevBridgeStatus.Ok);
        tool.Ask(DevBridgeOp.WorldEntityCount).Status.Should().Be(DevBridgeStatus.Ok);
        tool.Ask(DevBridgeOp.Status).Status.Should().Be(DevBridgeStatus.Ok);
        var session = new WeakReference(engine.Session);
        engine.EndScene();
        return session;
    }

    private static (bool Running, int Started) SceneOf(ToolClient tool)
    {
        JsonElement scene = tool.Ask(DevBridgeOp.Status).Json.GetProperty("scene");
        return (scene.GetProperty("running").GetBoolean(), scene.GetProperty("started").GetInt32());
    }
}
