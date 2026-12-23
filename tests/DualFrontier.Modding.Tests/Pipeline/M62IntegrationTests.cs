using System;
using System.IO;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Sharing;
using DualFrontier.Systems.Combat;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The replacement of a core system by a mod (MOD_OS_ARCHITECTURE section 6, bridge replacement), driven
/// through <see cref="ModIntegrationPipeline.Apply"/>. The fixtures whose replacement is refused throw from
/// <c>Initialize</c>, so a refusal that comes too late shows as another error.
/// </summary>
public sealed class M62IntegrationTests
{
    [Fact]
    public void Apply_WithReplaceableBridge_SkipsBridgeAndUsesModSystem()
    {
        using var h = new ApplyHarness(new CombatSystem());

        PipelineResult result = h.Pipeline.Apply(new[] { TestModPaths.ReplacesCombat });

        result.Success.Should().BeTrue();
        result.LoadedModIds.Should().ContainSingle()
            .Which.Should().Be("tests.regular.replacescombat");
        result.Errors.Should().BeEmpty();

        ParallelSystemScheduler scheduler = h.Scheduler;
        ContainsSystemByFqn(scheduler, "DualFrontier.Systems.Combat.CombatSystem")
            .Should().BeFalse(
                "the replaced kernel bridge must be omitted from the scheduler's phase list");
        ContainsSystemByFqn(scheduler,
            "Fixture.RegularMod_ReplacesCombat.ReplacementCombatSystem")
            .Should().BeTrue(
                "the mod's replacement system must take the bridge's place in the graph");
    }

    [Fact]
    public void Apply_WithProtectedSystemReplacement_RejectsBatch()
    {
        // SkillSystem carries [BridgeImplementation] without Replaceable.
        using var h = new ApplyHarness(new CombatSystem());
        IReadOnlyList<SystemPhase> phasesBefore = h.Scheduler.Phases;

        PipelineResult result = h.Pipeline.Apply(new[] { TestModPaths.ReplacesProtected });

        result.Success.Should().BeFalse();
        ValidationError err = result.Errors.Should().ContainSingle(e =>
            e.Kind == ValidationErrorKind.ProtectedSystemReplacement &&
            e.ModId == "tests.regular.replacesprotected").Subject;
        err.Message.Should().Contain("DualFrontier.Systems.Pawn.SkillSystem",
            "the diagnostic must echo the offending FQN");
        err.Message.Should().Contain("Replaceable=false",
            "Phase H must explain why the target is protected");
        result.Errors.Should().NotContain(e => e.Message.Contains("threw during Initialize"),
            "Phase H must reject the batch before pass [4] reaches IMod.Initialize");
        h.Scheduler.Phases.Should().BeSameAs(phasesBefore,
            "atomicity: a rejected apply must leave the scheduler's phase list untouched");
    }

    [Fact]
    public void Apply_WithUnknownFqn_RejectsBatch()
    {
        using var h = new ApplyHarness(new CombatSystem());
        IReadOnlyList<SystemPhase> phasesBefore = h.Scheduler.Phases;

        PipelineResult result = h.Pipeline.Apply(new[] { TestModPaths.ReplacesUnknown });

        result.Success.Should().BeFalse();
        ValidationError err = result.Errors.Should().ContainSingle(e =>
            e.Kind == ValidationErrorKind.UnknownSystemReplacement &&
            e.ModId == "tests.regular.replacesunknown").Subject;
        err.Message.Should().Contain("DualFrontier.Phantom.NonExistentSystem",
            "the diagnostic must echo the offending FQN");
        result.Errors.Should().NotContain(e => e.Message.Contains("threw during Initialize"),
            "Phase H must reject the batch before pass [4] reaches IMod.Initialize");
        h.Scheduler.Phases.Should().BeSameAs(phasesBefore,
            "atomicity: a rejected apply must leave the scheduler's phase list untouched");
    }

