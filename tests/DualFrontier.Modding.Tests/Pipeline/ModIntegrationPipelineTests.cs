using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures.GoodMod;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// <see cref="ModIntegrationPipeline.Apply"/> and <see cref="ModIntegrationPipeline.UnloadAll"/> over
/// in-memory mods: what a success changes, and that a refused batch changes nothing.
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class ModIntegrationPipelineTests
{
    [Fact]
    public void Pipeline_with_valid_mod_loads_and_rebuilds_scheduler()
    {
        using var h = new ApplyHarness(new CoreSystemA());
        IReadOnlyList<SystemPhase> before = h.Scheduler.Phases;

        LoadedMod mod = InjectMod(h, "com.example.good", new GoodMod(),
            new[] { typeof(GoodSystem) });
        PipelineResult result = h.Pipeline.Apply(new[] { mod.ModId });

        result.Success.Should().BeTrue();
        result.LoadedModIds.Should().ContainSingle().Which.Should().Be("com.example.good");
        h.Scheduler.Phases.Should().NotBeSameAs(before);
        FindSystem<GoodSystem>(h.Scheduler).Should().NotBeNull();
    }

    [Fact]
    public void Pipeline_with_version_conflict_rejects_mod_keeps_old_scheduler()
    {
        using var h = new ApplyHarness(new CoreSystemA());
        IReadOnlyList<SystemPhase> before = h.Scheduler.Phases;

        LoadedMod mod = InjectMod(h, "com.example.future", new GoodMod(),
            new[] { typeof(GoodSystem) },
            requiresVersion: "3.0.0");
        PipelineResult result = h.Pipeline.Apply(new[] { mod.ModId });

        result.Success.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.IncompatibleContractsVersion);
        h.Scheduler.Phases.Should().BeSameAs(before);
    }

    [Fact]
    public void Pipeline_with_write_conflict_rejects_both_mods_with_precise_message()
    {
        using var h = new ApplyHarness(new CoreSystemA());
        IReadOnlyList<SystemPhase> before = h.Scheduler.Phases;

        LoadedMod modA = InjectMod(h, "com.example.a", new WriteAMod1(),
            new[] { typeof(WriteAMod1System) });
        LoadedMod modB = InjectMod(h, "com.example.b", new WriteAMod2(),
            new[] { typeof(WriteAMod2System) });

        PipelineResult result = h.Pipeline.Apply(new[] { modA.ModId, modB.ModId });

        result.Success.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.ModId == "com.example.a" &&
            e.ConflictingModId == "com.example.b" &&
            e.ConflictingComponent == typeof(ConflictComponent));
        result.Errors.Should().Contain(e =>
            e.ModId == "com.example.b" &&
            e.ConflictingModId == "com.example.a");
        h.Scheduler.Phases.Should().BeSameAs(before);
    }

    [Fact]
    public void Pipeline_build_failure_leaves_old_scheduler_intact()
    {
        // Two systems that read what the other writes: no write conflict for the validator, but a cycle for the
        // graph.
        using var h = new ApplyHarness(new CoreReadsBWritesA());
        IReadOnlyList<SystemPhase> before = h.Scheduler.Phases;

        LoadedMod mod = InjectMod(h, "com.example.cycle", new CycleMod(),
            new[] { typeof(CycleModSystem) });
        PipelineResult result = h.Pipeline.Apply(new[] { mod.ModId });

        result.Success.Should().BeFalse();
        h.Scheduler.Phases.Should().BeSameAs(before);
    }

    [Fact]
    public void Pipeline_unload_removes_mod_systems_from_scheduler()
    {
        using var h = new ApplyHarness(new CoreSystemA());

        LoadedMod mod = InjectMod(h, "com.example.good", new GoodMod(),
            new[] { typeof(GoodSystem) });
        h.Pipeline.Apply(new[] { mod.ModId }).Success.Should().BeTrue();
        FindSystem<GoodSystem>(h.Scheduler).Should().NotBeNull();

        h.Pipeline.UnloadAll();

        FindSystem<GoodSystem>(h.Scheduler).Should().BeNull();
        FindSystem<CoreSystemA>(h.Scheduler).Should().NotBeNull();
    }

    /// <summary>
    /// Component ids that a batch has taken go back when the batch is refused (MOD_OS_ARCHITECTURE section 8.3,
    /// the commit guarantee). The good mod registers its component first, then the other one throws.
    /// </summary>
    [Fact]
    public void FailedApply_WithdrawsComponentIdentitiesTheBatchCreated()
    {
        using var h = new ApplyHarness();
        LoadedMod good = InjectMod(h, "com.example.good", new GoodMod(), new[] { typeof(GoodSystem) });
        LoadedMod thrower = InjectMod(h, "com.example.thrower", new ThrowingInitMod(), Array.Empty<Type>());

        PipelineResult result = h.Pipeline.Apply(new[] { good.ModId, thrower.ModId });

        result.Success.Should().BeFalse("the second mod throws from Initialize");
        h.World.Registry!.IsIdentityRegistered("mod." + good.ModId, typeof(GoodComponent).FullName!)
            .Should().BeFalse(
                "the batch never committed, so the component id it allocated must be withdrawn");
    }

    private sealed class ThrowingInitMod : IMod
    {
        public void Initialize(IModApi api)
            => throw new InvalidOperationException("deliberate Initialize failure");

        public void Unload() { }
    }

    private static LoadedMod InjectMod(
        ApplyHarness h,
        string modId,
        IMod instance,
        IReadOnlyList<Type> declaredSystemTypes,
        string requiresVersion = "2.0.0")
    {
        var manifest = new ModManifest
        {
            Id = modId,
            Name = modId,
            Version = "1.0.0",
            Author = "Test",
            RequiresContractsVersion = requiresVersion,
        };
        var context = new ModLoadContext(modId);
        var mod = new LoadedMod(modId, manifest, instance, context, declaredSystemTypes);
        h.Loader.RegisterLoaded(mod);
        return mod;
    }

    private static T? FindSystem<T>(ParallelSystemScheduler scheduler) where T : SystemBase
    {
        foreach (SystemPhase phase in scheduler.Phases)
        {
            foreach (SystemBase s in phase.Systems)
            {
                if (s is T match)
                    return match;
            }
        }
        return null;
    }

    public sealed class CoreComponentX : IComponent { public int X { get; init; } }
    public sealed class CoreComponentY : IComponent { public int Y { get; init; } }
    public sealed class ConflictComponent : IComponent { public int V { get; init; } }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(CoreComponentX) })]
    [TickRate(DualFrontier.Contracts.Attributes.TickRates.NORMAL)]
    public sealed class CoreSystemA : SystemBase
    {
        public override void Update(float delta) { }
    }

    // With CycleModSystem this is the cycle that Build finds.
    [SystemAccess(reads: new[] { typeof(CycleModComponent) }, writes: new[] { typeof(CoreComponentX) })]
    [TickRate(DualFrontier.Contracts.Attributes.TickRates.NORMAL)]
    public sealed class CoreReadsBWritesA : SystemBase
    {
        public override void Update(float delta) { }
    }

    public struct CycleModComponent : IComponent { public int C; }

    [SystemAccess(reads: new[] { typeof(CoreComponentX) }, writes: new[] { typeof(CycleModComponent) })]
    [TickRate(DualFrontier.Contracts.Attributes.TickRates.NORMAL)]
    public sealed class CycleModSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    private sealed class CycleMod : IMod
    {
        public void Initialize(IModApi api)
        {
            api.RegisterComponent<CycleModComponent>();
            api.RegisterSystem<CycleModSystem>();
        }
        public void Unload() { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(ConflictComponent) })]
    [TickRate(DualFrontier.Contracts.Attributes.TickRates.NORMAL)]
    public sealed class WriteAMod1System : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(ConflictComponent) })]
    [TickRate(DualFrontier.Contracts.Attributes.TickRates.NORMAL)]
    public sealed class WriteAMod2System : SystemBase
    {
        public override void Update(float delta) { }
    }

    private sealed class WriteAMod1 : IMod
    {
        public void Initialize(IModApi api) => api.RegisterSystem<WriteAMod1System>();
        public void Unload() { }
    }

    private sealed class WriteAMod2 : IMod
    {
        public void Initialize(IModApi api) => api.RegisterSystem<WriteAMod2System>();
        public void Unload() { }
    }
}
