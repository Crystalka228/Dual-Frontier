using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Core.Tests.Scheduling;

/// <summary>
/// <c>SystemBase.Initialize</c> runs once for each instance. The scheduler calls it at every rebuild of the
/// graph, and a change of the mod set is one, so a system that stays would otherwise subscribe again. The guard
/// must not go too far either: a system that enters at a rebuild has to be initialized.
///
/// No process-wide native state is touched, so the class need not join the SharedNativeSingleton
/// collection (TESTING_STRATEGY section 2.8).
/// </summary>
public sealed class SystemInitializeOnceTests : IDisposable
{
    private readonly NativeWorld _nw = new();

    public SystemInitializeOnceTests() => SystemExecutionContext.PopContext();

    public void Dispose()
    {
        SystemExecutionContext.PopContext();
        _nw.Dispose();
    }

    [Fact]
    public void Rebuild_DoesNotReInitialiseASystemThatSurvivesTheGraph()
    {
        var survivor = new CountingInitSystem();
        ParallelSystemScheduler scheduler = BuildScheduler(survivor);

        survivor.Initialised.Should().Be(1, "the scheduler constructor initialises the graph once");

        // The shape ModIntegrationPipeline.Apply produces: a fresh graph that still contains the
        // same instance, handed to Rebuild.
        scheduler.Rebuild(GraphOf(survivor).GetPhases(), new Dictionary<SystemBase, SystemMetadata>());

        survivor.Initialised.Should().Be(1,
            "SystemBase.Initialize latches per instance, so a system that survives a rebuild is " +
            "not initialised again — otherwise every mod-set change would re-run OnInitialize, " +
            "duplicating subscriptions and any other setup work");
    }

    [Fact]
    public void Rebuild_StillInitialisesASystemEnteringTheGraphForTheFirstTime()
    {
        var incumbent = new CountingInitSystem();
        ParallelSystemScheduler scheduler = BuildScheduler(incumbent);

        var newcomer = new OtherCountingInitSystem();
        var graph = new DependencyGraph();
        graph.AddSystem(incumbent);
        graph.AddSystem(newcomer);
        graph.Build();

        scheduler.Rebuild(graph.GetPhases(), new Dictionary<SystemBase, SystemMetadata>());

        newcomer.Initialised.Should().Be(1,
            "the guard is per-instance, not a blanket suppression: a system joining the graph at " +
            "a rebuild — which is exactly what loading a mod does — must still be initialised");
        incumbent.Initialised.Should().Be(1, "and the incumbent is still not re-initialised");
    }

    // ── Fixtures ─────────────────────────────────────────────────────────────

    private ParallelSystemScheduler BuildScheduler(SystemBase system)
        => new(
            GraphOf(system).GetPhases(),
            new TickScheduler(),
            new Dictionary<SystemBase, SystemMetadata>(),
            new NullFaultSink(),
            _nw,
            new GameServices());

    private static DependencyGraph GraphOf(SystemBase system)
    {
        var graph = new DependencyGraph();
        graph.AddSystem(system);
        graph.Build();
        return graph;
    }

    private sealed class NullFaultSink : IModFaultSink
    {
        public bool ReportFault(ModFaultReport report) => true;
    }

    public struct InitMarker : IComponent { }
    public struct OtherInitMarker : IComponent { }

    /// <summary>
    /// Counts invocations directly rather than subscribing to a bus. A subscription would be
    /// de-duplicated by <c>DomainEventBus</c> and would therefore pass even with the guard
    /// removed — the counter is what makes the deliberate break observable.
    /// </summary>
    [SystemAccess(reads: new Type[0], writes: new[] { typeof(InitMarker) })]
    internal sealed class CountingInitSystem : SystemBase
    {
        public int Initialised;

        protected override void OnInitialize() => Initialised++;

        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(OtherInitMarker) })]
    internal sealed class OtherCountingInitSystem : SystemBase
    {
        public int Initialised;

        protected override void OnInitialize() => Initialised++;

        public override void Update(float delta) { }
    }
}
