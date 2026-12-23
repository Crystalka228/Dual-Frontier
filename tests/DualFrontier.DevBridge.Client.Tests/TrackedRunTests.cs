using System;
using System.IO;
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

    // A run whose processes are not there: enough for everything that judges and asks no engine.
    private TrackedRun Run(string? expect = null, long? tick = null, RunStore? store = null)
    {
        KeptRun state = new()
        {
            RunDirectory = _directory.Path, KeeperPid = 0, KeeperStart = 0, Expect = expect, Tick = tick,
        };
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

        await run.DiedAsync("before `status`");
        RunVerdict second = await run.DiedAsync("before `shot`");

        second.Where.Should().Be("before `status`");
        run.State.Failures.Should().ContainSingle();
    }

    [Fact]
    public void ADegradedEngine_IsAFailureOfTheRun_AndAHealthyOneIsNot()
    {
        TrackedRun run = Run();
        EngineStatus healthy = new(4, false, "normal", [], [], []);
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
            run, comparison, 0, expectDifference, "the picture", "ref.png", null, null);

        picture.Same.Should().Be(same);
        picture.Verdict.Label.Should().Be(label);
        picture.Verdict.Where.Should().Be("comparing the picture with ref.png");
        run.State.Failures.Should().HaveCount(kept);
    }

    [Fact]
    public void TwoPicturesWithoutARun_AreJudgedToo()
    {
        ImageComparison comparison = ImageComparison.Compare(Picture(1), Picture(2), 0);

        PictureVerdict picture = TrackedRun.JudgePictures(
            null, comparison, 0, false, "b.png", "a.png", "d.png", "b.png");

        picture.Verdict.Line.Should().Be("BREAKAGE: the picture differs from the reference");
        picture.Verdict.Why.Should().EndWith("; the difference is drawn in d.png");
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
        TrackedRun run = TrackedRun.Begin(engine, null, store);
        run.Explain(BridgeResult<int>.Broken("nonsense"), "camera");

        RunClosing closing = await run.StopAsync(client, TimeSpan.FromMinutes(2));

        closing.Verdict.Line.Should().Be("BREAKAGE: the bridge sent something the contract does not allow");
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
        TrackedRun run = TrackedRun.Begin(engine, null);

        RunClosing closing = await run.ForceAsync("ending the server", "it did not end");

        closing.Killed.Should().BeTrue();
        closing.Verdict.Line.Should().Be("BREAKAGE: the engine had to be killed");
        (await FakeLaunch.GoneAsync(process)).Should().BeTrue();
        File.ReadAllText(Path.Combine(engine.Directory, "verdict.txt")).Should().Contain("it did not end");
    }
}
