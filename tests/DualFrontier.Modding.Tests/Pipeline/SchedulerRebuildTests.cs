using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
using Xunit;
using TickRates = DualFrontier.Contracts.Attributes.TickRates;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The scheduler installs a graph only after every system in it has initialized. The unload chain
/// depends on this directly: it has no graph to put back.
/// </summary>
public sealed class SchedulerRebuildTests
{
    [Fact]
    public void AThrowingInitialize_LeavesTheOldGraphInstalled_AndNamesTheSystem()
    {
        using var world = new NativeWorld();
        var survivor = new CountingSystem();
        DependencyGraph before = GraphOf(survivor);
        ParallelSystemScheduler scheduler =
            SchedulerTestFixture.BuildIsolated(before.GetPhases(), new TickScheduler(), world);
        var failing = new FailingSystem();
        var metadata = new Dictionary<SystemBase, SystemMetadata>
        {
            [failing] = new(SystemOrigin.Mod, "tests.failing", 1),
        };

        Action rebuild = () => scheduler.Rebuild(GraphOf(survivor, failing).GetPhases(), metadata);

        rebuild.Should().Throw<InvalidOperationException>()
            .WithMessage("*FailingSystem*tests.failing*deliberate*")
            .WithInnerException<NotSupportedException>();
        scheduler.Phases.Should().BeSameAs(before.GetPhases());
        scheduler.ExecuteTick(0f);
        survivor.Updates.Should().Be(1);
    }

    private static DependencyGraph GraphOf(params SystemBase[] systems)
    {
        var graph = new DependencyGraph();
        foreach (SystemBase system in systems)
            graph.AddSystem(system);
        graph.Build();
        return graph;
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    internal sealed class CountingSystem : SystemBase
    {
        public int Updates;
        public override void Update(float delta) => Updates++;
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    internal sealed class FailingSystem : SystemBase
    {
        protected override void OnInitialize() => throw new NotSupportedException("deliberate failure");
        public override void Update(float delta) { }
    }
}
