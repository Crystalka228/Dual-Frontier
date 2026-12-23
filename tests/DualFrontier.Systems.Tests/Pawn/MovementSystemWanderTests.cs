using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Components.Pawn;
using DualFrontier.Components.Shared;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Math;
using DualFrontier.Contracts.Services;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Randomness;
using DualFrontier.Core.Scheduling;
using DualFrontier.Systems.Pawn;
using DualFrontier.Systems.Tests.Fixtures;
using Xunit;

namespace DualFrontier.Systems.Tests.Pawn;

public sealed class MovementSystemWanderTests
{
    private const int PawnCount = 8;

    [Fact]
    public void A_pawns_wander_target_does_not_depend_on_the_order_pawns_are_visited()
    {
        var forward = Enumerable.Range(0, PawnCount).ToArray();
        var backward = forward.Reverse().ToArray();

        using var first = new Colony(forward);
        using var second = new Colony(backward);

        first.VisitOrder().Should().NotEqual(second.VisitOrder(),
            "the two worlds must really be walked in different orders, or the test proves nothing");

        second.TickAndReadTargets().Should().BeEquivalentTo(first.TickAndReadTargets());
    }

    [Fact]
    public void A_pawn_draws_a_new_target_on_a_later_tick()
    {
        using var colony = new Colony(Enumerable.Range(0, PawnCount).ToArray());

        Dictionary<int, GridVector> earlier = colony.TickAndReadTargets();
        Dictionary<int, GridVector> later = colony.TickAndReadTargets();

        later.Should().NotBeEquivalentTo(earlier);
    }

    [Fact]
    public void The_world_seed_decides_where_pawns_wander()
    {
        var order = Enumerable.Range(0, PawnCount).ToArray();
        using var first = new Colony(order, worldSeed: 1);
        using var same = new Colony(order, worldSeed: 1);
        using var other = new Colony(order, worldSeed: 2);

        Dictionary<int, GridVector> targets = first.TickAndReadTargets();

        targets.Values.Should().OnlyHaveUniqueItems("each pawn draws for itself");
        targets.Should().BeEquivalentTo(first.DrawTargets(worldSeed: 1, tick: 0));
        same.TickAndReadTargets().Should().BeEquivalentTo(targets);
        other.TickAndReadTargets().Should().NotBeEquivalentTo(targets);
    }

    /// <summary>
    /// Pawns that stand on distinct tiles, ticked by the real scheduler. The
    /// pathfinding stub refuses every path, so each tick asks every pawn for a
    /// fresh target and nobody moves; the stub records what was asked.
    /// </summary>
    private sealed class Colony : IDisposable
    {
        private readonly NativeWorldTestFixture _world = new();
        private readonly RecordingPathfinding _pathfinding = new();
        private readonly ParallelSystemScheduler _scheduler;
        private readonly EntityId[] _pawns;

        /// <param name="movementOrder">
        /// The order in which the pawns receive their movement component, which
        /// is the order the span walks them.
        /// </param>
        /// <param name="worldSeed">
        /// When given, the services are keyed by this seed and the scheduler's
        /// tick, as a session's are; otherwise they are built with no arguments.
        /// </param>
        public Colony(int[] movementOrder, int? worldSeed = null)
        {
            NativeWorld native = _world.NativeWorld;
            _pawns = new EntityId[movementOrder.Length];
            for (int i = 0; i < _pawns.Length; i++)
            {
                _pawns[i] = native.CreateEntity();
                native.AddComponent(_pawns[i], new PositionComponent { Position = Home(i) });
            }
            foreach (int i in movementOrder)
                native.AddComponent(_pawns[i], new MovementComponent());

            var system = new MovementSystem(_pathfinding);
            var ticks = new TickScheduler();
            IGameServices services = worldSeed is { } seed
                ? new GameServices(seed, () => ticks.CurrentTick)
                : _world.Services;
            _scheduler = new ParallelSystemScheduler(
                new[] { new SystemPhase(new SystemBase[] { system }) },
                ticks,
                new Dictionary<SystemBase, SystemMetadata>(),
                new NullModFaultSink(),
                native,
                services);
        }

        public int[] VisitOrder()
        {
            using SpanLease<MovementComponent> moves = _world.NativeWorld.AcquireSpan<MovementComponent>();
            return moves.Indices.ToArray();
        }

        public Dictionary<int, GridVector> TickAndReadTargets()
        {
            _pathfinding.Targets.Clear();
            _scheduler.ExecuteTick(1f / 30f);
            var targets = new Dictionary<int, GridVector>();
            for (int i = 0; i < _pawns.Length; i++)
                targets[_pawns[i].Index] = _pathfinding.Targets[Home(i)];
            return targets;
        }

        /// <summary>
        /// The targets as the random service gives them: X and then Y from the one stream that the
        /// system's type and the pawn name. Two streams would give every pawn an X equal to its Y.
        /// </summary>
        public Dictionary<int, GridVector> DrawTargets(int worldSeed, long tick)
        {
            const int mapSize = 200;
            var random = new RandomService(worldSeed, () => tick);
            var targets = new Dictionary<int, GridVector>();
            foreach (EntityId pawn in _pawns)
            {
                RandomStream stream = random.Stream(typeof(MovementSystem), pawn);
                int x = stream.NextInt(0, mapSize);
                int y = stream.NextInt(0, mapSize);
                targets[pawn.Index] = new GridVector(x, y);
            }
            return targets;
        }

        public void Dispose() => _world.Dispose();

        private static GridVector Home(int i) => new(i, 0);
    }

    private sealed class RecordingPathfinding : IPathfindingService
    {
        public Dictionary<GridVector, GridVector> Targets { get; } = new();

        public bool TryFindPath(GridVector from, GridVector to, out IReadOnlyList<GridVector> path)
        {
            Targets[from] = to;
            path = Array.Empty<GridVector>();
            return false;
        }
    }
}
