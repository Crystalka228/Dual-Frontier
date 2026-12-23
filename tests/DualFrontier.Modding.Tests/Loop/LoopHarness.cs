using System;
using System.Collections.Generic;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bridge.Commands;
using DualFrontier.Application.Loop;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>A real loop over one system whose update is a delegate of the test.</summary>
internal sealed class LoopHarness : IDisposable
{
    /// <summary>Long enough for a loaded machine; a test that gets its answer never waits for it.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly NativeWorld _world = new();

    internal LoopHarness()
    {
        System = new ProbeSystem();
        var graph = new DependencyGraph();
        graph.AddSystem(System);
        graph.Build();
        var ticks = new TickScheduler();
        Loop = new GameLoop(
            SchedulerTestFixture.BuildIsolated(graph.GetPhases(), ticks, _world), ticks, Bridge);
    }

    internal GameLoop Loop { get; }
    internal ProbeSystem System { get; }
    internal PresentationBridge Bridge { get; } = new();

    /// <summary>Starts the loop at tick 0 with the hold of the bridge taken.</summary>
    internal void StartPaused()
    {
        SimulationWork<SimulationState> pause = Loop.Post(Loop.PauseForBridge);
        Loop.Start();
        Answer(pause);
    }

    /// <summary>Posts work and waits for its answer.</summary>
    internal T Ask<T>(Func<T> body) => Answer(Loop.Post(body));

    internal static T Answer<T>(SimulationWork<T> work)
    {
        ((IAsyncResult)work.Completion).AsyncWaitHandle.WaitOne(Patience).Should().BeTrue("the sender must get an answer");
        return work.Completion.GetAwaiter().GetResult();
    }

    /// <summary>The numbers of the ticks the presentation tier has been told of and has not read.</summary>
    internal List<int> DrainTicks()
    {
        var ticks = new List<int>();
        Bridge.DrainCommands(command =>
        {
            if (command is TickAdvancedCommand advanced)
                ticks.Add(advanced.Tick);
        });
        return ticks;
    }

    public void Dispose()
    {
        Loop.TryStop(Patience).Should().BeTrue("no test may leave a simulation thread behind");
        _world.Dispose();
    }

    internal struct Marker : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(Marker) })]
    internal sealed class ProbeSystem : SystemBase
    {
        private int _runs;

        /// <summary>Called in each update with its number, counted from 1.</summary>
        internal Action<int> OnUpdate { get; set; } = _ => { };

        internal int Runs => Volatile.Read(ref _runs);

        /// <summary>True while an update runs.</summary>
        internal bool InTick { get; private set; }

        public override void Update(float delta)
        {
            InTick = true;
            OnUpdate(Interlocked.Increment(ref _runs));
            InTick = false;
        }
    }
}
