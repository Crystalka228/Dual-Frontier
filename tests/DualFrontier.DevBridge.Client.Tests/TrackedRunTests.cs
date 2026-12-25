using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Tests.Fakes;
using DualFrontier.DevBridge.Client.Verdicts;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>What is a breakage of a run between calls, whoever makes the calls.</summary>
public sealed class TrackedRunTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    // A run whose processes are not there: enough for everything that judges and asks no engine. With a store
    // it is kept there, as `start` leaves it.
    private TrackedRun Run(string? expect = null, long? tick = null, RunStore? store = null)
    {
        KeptRun state = new()
        {
            RunDirectory = _directory.Path, KeeperPid = 0, KeeperStart = 0, Expect = expect, Tick = tick,
        };
        store?.Save(state);
        return TrackedRun.Open(state, store);
    }

    private static FrameImage Picture(byte shade)
        => FrameImage.FromRgb(1, 1, [shade, shade, shade]);

    [Theory]
    [InlineData(DevBridgeStatus.CondBusy, "the engine is busy, try again: later")]
    [InlineData(DevBridgeStatus.ErrUnsupported, "the engine refused (ErrUnsupported): later")]
    public void ARefusal_IsWrongUse_AndNothingIsKept(DevBridgeStatus status, string says)
    {
        TrackedRun run = Run();

        CallProblem problem = run.Explain(BridgeResult<int>.Refused(status, "later"), "step");

        problem.Refusal.Should().Be(says);
        problem.Verdict.Should().BeNull();
        run.State.Failures.Should().BeEmpty();
    }

    [Fact]
    public void AFailedCall_IsKeptWithItsPlace_AndSaved()
    {
        RunStore store = new(_directory.File("state"));
        TrackedRun run = Run(tick: 9, store: store);

        CallProblem problem = run.Explain(BridgeResult<int>.Unresponsive("no reply"), "step");

        problem.Refusal.Should().BeNull();
        problem.Verdict!.Line.Should().Be("BREAKAGE: the engine stopped answering");
        problem.Verdict.Where.Should().Be("during `step`, after tick 9");
        store.Load()!.Failures.Should().ContainSingle().Which.Code.Should().Be(FailureCodes.EngineHung);
    }

    [Fact]
    public async Task ADeathSeenTwice_IsToldOnce_WhereItWasFirstSeen()
    {
        TrackedRun run = Run();

        await run.GoneAsync("before `status`");
        CallProblem second = await run.GoneAsync("before `shot`");

        second.Verdict!.Where.Should().Be("before `status`");
        run.State.Failures.Should().ContainSingle();
    }

    [Fact]
    public void ADegradedEngine_IsAFailureOfTheRun_AndAHealthyOneIsNot()
    {
        TrackedRun run = Run();
        EngineStatus healthy = new(4, false, "normal", [], [], [], new SceneState(true, 1));
        EngineStatus degraded = healthy with
        {
            Health = "degraded", Reasons = [new HealthReason("mod", "mod.a", "boom", 3, "disable it")],
        };

        run.Health(healthy, "status").Line.Should().Be("AS INTENDED: the engine is healthy");
        run.State.Failures.Should().BeEmpty();
        run.Health(degraded, "status").Line.Should().Be("BREAKAGE: the engine runs degraded");
        run.State.Failures.Should().ContainSingle().Which.Where.Should().Be("seen by `status`");
        run.State.Tick.Should().Be(4);
    }

    [Theory]
    [InlineData(200, false, true, "AS INTENDED", 0)]
    [InlineData(0, false, false, "BREAKAGE", 1)]
    [InlineData(0, true, false, "AS INTENDED", 0)]
    [InlineData(200, true, true, "BREAKAGE", 1)]
    public void APictureJudgement_CountsAgainstTheRun_WhenWhatWasAskedDidNotHappen(
        int shade, bool expectDifference, bool same, string label, int kept)
    {
        TrackedRun run = Run();
        ImageComparison comparison = ImageComparison.Compare(Picture(200), Picture((byte)shade), 0);

        PictureVerdict picture = TrackedRun.JudgePictures(
            run, comparison, 0, expectDifference, new PicturePair("ref.png", null, 5), _directory.File("d.png"), null,
            new FileNotes());

        picture.Same.Should().Be(same);
        picture.Verdict.Label.Should().Be(label);
        picture.Verdict.Where.Should().Be("comparing the picture of tick 5 with ref.png");
        run.State.Failures.Should().HaveCount(kept);
    }

    [Fact]
    public void TwoPicturesWithoutARun_AreJudgedToo()
    {
        ImageComparison comparison = ImageComparison.Compare(Picture(1), Picture(2), 0);

        PictureVerdict picture = TrackedRun.JudgePictures(
            null, comparison, 0, false, new PicturePair("a.png", "b.png", null), _directory.File("d.png"), "b.png",
            new FileNotes());

        picture.Verdict.Line.Should().Be("BREAKAGE: the picture differs from the reference");
        picture.Verdict.Why.Should().EndWith($"; the difference is drawn in {_directory.File("d.png")}");
        picture.Verdict.LastFrame.Should().Be("b.png");
    }

    [Fact]
    public void AnAnnouncedFailure_CountsAtACall_AndIsNotDueYet()
    {
        TrackedRun run = Run(expect: "engine-hung");

        run.AsIntended("fine", "here").Line.Should().Be("AS INTENDED: fine");
        run.Explain(BridgeResult<int>.Unresponsive("no reply"), "step").Verdict!.Label.Should().Be("EXPECTED FAILURE");
    }

    [Fact]
    public void AnAnnouncementThatNamesNoFailure_IsWrongUse()
    {
        Action parse = () => FailureExpectation.Parse("nothing");

        parse.Should().Throw<UsageException>().WithMessage("*names no failure*engine-crashed*");
        FailureExpectation.Parse(null).Should().BeNull();
    }

    [UnixFact]
    public async Task TheStop_JudgesWhatEarlierCallsSaw_WritesTheVerdictAndForgetsTheRun()
    {
        using FakeLaunch launch = new();
        EngineStart start = await launch.StartAsync();
        await using DevBridgeClient client = start.Client!;
        await using EngineRun engine = start.Run!;
        RunStore store = new(_directory.File("state"));
        TrackedRun run = TrackedRun.Begin(engine, client, null, store);
        run.Explain(BridgeResult<int>.Broken("nonsense"), "camera");

        RunClosing? closing = await run.StopAsync(client, new StopOptions { QuitTimeout = TimeSpan.FromMinutes(2) });

        closing!.Verdict.Line.Should().Be("BREAKAGE: the bridge sent something the contract does not allow");
        closing.ExitCode.Should().Be(0);
        closing.Tick.Should().Be(7);
        closing.Killed.Should().BeFalse();
        File.ReadAllText(Path.Combine(engine.Directory, "verdict.txt")).Should().StartWith("BREAKAGE");
        store.Load().Should().BeNull();
    }

    [UnixFact]
    public async Task AForcedEnd_KillsTheEngine_AndWritesAVerdict()
    {
        using FakeLaunch launch = new();
        EngineStart start = await launch.StartAsync();
        await using DevBridgeClient client = start.Client!;
        await using EngineRun engine = start.Run!;
        ProcessIdentity? process = engine.Engine;
        TrackedRun run = TrackedRun.Begin(engine, client, null);

        RunClosing closing = await run.ForceAsync("ending the server", "it did not end");

        closing.Killed.Should().BeTrue();
        closing.Verdict.Line.Should().Be("BREAKAGE: the engine had to be killed");
        (await FakeLaunch.GoneAsync(process)).Should().BeTrue();
        File.ReadAllText(Path.Combine(engine.Directory, "verdict.txt")).Should().Contain("it did not end");
    }
    [Fact]
    public void AHangThatGoesOn_IsOneFailure_AndOneAfterAnAnswerIsAnother()
    {
        KeptRun state = Run(expect: "engine-hung").State;
        RunFailure Hang(EngineThread thread, string why)
            => new(FailureCodes.EngineHung, "hung", "here", why) { Thread = thread };

        RunFailure first = state.Add(Hang(EngineThread.Simulation, "step"));
        state.Add(Hang(EngineThread.Any, "hello")).Should().BeSameAs(first, "a bridge that is silent covers every thread");
        state.Add(Hang(EngineThread.Main, "picture")).Should().BeSameAs(first, "nothing has answered since the first");
        state.Answered(EngineThread.Any);
        state.Failures.Should().ContainSingle().Which.Over.Should().BeFalse("the bridge answers and the simulation still hangs");
        state.Add(Hang(EngineThread.Simulation, "pause")).Why.Should().Be("step");
        state.Add(Hang(EngineThread.Main, "picture")).Why.Should().Be("picture", "the bridge answered: another thread hangs too");

        state.Answered(EngineThread.Simulation).Should().BeTrue();
        state.Add(Hang(EngineThread.Simulation, "step"));
        state.Failures.Should().HaveCount(3);
    }

    [Fact]
    public void ABridgeThatWasSilent_IsOverIt_WhateverAnswers()
    {
        KeptRun state = Run().State;
        RunFailure Hang(EngineThread thread) => new(FailureCodes.EngineHung, "hung", "here", "why") { Thread = thread };

        state.Add(Hang(EngineThread.Any));
        state.Answered(EngineThread.Main);
        state.Add(Hang(EngineThread.Simulation));

        state.Failures.Should().HaveCount(2);
    }

    // "Pending" is an answer of the bridge: the thread it speaks for hangs, and the bridge does not.
    [UnixFact]
    public async Task TwoThreadsThatTakeNothingWhileTheBridgeAnswers_AreTwoFailures()
    {
        using FakeLaunch launch = new();
        EngineStart start = await launch.StartAsync(prepare: fake =>
        {
            fake.On(DevBridgeOp.SimStep, (r, c) => c.Refuse(r, DevBridgeStatus.CondPending));
            fake.On(DevBridgeOp.CameraGet, (r, c) => c.Refuse(r, DevBridgeStatus.CondPending));
        });
        await using DevBridgeClient client = start.Client!;
        await using EngineRun engine = start.Run!;
        TrackedRun run = TrackedRun.Begin(engine, client, FailureExpectation.Parse("engine-hung"));
        client.Options = new DevBridgeClientOptions { PendingDeadline = TimeSpan.FromMilliseconds(300) };

        run.Explain(await client.StepAsync(5), "step").Verdict!.Label.Should().Be("EXPECTED FAILURE");
        run.Explain(await client.CameraAsync(), "camera").Verdict!.Label.Should().Be("BREAKAGE");
    }

    [Fact]
    public void ALostConnection_IsOneFailureUntilTheEngineAnswers()
    {
        KeptRun state = Run().State;
        RunFailure Loss(string why) => new(FailureCodes.ConnectionLost, "lost", "here", why);

        state.Add(Loss("closed"));
        state.Add(Loss("nothing listens"));
        state.Failures.Should().ContainSingle();
        state.Answered(EngineThread.Any).Should().BeTrue();
        state.Add(Loss("closed"));

        state.Failures.Should().HaveCount(2);
    }

    [Fact]
    public void ADeathThatNobodySaw_IsReplacedByItsCause_AndByNothingElse()
    {
        KeptRun state = Run().State;

        state.Add(RunFailures.Ended(null, [], "first"));
        state.Add(RunFailures.Ended(134, [], "second")).Code.Should().Be(FailureCodes.EngineCrashed);
        state.Add(RunFailures.Ended(null, [], "third")).Code.Should().Be(FailureCodes.EngineCrashed);

        state.Failures.Should().ContainSingle();
    }

    [Fact]
    public void AKeptRun_ComesBackAsItWas()
    {
        RunStore store = new(_directory.File("state"));
        KeptRun state = Run(expect: "engine-hung", tick: 4).State with
        {
            Engine = new ProcessIdentity(12, 34), Display = new ProcessIdentity(56, 78), QuitAsked = true, KilledByTool = true,
        };
        state.Add(new RunFailure("engine-hung", "what", "where", "why")
        {
            Thread = EngineThread.Main, Evidence = "seen", Over = true,
        });

        store.Save(state);

        store.Load().Should().BeEquivalentTo(state);
    }

    [Fact]
    public void TwoCommandsAtOnce_LoseNoFailureOfEachOther()
    {
        RunStore store = new(_directory.File("state"));
        store.Save(Run().State);
        TrackedRun one = TrackedRun.Open(store.Load()!, store), two = TrackedRun.Open(store.Load()!, store);

        one.Explain(BridgeResult<int>.Broken("nonsense"), "camera");
        two.Explain(BridgeResult<int>.Unresponsive("no reply"), "status");
        one.Explain(BridgeResult<int>.Broken("nonsense"), "camera");

        store.Load()!.Failures.Should().HaveCount(2);
    }

    private static EngineStatus StatusOf(int scene, long tick, bool running = true)
        => new(tick, false, "normal", [], [], [], new SceneState(running, scene));

    [Fact]
    public void ALaterScene_LowersTheTickOfTheRun()
    {
        RunStore store = new(_directory.File("state"));
        TrackedRun run = Run(store: store);
        run.Health(StatusOf(scene: 1, tick: 1000), "status");

        run.Health(StatusOf(scene: 2, tick: 5), "status");

        run.State.Tick.Should().Be(5);
        store.Load().Should().BeEquivalentTo(new { Tick = 5L, Scene = 2 });
        run.Explain(BridgeResult<int>.Unresponsive("no reply"), "step").Verdict!.Where
            .Should().Be("during `step`, after tick 5");
    }

    /// <summary>Only the status has the number of the scene, and a command may never ask for it.</summary>
    [Fact]
    public void AStepInALaterScene_LowersTheTickToo()
    {
        RunStore store = new(_directory.File("state"));
        Run(store: store).Health(StatusOf(scene: 1, tick: 1000), "status");
        TrackedRun next = TrackedRun.Open(store.Load()!, store);

        next.Stepped(5, new SimState(5, 1, 5));

        store.Load().Should().BeEquivalentTo(new { Tick = 5L, Scene = 2 });
    }

    [Theory]
    [InlineData(1, 1000, 2, 5, 2, 5)]
    [InlineData(2, 5, 1, 1000, 2, 5)]
    [InlineData(2, 5, 2, 8, 2, 8)]
    [InlineData(2, 8, 2, 5, 2, 8)]
    public void OfTwoCommands_TheLaterTickOfTheLaterSceneCounts(
        int mine, long myTick, int written, long writtenTick, int scene, long tick)
    {
        KeptRun state = Run().State with { Scene = mine, Tick = myTick };

        state.TakeOver(Run().State with { Scene = written, Tick = writtenTick });

        state.Should().BeEquivalentTo(new { Scene = scene, Tick = tick });
    }

    /// <summary>Nobody has asked for the number yet, and the one who does is the slower of the two.</summary>
    [Fact]
    public void AStatusThatIsKeptLate_DoesNotTakeTheTickOfAStepBack()
    {
        KeptRun step = Run().State, status = Run().State;
        step.NoteTick(100);
        status.NoteTick(50, scene: 1);

        status.TakeOver(step);

        status.Should().BeEquivalentTo(new { Tick = 100L, Scene = 1 });
    }

    [Fact]
    public void ALowerTick_IsOfTheSecondScene_WhenNobodyHasAskedForTheNumber()
    {
        KeptRun state = Run().State;
        state.NoteTick(1000);

        state.NoteTick(5);

        state.Should().BeEquivalentTo(new { Tick = 5L, Scene = 2 });
    }

    [Fact]
    public void ARecordWithoutTheNumberOfTheScene_IsOlderThanEveryScene()
    {
        RunStore store = new(_directory.File("state"));
        store.Save(Run(tick: 1000).State);
        string file = Path.Combine(store.Directory, "engine.json");
        JsonObject record = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        record.Remove("Scene").Should().BeTrue();
        File.WriteAllText(file, record.ToJsonString());
        TrackedRun run = TrackedRun.Open(store.Load()!, store);
        run.State.Scene.Should().Be(0);

        run.Health(StatusOf(scene: 1, tick: 3), "status");

        store.Load().Should().BeEquivalentTo(new { Tick = 3L, Scene = 1 });
    }

    /// <summary>The engine then names tick 0, in the status and in a picture. What was seen of the last scene stays true.</summary>
    [Fact]
    public void WithoutAScene_TheRunKeepsTheTickOfTheLastOne()
    {
        TrackedRun run = Run();
        run.Health(StatusOf(scene: 1, tick: 1000), "status");

        run.Health(StatusOf(scene: 1, tick: 0, running: false), "status");
        run.Keep(FrameImage.FromContract(
            new DevBridgeFrame { Width = 1, Height = 1, RowBytes = 4, Format = DevBridgeContract.FormatRgba8Srgb },
            new byte[4]));

        run.State.Should().BeEquivalentTo(new { Tick = 1000L, Scene = 1 });
    }

    [Fact]
    public void WhatOneCommandSawEnd_DoesNotComeBackWithTheWriteOfAnother()
    {
        RunStore store = new(_directory.File("state"));
        store.Save(Run().State);
        TrackedRun one = TrackedRun.Open(store.Load()!, store);
        one.Explain(BridgeResult<int>.Unresponsive("no reply"), "status");
        TrackedRun two = TrackedRun.Open(store.Load()!, store);
        two.State.Answered(EngineThread.Any);
        two.Save();

        one.Save();
        one.Explain(BridgeResult<int>.Unresponsive("no reply"), "log");

        store.Load()!.Failures.Should().HaveCount(2).And.ContainSingle(f => f.Over);
    }

    [Theory]
    [InlineData(true, 0u)]
    [InlineData(true, 2u)]
    [InlineData(false, 1u)]
    [InlineData(false, 3u)]
    public void APauseThatTheEngineDoesNotShow_IsABreakage(bool asked, uint owners)
    {
        TrackedRun run = Run();

        run.Paused(asked, new SimState(5, owners, 0)).Kind.Should().Be(VerdictKind.Breakage);
        run.Paused(asked, new SimState(5, asked ? 1u : 2u, 0)).Kind.Should().Be(VerdictKind.AsIntended);
        run.State.Failures.Should().ContainSingle();
    }

    [Fact]
    public void AToolThatFails_DoesNotLetTheRunEndAsIntended()
    {
        TrackedRun run = Run(tick: 3);

        RunVerdict verdict = run.ToolFailed(new InvalidOperationException("oops"), "shot");

        verdict.Line.Should().Be("BREAKAGE: this tool itself failed");
        verdict.Where.Should().Be("during `shot`, after tick 3");
        verdict.Why.Should().Be("InvalidOperationException: oops");
        run.State.Failures.Should().ContainSingle();
    }

    [Fact]
    public async Task AnInterruptedStop_LeavesItsOwnWorkToTheNextOne_AndACrashStaysOne()
    {
        TrackedRun quit = Run(), killed = Run();
        File.WriteAllText(Path.Combine(_directory.Path, "record"), "exit 0\n");
        quit.State.QuitAsked = true;
        (await quit.GoneAsync("x")).Refusal.Should().Contain("already asked the engine to end");

        File.WriteAllText(Path.Combine(_directory.Path, "record"), "exit 137\n");
        killed.State.KilledByTool = true;
        (await killed.GoneAsync("x")).Refusal.Should().NotBeNull();
        (await Run().GoneAsync("x")).Verdict!.What.Should().Be("the engine was killed from outside");

        File.WriteAllText(Path.Combine(_directory.Path, "record"), "exit 134\n");
        killed = Run();
        killed.State.KilledByTool = true;
        (await killed.GoneAsync("x")).Verdict!.What.Should().Be("the engine crashed");
    }

    [UnixFact]
    public async Task ARequestToQuitThatNeverArrived_IsForgotten_WhenTheEngineGoesOnDrawing()
    {
        using FakeLaunch launch = new();
        EngineStart start = await launch.StartAsync();
        await using DevBridgeClient client = start.Client!;
        await using EngineRun engine = start.Run!;
        TrackedRun run = TrackedRun.Begin(engine, client, null);
        run.State.QuitAsked = true;

        (await client.StatusAsync()).IsOk.Should().BeTrue();
        run.State.QuitAsked.Should().BeTrue("the bridge answers also while the engine ends");
        (await client.CameraAsync()).IsOk.Should().BeTrue();

        run.State.QuitAsked.Should().BeFalse();
    }

    [UnixFact]
    public async Task APictureThatWasNotTaken_IsAFailure_AndTheEngineIsStillAskedToQuit()
    {
        using FakeLaunch launch = new();
        EngineStart start = await launch.StartAsync(prepare: fake => fake.On(
            DevBridgeOp.FrameCapture, (r, c) => c.Refuse(r, DevBridgeStatus.CondPending, "the frame was lost")));
        await using DevBridgeClient client = start.Client!;
        await using EngineRun engine = start.Run!;
        TrackedRun run = TrackedRun.Begin(engine, client, null);

        RunClosing? closing = await run.StopAsync(client, new StopOptions
        {
            QuitTimeout = TimeSpan.FromMinutes(2),
            Client = new DevBridgeClientOptions { PendingDeadline = TimeSpan.FromSeconds(1) },
        });

        closing!.Verdict.Line.Should().Be("BREAKAGE: the engine did not take the request");
        closing.Verdict.Why.Should().Contain("FrameCapture").And.Contain("the frame was lost");
        closing.Ending.Should().Be("cleanly");
    }

    [UnixTheory]
    [InlineData(DevBridgeStatus.FailProvider, "the bridge failed inside the engine", "not now")]
    [InlineData(DevBridgeStatus.ErrInvalidState, "the engine had to be killed", "it refused to quit (ErrInvalidState): not now")]
    public async Task AnEngineThatRefusesToQuit_IsKilled_AndTheRefusalIsTheReason(DevBridgeStatus status, string what, string why)
    {
        using FakeLaunch launch = new();
        EngineStart start = await launch.StartAsync(prepare: fake =>
            fake.On(DevBridgeOp.Quit, (r, c) => c.Refuse(r, status, "not now")));
        await using DevBridgeClient client = start.Client!;
        await using EngineRun engine = start.Run!;
        TrackedRun run = TrackedRun.Begin(engine, client, null);

        RunClosing? closing = await run.StopAsync(client, new StopOptions { QuitTimeout = TimeSpan.FromSeconds(1) });

        closing!.Verdict.Line.Should().Be($"BREAKAGE: {what}");
        closing.Verdict.Why.Should().Be(why);
        closing.Failures.Should().ContainSingle();
        closing.Killed.Should().BeTrue();
        run.State.QuitAsked.Should().BeFalse("the engine goes on");
    }

    [UnixFact]
    public async Task AnEngineThatHangsAndDoesNotEndWhenAsked_HasOneFailure_TheHang()
    {
        using FakeLaunch launch = new();
        EngineStart start = await launch.StartAsync(prepare: fake =>
        {
            fake.On(DevBridgeOp.SimStep, (_, _) => { });
            fake.Quit = () => { };
        });
        await using DevBridgeClient client = start.Client!;
        await using EngineRun engine = start.Run!;
        TrackedRun run = TrackedRun.Begin(engine, client, FailureExpectation.Parse("engine-hung"));
        client.Options = new DevBridgeClientOptions { ReplyTimeout = TimeSpan.FromSeconds(1) };
        run.Explain(await client.StepAsync(5), "step").Verdict!.Label.Should().Be("EXPECTED FAILURE");

        RunClosing? closing = await run.StopAsync(client, new StopOptions { QuitTimeout = TimeSpan.FromSeconds(1) });

        closing!.Verdict.Line.Should().Be("EXPECTED FAILURE: the engine stopped answering");
        closing.Killed.Should().BeTrue();
        closing.ExitCode.Should().Be(137);
    }
}
