using System;
using System.Collections.Generic;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Sdk;

/// <summary>
/// How often a system runs is resolved when the graph is built and stands in the metadata of the scheduler:
/// a missing or non-positive rate means every tick, an adapter answers with the rate of the system it
/// wraps, and a system without metadata runs every tick.
///
/// <para>
/// That the resolution holds no load context of a mod is proved by <c>WeatherWaveGateTests</c>, which
/// unloads a mod that has run.
/// </para>
/// </summary>
public sealed class LoadTimeTickRateTests
{
    /// <summary>
    /// A second list in the engine would compile, and its values would agree until somebody changed one.
    /// </summary>
    [Fact]
    public void TheRates_AreDeclaredOnce()
        => new[] { typeof(TickRates), typeof(TickScheduler), typeof(ModRegistry), typeof(NativeWorld) }
            .SelectMany(type => type.Assembly.GetTypes())
            .Where(type => type.Name == nameof(TickRates))
            .Should().Equal(typeof(TickRates));

    // ---- Normalisation: what the builder computes ----

    [Fact]
    public void SystemWithoutTickRate_ResolvesToRealtime()
    {
        SystemMetadata meta = BuildCoreMetadataFor(new NoRateSystem());

        meta.TicksPerUpdate.Should().Be(TickRates.REALTIME,
            "a system that declares no cadence runs every tick");
    }

    [Fact]
    public void SystemDeclaringZero_ResolvesToRealtime_NotADivideByZero()
    {
        SystemMetadata meta = BuildCoreMetadataFor(new ZeroRateSystem());

        meta.TicksPerUpdate.Should().Be(TickRates.REALTIME,
            "[TickRate] does not validate its argument, so 0 is constructible; normalising it " +
            "here is what keeps the scheduler's `_currentTick % ticksPerUpdate` total");
    }

    [Fact]
    public void SystemDeclaringNegative_ResolvesToRealtime()
    {
        SystemMetadata meta = BuildCoreMetadataFor(new NegativeRateSystem());

        meta.TicksPerUpdate.Should().Be(TickRates.REALTIME,
            "a non-positive rate is meaningless as a cadence and falls back to every tick");
    }

    [Fact]
    public void SystemDeclaringARate_CarriesItVerbatim()
    {
        SystemMetadata meta = BuildCoreMetadataFor(new SlowRateSystem());

        meta.TicksPerUpdate.Should().Be(TickRates.SLOW,
            "a positive declared rate passes through untouched");
    }

    // ---- Adapter forwarding ----

    [Fact]
    public void AdapterWrappedSdkSystem_ForwardsItsInnerRate_NotTheBridgePlaceholder()
    {
        var registry = new ModRegistry();
        registry.SetCoreSystems(Array.Empty<SystemBase>());
        registry.SetTickSource(() => 0L);
        registry.RegisterSystem("test.mod", typeof(NormalRateSdkSystem));

        IReadOnlyDictionary<SystemBase, SystemMetadata> metadata =
            SystemMetadataBuilder.Build(registry);
        SystemBase adapter = registry.GetAllSystems()
            .Single(r => r.Origin == SystemOrigin.Mod).Instance;

        adapter.GetType().Name.Should().StartWith("SystemAdapter",
            "precondition: an ISimulationSystem is registered through the generic adapter");

        metadata[adapter].TicksPerUpdate.Should().Be(TickRates.NORMAL,
            "the adapter carries [TickRate(REALTIME)] of its own purely as a DFK013 bridge " +
            "placeholder; the effective cadence is the WRAPPED system's, forwarded through the " +
            "TickRateDeclaration hook. Resolving at load time must not quietly start reading the " +
            "adapter's placeholder instead");
    }

    // ---- Fall-through: the documented empty-table path ----

    [Fact]
    public void SystemAbsentFromTheMetadataTable_RunsEveryTick()
    {
        var system = new CountingSystem();
        var graph = new DependencyGraph();
        graph.AddSystem(system);
        graph.Build();

        using var world = new NativeWorld();
        var ticks = new TickScheduler();
        ParallelSystemScheduler scheduler = SchedulerTestFixture.BuildIsolated(
            graph.GetPhases(), ticks, world);

        for (int i = 0; i < 5; i++)
            scheduler.ExecuteTick(1f / 30f);

        system.Updates.Should().Be(5,
            "ParallelSystemScheduler documents that systems absent from the metadata table fall " +
            "through to Core/null defaults, which covers the scheduler tests that pass an empty " +
            "table. The cadence half of that fall-through is REALTIME, so such a system runs on " +
            "every tick");
    }

    // ---- helpers ----

    private static SystemMetadata BuildCoreMetadataFor(SystemBase system)
    {
        var registry = new ModRegistry();
        registry.SetCoreSystems(new[] { system });
        return SystemMetadataBuilder.Build(registry)[system];
    }

    // Core-origin systems: registered through SetCoreSystems, which applies no
    // [TickRate] validation gate (that gate guards the MOD registration path), so
    // the rate-less and malformed-rate cases are reachable here and nowhere else.

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    private sealed class NoRateSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(0)]
    private sealed class ZeroRateSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(-4)]
    private sealed class NegativeRateSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.SLOW)]
    private sealed class SlowRateSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class CountingSystem : SystemBase
    {
        public int Updates { get; private set; }

        public override void Update(float delta) => Updates++;
    }
}

/// <summary>
/// SDK system used by the adapter-forwarding pin. Public and top-level because
/// <c>ModRegistry.RegisterSystem</c> constructs it reflectively.
/// </summary>
[SystemAccess(reads: new Type[0], writes: new Type[0])]
[TickRate(TickRates.NORMAL)]
public sealed class NormalRateSdkSystem : ISimulationSystem
{
    public void Initialize(ISystemContext context) { }

    public void Tick(ISystemContext context) { }

    public void OnDispose() { }
}
