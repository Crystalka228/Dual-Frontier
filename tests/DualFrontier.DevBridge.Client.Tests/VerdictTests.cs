using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge.Client.Replies;
using DualFrontier.DevBridge.Client.Verdicts;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>The table of the verdict: what happened against what was announced.</summary>
public sealed class VerdictTests
{
    private static readonly RunFailure Crash = new(FailureCodes.EngineCrashed, "the engine crashed", "step", "exit 134; the log says: [FATAL] out of luck");

    private static readonly RunFailure Differ = new(FailureCodes.ImagesDiffer, "the pictures differ", "compare", "5 pixels");

    private static RunVerdict Judge(FailureExpectation? expected, bool ended, params RunFailure[] failures)
        => RunVerdict.Judge(failures, expected, ended, "fine", "tick 3", "/f.png", ["[FATAL] out of luck"]);

    public static TheoryData<string[], string?, bool, VerdictKind, int> Table => new()
    {
        { [], null, true, VerdictKind.AsIntended, 0 },
        { [], null, false, VerdictKind.AsIntended, 0 },
        { [], "engine-crashed", false, VerdictKind.AsIntended, 0 },
        { [], "engine-crashed", true, VerdictKind.Breakage, 1 },
        { ["crash"], null, true, VerdictKind.Breakage, 1 },
        { ["crash"], "engine-crashed", true, VerdictKind.ExpectedFailure, 3 },
        { ["crash"], "engine-crashed", false, VerdictKind.ExpectedFailure, 3 },
        { ["crash"], "images-differ", true, VerdictKind.Breakage, 1 },
        { ["crash", "differ"], "engine-crashed", true, VerdictKind.Breakage, 1 },
        { ["differ", "crash"], "engine-crashed", true, VerdictKind.Breakage, 1 },
        { ["crash"], "engine-crashed:out of luck", true, VerdictKind.ExpectedFailure, 3 },
        { ["crash"], "engine-crashed:EXIT 134", true, VerdictKind.ExpectedFailure, 3 },
        { ["crash"], "engine-crashed:another reason", true, VerdictKind.Breakage, 1 },
        { ["differ", "differ"], "images-differ", true, VerdictKind.Breakage, 1 },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void TheTable(string[] happened, string? announced, bool ended, VerdictKind kind, int exit)
    {
        List<RunFailure> failures = new();
        foreach (string name in happened)
        {
            failures.Add(name == "crash" ? Crash : Differ with { });
        }

        FailureExpectation? expected = null;
        if (announced is not null)
        {
            FailureExpectation.TryParse(announced, out expected).Should().BeTrue();
        }

        RunVerdict verdict = Judge(expected, ended, failures.ToArray());

        verdict.Kind.Should().Be(kind);
        verdict.ExitCode.Should().Be(exit);
    }

    [Fact]
    public void AnAnnouncedFailureThatDidNotCome_SaysSo()
    {
        RunVerdict verdict = Judge(new FailureExpectation(FailureCodes.Degraded, null), true);

        verdict.What.Should().Contain("did not happen").And.Contain("degraded");
    }

    [Fact]
    public void ABreakage_SaysWhatWhereWhyTheLastFrameAndTheEndOfTheLog_VerdictFirst()
    {
        string text = Judge(null, true, Crash).Describe();

        text.Split('\n')[0].Should().Be("BREAKAGE: the engine crashed");
        text.Should().Contain("where: step").And.Contain("why: exit 134")
            .And.Contain("last frame: /f.png").And.Contain("| [FATAL] out of luck");
    }

    [Fact]
    public void ABreakageBesideTheAnnouncedFailure_NamesTheOneNotAnnounced()
    {
        RunVerdict verdict = Judge(
            new FailureExpectation(FailureCodes.EngineCrashed, null), true, Crash, Differ);

        verdict.What.Should().Be("the pictures differ");
        verdict.Where.Should().Be("compare");
    }

    [Fact]
    public void AnAnnouncement_IsUsedUpByTheFirstFailureItFits()
    {
        RunFailure first = Differ with { Why = "5 pixels" }, second = Differ with { Why = "6 pixels" };
        FailureExpectation expected = new(FailureCodes.ImagesDiffer, null);

        RunVerdict.JudgeShown([first, second], [first], expected, null, []).Kind.Should().Be(VerdictKind.ExpectedFailure);
        RunVerdict later = RunVerdict.JudgeShown([first, second], [second], expected, null, []);

        later.Kind.Should().Be(VerdictKind.Breakage);
        later.Why.Should().Be("6 pixels (announced was images-differ, which came too: the pictures differ, compare)");
    }

    [Fact]
    public void WhatTheToolGuesses_ConfirmsNoAnnouncement()
    {
        RunFailure crash = RunFailures.Ended(134, ["[FATAL] the loop failed: boom", "   at Game.Tick()"], "before `status`");

        crash.Why.Should().Contain("a fail-fast");
        new FailureExpectation(FailureCodes.EngineCrashed, "fail-fast").Matches(crash).Should().BeFalse();
        new FailureExpectation(FailureCodes.EngineCrashed, "status").Matches(crash).Should().BeFalse("that is where, not what");
        new FailureExpectation(FailureCodes.EngineCrashed, "BOOM").Matches(crash).Should().BeTrue();
        new FailureExpectation(FailureCodes.EngineCrashed, "sigabrt").Matches(crash).Should().BeTrue();
    }

    [Fact]
    public void TheCauseOfADeath_IsTheLastWordOfTheProcess_AndNoExceptionItOutlived()
    {
        string[] log =
        [
            "[Mod:x] InvalidOperationException: handled",
            "Unhandled exception. System.TypeInitializationException: outer",
            " ---> System.OutOfMemoryException: inner",
            "   at Game.Main()",
        ];

        RunFailures.Ended(134, log, "x").Why.Should().EndWith(
            "; the log says: Unhandled exception. System.TypeInitializationException: outer ---> System.OutOfMemoryException: inner");
        RunFailures.Ended(139, log[..1], "x").Why.Should().NotContain("handled");
        RunFailures.Ended(134, ["Process terminated.", "the map is broken", "   at Game.Main()"], "x").Why.Should().EndWith(
            "; the log says: Process terminated. the map is broken", "a fail-fast says its reason on the next line");
        RunFailures.Ended(137, log, "x").Why.Should().NotContain("the log says", "a signal from outside has no cause in the log");
    }

    [Fact]
    public void AStartThatTheComputerOrTheFolderDoesNotAllow_IsNamedInTheFirstLine()
    {
        string[] log = ["[Mod:a] loaded", "[SHUTDOWN] session closed", "[CANNOT START] a file is missing; unpack it", "For a developer: build"];

        RunFailure atTheStart = RunFailures.EndedAtTheStart(1, log, "starting the engine");
        atTheStart.What.Should().Be("the engine cannot start: a file is missing; unpack it");
        new FailureExpectation(FailureCodes.StartFailed, "file is missing").Matches(atTheStart).Should().BeTrue();
        new FailureExpectation(FailureCodes.StartFailed, "loaded").Matches(atTheStart).Should().BeFalse();

        RunFailures.Ended(1, log, "before `status`").What.Should()
            .Be("the engine cannot start: a file is missing; unpack it");
        RunFailures.Ended(134, log, "x").What.Should().Be(
            "the engine crashed, after it said that it cannot start: a file is missing; unpack it",
            "a release that crashes afterwards must not hide behind the sentence");
        RunFailures.Ended(137, log, "x").What.Should().Be("the engine was killed from outside");
    }

    [Theory]
    [InlineData(139)]
    [InlineData(134)]
    public void AnAnnouncedRefusal_ExcusesNoCrashAfterIt(int exitCode)
    {
        string[] log = ["[CANNOT START] a file is missing; unpack it"];
        FailureExpectation expected = new(FailureCodes.StartFailed, "file is missing");

        expected.Matches(RunFailures.EndedAtTheStart(exitCode, log, "x")).Should().BeFalse();
        expected.Matches(RunFailures.EndedAtTheStart(1, log, "x")).Should().BeTrue();
        new FailureExpectation(FailureCodes.EngineCrashed, "file is missing")
            .Matches(RunFailures.Ended(exitCode, log, "x")).Should().BeFalse();
    }

    [Fact]
    public void TheMarkerInsideAnotherLine_NamesNothing()
        => RunFailures.EndedAtTheStart(1, ["[Mod:a] says [CANNOT START] nonsense"], "x").What
            .Should().Be("the engine ended before the bridge opened");

    [Theory]
    [InlineData(0, FailureCodes.EngineExited, "before it was asked to")]
    [InlineData(1, FailureCodes.EngineExited, "with an error")]
    [InlineData(130, FailureCodes.KilledFromOutside, "killed from outside")]
    [InlineData(132, FailureCodes.EngineCrashed, "crashed")]
    [InlineData(134, FailureCodes.EngineCrashed, "crashed")]
    [InlineData(136, FailureCodes.EngineCrashed, "crashed")]
    [InlineData(137, FailureCodes.KilledFromOutside, "killed from outside")]
    [InlineData(139, FailureCodes.EngineCrashed, "crashed")]
    [InlineData(143, FailureCodes.KilledFromOutside, "killed from outside")]
    [InlineData(200, FailureCodes.EngineExited, "with an error")]
    [InlineData(null, FailureCodes.ExitUnseen, "nobody saw")]
    public void EveryEnd_HasItsOwnCodeAndWords(int? exitCode, string code, string says)
    {
        RunFailure failure = RunFailures.Ended(exitCode, [], "x");

        failure.Code.Should().Be(code);
        failure.What.Should().Contain(says);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("")]
    public void AnUnknownCode_IsNotAnAnnouncement(string text)
        => FailureExpectation.TryParse(text, out _).Should().BeFalse();

    [Fact]
    public void AnEndedEngine_IsNamedByItsExitCode()
    {
        RunFailures.Ended(134, ["boot", "[FATAL] bad"], "step").Should().Match<RunFailure>(f =>
            f.Code == FailureCodes.EngineCrashed && f.Why.Contains("134") && f.Why.Contains("[FATAL] bad"));
        RunFailures.Ended(139, [], "step").Why.Should().Contain("segmentation fault");
        RunFailures.Ended(137, [], "step").Why.Should().StartWith("it was killed from outside (exit code 137, SIGKILL)");
        RunFailures.Ended(0, [], "step").Code.Should().Be(FailureCodes.EngineExited);
        RunFailures.Ended(null, [], "step").Should().Match<RunFailure>(f =>
            f.Code == FailureCodes.ExitUnseen && f.Why.Contains("nobody saw"));
    }

    [Fact]
    public void OnlyWhatTheEngineOrTheBridgeDidWrong_IsAFailure()
    {
        RunFailures.Of(BridgeResult<bool>.Ok(true), "x").Should().BeNull();
        RunFailures.Of(BridgeResult<bool>.Refused(DevBridgeStatus.ErrInvalidState, ""), "x").Should().BeNull();
        RunFailures.Of(BridgeResult<bool>.Refused(DevBridgeStatus.CondBusy, ""), "x").Should().BeNull();
        RunFailures.Of(BridgeResult<bool>.Refused(DevBridgeStatus.FailProvider, ""), "x")!.Code
            .Should().Be(FailureCodes.BridgeFailed);
        RunFailures.Of(BridgeResult<bool>.NotTaken(""), "x")!.Code.Should().Be(FailureCodes.EngineHung);
        RunFailures.Of(BridgeResult<bool>.Unresponsive(""), "x")!.Code.Should().Be(FailureCodes.EngineHung);
        RunFailures.Of(BridgeResult<bool>.Broken(""), "x")!.Code.Should().Be(FailureCodes.BridgeFailed);
        RunFailures.Of(BridgeResult<bool>.Lost(new EngineLoss(true, null, [], "gone")), "x")!.Code
            .Should().Be(FailureCodes.ConnectionLost);
        RunFailures.Of(BridgeResult<bool>.Lost(new EngineLoss(false, 137, [], "gone")), "x")!.Code
            .Should().Be(FailureCodes.KilledFromOutside);
    }

    [Fact]
    public void ADegradedEngine_SaysWhichModAndWhy()
    {
        EngineStatus status = new(
            4, false, "degraded", [new HealthReason("mod", "mod.x", "bang", 3, "unload")], [], [], new SceneState(true, 1));

        RunFailures.Degraded(status, "stop").Should().ContainSingle()
            .Which.Why.Should().Be("mod mod.x faulted at tick 3: bang");
    }
}
