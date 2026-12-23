using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Sharing;
using DualFrontier.Systems.Combat;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A mod that was loaded from disk leaves: after the unload chain its load context is collected
/// (MOD_OS_ARCHITECTURE section 9.4, the unload chain). One fixture registers nothing, the other a system
/// that replaces a core one, so a scheduler, a graph or a registry that keeps the mod shows here.
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class M73Phase2DebtTests
{
    [Fact]
    public void RegularMod_DependedOn_LoadsAndUnloadsCleanly_WrReleasedWithinTimeout()
    {
        using var h = new ApplyHarness();
        const string modId = "tests.regular.dependedon";
        PipelineResult applyResult = h.Pipeline.Apply(new[] { TestModPaths.DependedOn });
        applyResult.Success.Should().BeTrue(
            $"the fixture must apply cleanly for the unload assertion to be meaningful " +
            $"(errors: {string.Join("; ", applyResult.Errors.Select(e => e.Message))})");

        WeakReference alcRef = CaptureAlcAndDropLocals(h.Pipeline, modId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(modId);

        warnings.Should().BeEmpty(
            "a clean fixture mod must traverse steps 1–7 without warnings");
        ModUnloadAssertions.AssertAlcReleasedWithin(
            alcRef, context: "Fixture.RegularMod_DependedOn");
    }

    [Fact]
    public void RegularMod_ReplacesCombat_LoadsAndUnloadsCleanly_WrReleasedWithinTimeout()
    {
        using var h = new ApplyHarness(new CombatSystem());
        const string modId = "tests.regular.replacescombat";
        PipelineResult applyResult = h.Pipeline.Apply(new[] { TestModPaths.ReplacesCombat });
        applyResult.Success.Should().BeTrue(
            $"the fixture must apply cleanly for the unload assertion to be meaningful " +
            $"(errors: {string.Join("; ", applyResult.Errors.Select(e => e.Message))})");

        WeakReference alcRef = CaptureAlcAndDropLocals(h.Pipeline, modId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(modId);

        warnings.Should().BeEmpty(
            "a clean fixture mod must traverse steps 1–7 without warnings");
        ModUnloadAssertions.AssertAlcReleasedWithin(
            alcRef, context: "Fixture.RegularMod_ReplacesCombat");
    }

    /// <summary>
    /// A weak reference to the load context of an active mod. Not inlined, so that no frame of the caller holds
    /// the mod (CODING_STANDARDS section 2.9, stack-frame retention).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CaptureAlcAndDropLocals(
        ModIntegrationPipeline pipeline,
        string modId)
    {
        LoadedMod loaded = pipeline.GetActiveModForTests(modId)
            ?? throw new InvalidOperationException(
                $"GetActiveModForTests returned null for '{modId}'; the fixture did not apply.");
        return new WeakReference(loaded.Context);
    }
}
