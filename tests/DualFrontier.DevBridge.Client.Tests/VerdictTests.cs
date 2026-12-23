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
    private static readonly RunFailure Crash = new(FailureCodes.EngineCrashed, "the engine crashed", "step", "exit 134");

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
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void TheTable(string[] happened, string? announced, bool ended, VerdictKind kind, int exit)
    {
        List<RunFailure> failures = new();
        foreach (string name in happened)
        {
            failures.Add(name == "crash" ? Crash : Differ);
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
        RunFailures.Ended(0, [], "step").Code.Should().Be(FailureCodes.EngineExited);
        RunFailures.Ended(null, [], "step").Should().Match<RunFailure>(f =>
            f.Code == FailureCodes.EngineCrashed && f.Why.Contains("nobody saw"));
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
            .Should().Be(FailureCodes.EngineCrashed);
    }

    [Fact]
    public void ADegradedEngine_SaysWhichModAndWhy()
    {
        EngineStatus status = new(
            4, false, "degraded", [new HealthReason("mod", "mod.x", "bang", 3, "unload")], [], []);

        RunFailures.Degraded(status, "stop").Why.Should().Be("mod mod.x faulted at tick 3: bang");
    }
}
