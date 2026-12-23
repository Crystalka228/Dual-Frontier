using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using DualFrontier.Application.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.Marshalling;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Application.Loop;

/// <summary>An active mod.</summary>
/// <param name="Id">The id of its manifest.</param>
/// <param name="Version">The version of its manifest.</param>
/// <param name="FirstFault">The first fault since it was loaded; null when it is healthy.</param>
internal sealed record ModStatus(string Id, string Version, string? FirstFault);

/// <summary>A scheduled system.</summary>
/// <param name="Name">The full name of its type. For a system written against the SDK that is the type of the mod and not its adapter.</param>
/// <param name="Phase">The phase it runs in, counted from 0 in execution order.</param>
/// <param name="Owner"><c>kernel</c>, or <c>mod.</c> and the id of the mod (MOD_OS_ARCHITECTURE section 3.3, owner strings).</param>
internal sealed record SystemStatus(string Name, int Phase, string Owner);

/// <summary>
/// What a running session looks like from outside, for a development tool. It changes nothing.
///
/// <para>
/// Every member but <see cref="TryGetWorld"/> may be read from any thread, also while a tick runs, and
/// answers with values that hold no reference into a mod. The answers are snapshots of a moment each
/// and need not fit together.
/// </para>
/// </summary>
internal sealed class EngineProbe
{
    private readonly EngineSession _session;
    private readonly NativeWorld _world;
    private readonly GameLoop _loop;
    private readonly ParallelSystemScheduler _scheduler;
    private readonly ModIntegrationPipeline _pipeline;
    private readonly ModFaultHandler _faultHandler;

    // The pipeline changes its list on the main thread without a lock, so other threads read this copy.
    private volatile ModStatus[] _activeMods = Array.Empty<ModStatus>();

    internal EngineProbe(
        EngineSession session,
        NativeWorld world,
        GameLoop loop,
        ParallelSystemScheduler scheduler,
        ModIntegrationPipeline pipeline,
        ModFaultHandler faultHandler)
    {
        _session = session;
        _world = world;
        _loop = loop;
        _scheduler = scheduler;
        _pipeline = pipeline;
        _faultHandler = faultHandler;
        RefreshMods();
    }

    /// <summary>
    /// Ticks finished since the start. Off the simulation thread it can lag behind; the exact number
    /// is in <see cref="GameLoop.ReadState"/>.
    /// </summary>
    public long Tick => _loop.Tick;

    /// <summary>Who holds the pause. A tick in progress can still be running.</summary>
    public PauseOwners PauseOwners => _loop.PauseOwners;

    /// <summary>The health of the session with its reasons.</summary>
    public EngineHealth Health => _session.Health;

    /// <summary>
    /// The active regular mods in load order. A shared mod is not listed: it holds types and runs no
    /// code. While mods are edited the list can be older than the last step of the edit.
    /// </summary>
    public IReadOnlyList<ModStatus> ReadMods()
    {
        ModStatus[] active = _activeMods;
        var result = new ModStatus[active.Length];
        for (int i = 0; i < active.Length; i++)
            result[i] = active[i] with { FirstFault = _faultHandler.GetFault(active[i].Id)?.FirstMessage };
        return result;
    }

    /// <summary>The systems of the installed graph, phase by phase.</summary>
    public IReadOnlyList<SystemStatus> ReadSystems()
    {
        // One read of the reference: the graph is replaced as a whole and never changed.
        ParallelSystemScheduler.InstalledGraph graph = _scheduler.CurrentGraph;
        var result = new List<SystemStatus>();
        for (int phase = 0; phase < graph.Phases.Count; phase++)
        {
            foreach (SystemBase system in graph.Phases[phase].Systems)
            {
                string? modId = graph.Metadata.TryGetValue(system, out SystemMetadata? meta) ? meta.ModId : null;
                result.Add(new SystemStatus(
                    NameOf(system), phase, modId is null ? ComponentTypeRegistry.KernelOwner : "mod." + modId));
            }
        }
        return result;
    }

    /// <summary>
    /// The world, whose <see cref="NativeWorld.Registry"/> knows the component types. Only work
    /// posted to the loop may ask, and it throws elsewhere. False while the engine holds the pause:
    /// mods are edited then, and the main thread owns the world.
    ///
    /// <para>
    /// KEEP NOTHING. The world is lent for the running work item: neither it nor a span may be used
    /// after the item has returned. The registry gives out <see cref="Type"/> objects of mods. One that is
    /// kept, in a field, a cache or a captured variable, holds the load context of its mod for ever and
    /// the mod can no longer be unloaded. Turn it into names and numbers before the item returns.
    /// </para>
    /// </summary>
    public bool TryGetWorld([NotNullWhen(true)] out NativeWorld? world)
    {
        _loop.RequireTurn();
        world = (_loop.PauseOwners & PauseOwners.Engine) == 0 ? _world : null;
        return world is not null;
    }

    /// <summary>Copies the active mods anew. For the main thread, on which the mod set changes.</summary>
    internal void RefreshMods()
    {
        IReadOnlyList<ActiveModInfo> active = _pipeline.GetActiveMods();
        var copy = new ModStatus[active.Count];
        for (int i = 0; i < copy.Length; i++)
            copy[i] = new ModStatus(active[i].ModId, active[i].Manifest.Version, FirstFault: null);
        _activeMods = copy;
    }

    private static string NameOf(SystemBase system)
    {
        Type type = system.GetType();
        if (type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(SystemAdapter<>))
            type = type.GetGenericArguments()[0];
        return type.FullName ?? type.Name;
    }
}
