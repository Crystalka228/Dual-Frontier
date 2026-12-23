using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// Step 7 of <see cref="ModIntegrationPipeline.UnloadMod"/>: it waits for the load context of the mod
/// to be collected and warns when it is not (MOD_OS_ARCHITECTURE section 9.4, the unload chain). The
/// release of a mod loaded from disk is covered in <c>M73Phase2DebtTests</c>.
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class M73Step7Tests
{
    private const string TestModId = "tests.regular.m73step7";

    [Fact]
    public void UnloadMod_Step7_HappyPath_NoTimeoutWarning()
    {
        using var h = new ApplyHarness();
        InjectAndApply(h, new EmptyMod());

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        warnings.Should().BeEmpty(
            "an empty in-memory ALC must release inside the 10 s spin and emit no ModUnloadTimeout warning");
    }

    [Fact]
    public void UnloadMod_Step7_TimeoutPath_EmitsModUnloadTimeoutWarning()
    {
        // The reference held here is what a leak looks like to step 7.
        using var h = new ApplyHarness();
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        warnings.Should().ContainSingle(
            "every other step succeeds for an EmptyMod");
        warnings[0].Message.Should().Contain("ModUnloadTimeout");
        GC.KeepAlive(alcRetainer);
    }

    [Fact]
    public void UnloadMod_Step7_TimeoutWarning_HasCanonicalShape()
    {
        using var h = new ApplyHarness();
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        ValidationWarning w = warnings.Should().ContainSingle().Subject;
        w.ModId.Should().Be(TestModId);
        w.Message.Should().Contain("ModUnloadTimeout",
            "this word tells a leaked reference from a step that failed");
        w.Message.Should().Contain(TestModId,
            "the warning must name the offending mod by id");
        w.Message.Should().Contain("MOD_OS_ARCHITECTURE section 9.4, the unload chain: step 7");
        w.Message.Should().Contain("10000 ms",
            "the warning must record how long step 7 waited");
        GC.KeepAlive(alcRetainer);
    }

    [Fact]
    public void UnloadMod_Step7_AfterEarlierStepFailure_StillRunsAndTimesOut()
    {
        // Step 2 throws and the held context makes step 7 time out, so both leave their warning.
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        warnings.Should().HaveCount(2,
            "one warning for the throw of step 2 and one for the timeout of step 7");
        warnings.Should().Contain(w => w.Message.Contains("step 2 failed"),
            "step 2 failure must surface even though step 7 also times out");
        warnings.Should().Contain(w => w.Message.Contains("ModUnloadTimeout"),
            "step 7 must run whatever the earlier steps did");
        GC.KeepAlive(alcRetainer);
    }

    [Fact]
    public void UnloadMod_Step7_Timeout_ModRemovedFromActiveSet_OnRetryReturnsEmpty()
    {
        using var h = new ApplyHarness();
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> first = h.Pipeline.UnloadMod(TestModId);
        first.Should().NotBeEmpty(
            "the test setup must produce at least one ModUnloadTimeout warning on the first call");
        first[0].Message.Should().Contain("ModUnloadTimeout");

        IReadOnlyList<ValidationWarning> second = h.Pipeline.UnloadMod(TestModId);

        second.Should().BeEmpty(
            "after the first unload the mod is no longer in _activeMods regardless of step 7 timeout");
        GC.KeepAlive(alcRetainer);
    }

    /// <summary>
    /// Returns the load context of an active mod, to be kept alive with
    /// <see cref="GC.KeepAlive(object)"/> until the end of the test. Not inlined, so that the context is
    /// all the caller's frame holds of the mod.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object CaptureContextAndDropMod(
        ModIntegrationPipeline pipeline,
        string modId)
    {
        LoadedMod loaded = pipeline.GetActiveModForTests(modId)
            ?? throw new InvalidOperationException(
                $"GetActiveModForTests returned null for '{modId}'; the test fixture did not apply.");
        return loaded.Context;
    }

    private static void InjectAndApply(ApplyHarness h, IMod mod, string? modId = null)
    {
        string id = modId ?? TestModId;
        PipelineResult result = h.Apply(h.Add(id, mod));
        result.Success.Should().BeTrue(
            "the test fixture must apply cleanly so the step under test is meaningful " +
            $"(errors: {ApplyHarness.Describe(result)})");
    }

    private sealed class EmptyMod : IMod
    {
        public void Initialize(IModApi api) { }
        public void Unload() { }
    }
}
