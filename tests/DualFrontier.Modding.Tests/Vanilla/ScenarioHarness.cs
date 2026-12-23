using System;
using System.Collections.Generic;
using System.IO;
using DualFrontier.Components.Items;
using DualFrontier.Components.Pawn;
using DualFrontier.Components.Shared;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Math;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Sharing;

namespace DualFrontier.Modding.Tests.Vanilla;

/// <summary>
/// Loads the vanilla scenario mod as an installation would, over a scenario the test chooses. The core
/// system set is empty, as in the composer: every system that runs here was registered by the mod.
/// </summary>
internal sealed class ScenarioHarness : IDisposable
{
    /// <summary>The deployed scenario mod, as the pipeline takes it: a directory path.</summary>
    internal static string ScenarioPath => TestModPaths.Of("DualFrontier.Mod.Vanilla.Scenario");

    private readonly ApplyHarness _engine;

    internal ScenarioHarness(ScenarioConfig scenario)
        => _engine = new ApplyHarness(new ApplyHarnessOptions { Scenario = scenario });

    internal NativeWorld World => _engine.World;
    internal ModRegistry Registry => _engine.Registry;
    internal TickScheduler Ticks => _engine.Ticks;
    internal ParallelSystemScheduler Scheduler => _engine.Scheduler;
    internal ModIntegrationPipeline Pipeline => _engine.Pipeline;
    internal GameServices Services => _engine.Services;
    internal RecordingPresentationSink Sink => _engine.Sink;

    internal PipelineResult Apply() => _engine.Apply(ScenarioPath);

    /// <summary>Every entity carrying <typeparamref name="T"/>.</summary>
    internal static List<EntityId> Ids<T>(NativeWorld world) where T : unmanaged, IComponent
    {
        var ids = new List<EntityId>();
        using SpanLease<T> lease = world.AcquireSpan<T>();
        ReadOnlySpan<int> indices = lease.Indices;
        ReadOnlySpan<int> versions = lease.Versions;
        for (int i = 0; i < lease.Count; i++)
            ids.Add(new EntityId(indices[i], versions[indices[i]]));
        return ids;
    }

    /// <summary>The tiles occupied by every entity carrying <typeparamref name="T"/>.</summary>
    internal static List<GridVector> TilesOf<T>(NativeWorld world) where T : unmanaged, IComponent
    {
        var tiles = new List<GridVector>();
        foreach (EntityId id in Ids<T>(world))
        {
            if (world.TryGetComponent(id, out PositionComponent p))
                tiles.Add(p.Position);
        }
        return tiles;
    }

    /// <summary>Every starting entity: colonists first, then each item kind in seeding order.</summary>
    internal static List<EntityId> AllStartingEntities(NativeWorld world)
    {
        var ids = new List<EntityId>();
        ids.AddRange(Ids<IdentityComponent>(world));
        ids.AddRange(Ids<ConsumableComponent>(world));
        ids.AddRange(Ids<WaterSourceComponent>(world));
        ids.AddRange(Ids<BedComponent>(world));
        ids.AddRange(Ids<DecorativeAuraComponent>(world));
        return ids;
    }

    /// <summary>
    /// The tiles that the obstacle scatter of the scenario marks impassable, computed from the same seed and
    /// count as in the mod. The grid belongs to the mod and a test cannot reach it.
    /// </summary>
    internal static HashSet<GridVector> ObstacleTiles(ScenarioConfig scenario)
    {
        var rng = new Random(scenario.ObstacleSeed);
        var blocked = new HashSet<GridVector>();
        for (int i = 0; i < scenario.ObstacleCount; i++)
        {
            int x = rng.Next(0, scenario.MapWidth);
            int y = rng.Next(0, scenario.MapHeight);
            blocked.Add(new GridVector(x, y));
        }
        return blocked;
    }

    /// <summary>A stable ordering, so two runs can be compared element by element.</summary>
    internal static List<GridVector> Sorted(IEnumerable<GridVector> tiles)
    {
        var copy = new List<GridVector>(tiles);
        copy.Sort((a, b) => a.Y != b.Y ? a.Y - b.Y : a.X - b.X);
        return copy;
    }

    public void Dispose() => _engine.Dispose();
}