    [Fact]
    public void Apply_WithTwoModsReplacingSameSystem_RejectsBatchWithConflict()
    {
        using var h = new ApplyHarness(new CombatSystem());
        IReadOnlyList<SystemPhase> phasesBefore = h.Scheduler.Phases;

        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.ReplacesCombat,
            TestModPaths.ReplacesCombatAlt,
        });

        result.Success.Should().BeFalse();
        result.Errors
            .Where(e => e.Kind == ValidationErrorKind.BridgeReplacementConflict)
            .Should().HaveCount(2,
                "both mods must produce a symmetric BridgeReplacementConflict");

        ValidationError errA = result.Errors.Single(e =>
            e.Kind == ValidationErrorKind.BridgeReplacementConflict &&
            e.ModId == "tests.regular.replacescombat");
        errA.ConflictingModId.Should().Be("tests.regular.replacescombat.alt");

        ValidationError errB = result.Errors.Single(e =>
            e.Kind == ValidationErrorKind.BridgeReplacementConflict &&
            e.ModId == "tests.regular.replacescombat.alt");
        errB.ConflictingModId.Should().Be("tests.regular.replacescombat");

        result.Errors.Should().NotContain(e => e.Message.Contains("threw during Initialize"),
            "Phase H must reject the batch before pass [4] reaches IMod.Initialize " +
            "(ReplacesCombatAltMod.Initialize would otherwise throw and surface here)");
        h.Scheduler.Phases.Should().BeSameAs(phasesBefore,
            "atomicity: a rejected apply must leave the scheduler's phase list untouched");
    }

    [Fact]
    public void Apply_WithoutAnyReplaces_BridgesAllRegistered()
    {
        // Not every system of the combat namespace: some of them write one component, and such a graph does not
        // build unless a mod replaces all but one.
        using var h = new ApplyHarness(
            new CombatSystem(),
            new ProjectileSystem(),
            new ComboResolutionSystem(),
            new CompositeResolutionSystem());

        PipelineResult result = h.Pipeline.Apply(new[] { TestModPaths.DependedOn });

        result.Success.Should().BeTrue();
        result.LoadedModIds.Should().ContainSingle()
            .Which.Should().Be("tests.regular.dependedon");

        ParallelSystemScheduler scheduler = h.Scheduler;
        ContainsSystemByFqn(scheduler, "DualFrontier.Systems.Combat.CombatSystem")
            .Should().BeTrue();
        ContainsSystemByFqn(scheduler, "DualFrontier.Systems.Combat.ProjectileSystem")
            .Should().BeTrue();
        ContainsSystemByFqn(scheduler, "DualFrontier.Systems.Combat.ComboResolutionSystem")
            .Should().BeTrue();
        ContainsSystemByFqn(scheduler,
            "DualFrontier.Systems.Combat.CompositeResolutionSystem")
            .Should().BeTrue();
    }

    private static bool ContainsSystemByFqn(ParallelSystemScheduler scheduler, string fqn)
    {
        foreach (SystemPhase phase in scheduler.Phases)
        {
            foreach (SystemBase system in phase.Systems)
            {
                Type t = system.GetType();
                if (t.FullName == fqn)
                    return true;
                // The scheduler holds an ISimulationSystem of a mod inside a SystemAdapter of its type.
                if (t.IsGenericType && t.GetGenericArguments().Length == 1 &&
                    t.GetGenericArguments()[0].FullName == fqn)
                    return true;
            }
        }
        return false;
    }

    private sealed class M62Pipeline
    {
        private readonly ModIntegrationPipeline _inner;
        public ParallelSystemScheduler SchedulerForTests { get; }

        public M62Pipeline(ModIntegrationPipeline inner, ParallelSystemScheduler scheduler)
        {
            _inner = inner;
            SchedulerForTests = scheduler;
        }

        public PipelineResult Apply(System.Collections.Generic.IReadOnlyList<string> modPaths)
            => _inner.Apply(modPaths);
    }
}
