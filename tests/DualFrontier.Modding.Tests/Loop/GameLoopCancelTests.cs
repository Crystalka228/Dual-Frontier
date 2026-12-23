using System;
using System.Collections.Generic;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Loop;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// The stop of intake (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1, S1): a cancel ends the loop
/// after the tick in progress, however far behind the loop is.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class GameLoopCancelTests
{
    [Fact]
    public void ACancelInsideACatchUpBatch_EndsTheLoopAfterThatTick()
    {
        using var world = new NativeWorld();
        var system = new CancellingSystem();
        var graph = new DependencyGraph();
        graph.AddSystem(system);
        graph.Build();
        var ticks = new TickScheduler();
        var loop = new GameLoop(
            SchedulerTestFixture.BuildIsolated(graph.GetPhases(), ticks, world), ticks, new PresentationBridge());
        system.Cancel = () => loop.TryStop(TimeSpan.Zero);

        loop.Start();
        system.Cancelled.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
        loop.TryStop(TimeSpan.FromSeconds(30)).Should().BeTrue();

        system.Runs.Should().Be(2);
    }

    internal struct Marker : IComponent { }

    /// <summary>
    /// The first tick puts the loop as far behind as it can be, so the second one opens a full
    /// catch-up batch, and cancels in it.
    /// </summary>
    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Marker) })]
    internal sealed class CancellingSystem : SystemBase
    {
        public readonly ManualResetEventSlim Cancelled = new();
        public Action Cancel = () => { };
        public int Runs;

        public override void Update(float delta)
        {
            Runs++;
            if (Runs == 1)
            {
                Thread.Sleep(250);
            }
            else if (Runs == 2)
            {
                Cancel();
                Cancelled.Set();
            }
        }
    }
}
