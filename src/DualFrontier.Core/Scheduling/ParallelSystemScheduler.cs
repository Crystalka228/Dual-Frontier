using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Modding;

namespace DualFrontier.Core.Scheduling;

/// <summary>
/// Runs the phases of the dependency graph in order. Inside a phase the systems run in parallel;
/// <c>Parallel.ForEach</c> returns when all of them have finished, and that is the barrier between
/// phases (THREADING, the managed dispatch facade). The degree of parallelism leaves two cores for
/// the render thread and the operating system.
///
/// <para>
/// A throw from <c>Update</c> follows the origin of the system (CONCURRENCY_AND_MEMORY_MODEL
/// section 7, fault policy). A mod's fault is reported and its mod enters the
/// <see cref="ModQuarantine"/>, so the phase completes and later ticks skip that mod. A core fault
/// is rethrown and ends the process.
/// </para>
///
/// <para>
/// The scheduler is itself the <see cref="IModFaultSink"/> of every context it builds. An event
/// handler runs under the context it subscribed in, so a fault that the bus contains arrives here
/// as well and skips its mod like a fault in <c>Update</c>.
/// </para>
/// </summary>
internal sealed class ParallelSystemScheduler : IModFaultSink
{
    private readonly TickScheduler _ticks;
    private readonly IModFaultSink _faultSink;
    private readonly IGameServices? _services;
    private readonly NativeWorld _nativeWorld;
    private readonly IManagedStorageResolver? _managedStorageResolver;
    private readonly ParallelOptions _parallelOptions;

    // Outlives Rebuild: a mod that faulted before a rebuild stays skipped until the pipeline
    // releases it.
    private readonly ModQuarantine _quarantine = new();

    private InstalledGraph _graph;

    /// <summary>
    /// Called when a mod is quarantined, with its id and the tick. It runs on the thread of the
    /// fault, inside a parallel phase or an event delivery, so the handler must be thread-safe.
    /// </summary>
    internal Action<string, long>? OnModQuarantined { get; set; }

    /// <summary>
    /// Creates a scheduler and initializes every system of <paramref name="phases"/>. Execution
    /// contexts are built here and at <see cref="Rebuild"/>, so a tick does no reflection.
    /// </summary>
    /// <param name="phases">Phases in execution order, from <see cref="DependencyGraph"/>.</param>
    /// <param name="ticks">Tick clock that decides which systems are due.</param>
    /// <param name="systemMetadata">Owner and cadence of each system. A system that is absent counts as core and runs on every tick.</param>
    /// <param name="faultSink">Receives the faults of mod systems.</param>
    /// <param name="nativeWorld">World the systems act upon.</param>
    /// <param name="services">Domain buses behind <c>SystemBase.Services</c>; null when no system uses them.</param>
    /// <param name="managedStorageResolver">Resolves <c>SystemBase.ManagedStore&lt;T&gt;()</c>; without it that call returns null.</param>
    public ParallelSystemScheduler(
        IReadOnlyList<SystemPhase> phases,
        TickScheduler ticks,
        IReadOnlyDictionary<SystemBase, SystemMetadata> systemMetadata,
        IModFaultSink faultSink,
        NativeWorld nativeWorld,
        IGameServices? services = null,
        IManagedStorageResolver? managedStorageResolver = null)
    {
        if (phases is null) throw new ArgumentNullException(nameof(phases));
        if (systemMetadata is null) throw new ArgumentNullException(nameof(systemMetadata));
        _ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
        _faultSink = faultSink ?? throw new ArgumentNullException(nameof(faultSink));
        _nativeWorld = nativeWorld ?? throw new ArgumentNullException(nameof(nativeWorld));
        _services = services;
        _managedStorageResolver = managedStorageResolver;
        _parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = System.Math.Max(1, Environment.ProcessorCount - 2),
        };

        _graph = Prepare(phases, systemMetadata);
    }

    /// <summary>
    /// The phases together with the per-system tables built for them. One object, so that a
    /// rebuild publishes all of it at once and a caller can keep the old one to go back to.
    /// </summary>
    internal sealed class InstalledGraph
    {
        internal InstalledGraph(
            IReadOnlyList<SystemPhase> phases,
            IReadOnlyDictionary<SystemBase, SystemMetadata> metadata,
            Dictionary<SystemBase, SystemExecutionContext> contexts)
        {
            Phases = phases;
            Metadata = metadata;
            Contexts = contexts;
        }

        internal IReadOnlyList<SystemPhase> Phases { get; }
        internal IReadOnlyDictionary<SystemBase, SystemMetadata> Metadata { get; }
        internal Dictionary<SystemBase, SystemExecutionContext> Contexts { get; }
    }

    /// <summary>Builds a graph and initializes its systems, without installing it.</summary>
    private InstalledGraph Prepare(
        IReadOnlyList<SystemPhase> phases,
        IReadOnlyDictionary<SystemBase, SystemMetadata> metadata)
    {
        var contexts = new Dictionary<SystemBase, SystemExecutionContext>();
        foreach (SystemPhase phase in phases)
        {
            foreach (SystemBase system in phase.Systems)
            {
                if (!contexts.ContainsKey(system))
                    contexts[system] = BuildContext(system, metadata);
            }
        }

        var graph = new InstalledGraph(phases, metadata, contexts);
        InitializeAllSystems(graph);
        return graph;
    }

    /// <summary>
    /// Calls <see cref="SystemBase.Initialize"/> on every system with its context pushed, because
    /// systems subscribe to the buses there. A system that was in the previous graph is called
    /// again; <see cref="SystemBase.Initialize"/> itself runs once for each instance.
    /// </summary>
    private static void InitializeAllSystems(InstalledGraph graph)
    {
        foreach (SystemPhase phase in graph.Phases)
        {
            foreach (SystemBase system in phase.Systems)
            {
                SystemExecutionContext.PushContext(graph.Contexts[system]);
                try
                {
                    system.Initialize();
                }
                catch (Exception ex)
                {
                    // The caller sees one exception for a whole graph; only here is the system known.
                    string owner = graph.Metadata.TryGetValue(system, out SystemMetadata? meta) && meta.ModId is not null
                        ? $"mod '{meta.ModId}'"
                        : "core";
                    throw new SystemInitializeException(
                        $"System '{system.GetType()}' ({owner}) threw during Initialize: {ExceptionText.Describe(ex)}",
                        system.ReportedName, meta?.ModId, meta?.ModLoad ?? 0, ex);
                }
                finally
                {
                    SystemExecutionContext.PopContext();
                }
            }
        }
    }

    /// <summary>
    /// Runs the systems of one phase that are due on this tick, waits for them, then delivers the
    /// events queued during the phase. Each handler runs in the context it subscribed under.
    /// </summary>
    public void ExecutePhase(SystemPhase phase, float delta)
    {
        if (phase is null)
            throw new ArgumentNullException(nameof(phase));

        InstalledGraph graph = _graph;
        Parallel.ForEach(phase.Systems, _parallelOptions, system =>
        {
            graph.Metadata.TryGetValue(system, out SystemMetadata? meta);

            if (!_ticks.ShouldRun(meta?.TicksPerUpdate ?? TickRates.REALTIME))
                return;

            if (meta?.ModId is not null && _quarantine.IsQuarantined(meta.ModId))
                return;

            SystemExecutionContext ctx = graph.Contexts[system];
            SystemExecutionContext.PushContext(ctx);
            try
            {
                system.Update(delta);
            }
            catch (Exception ex)
            {
                if (ctx.RouteFault(ex, out _, ModActivity.Update) == FaultDisposition.RethrowCore)
                    throw;
            }
            finally
            {
                SystemExecutionContext.PopContext();
            }
        });

        if (_services is IDeferredFlush flusher)
            flusher.FlushDeferred();
    }

    /// <summary>
    /// Passes the fault on and skips the systems of the mod from the next system start on. A mod that is not
    /// loaded is not skipped: the skip would meet its next load.
    /// </summary>
    bool IModFaultSink.ReportFault(ModFaultReport report)
    {
        if (!_faultSink.ReportFault(report))
            return false;
        if (_quarantine.Quarantine(report.ModId))
            OnModQuarantined?.Invoke(report.ModId, _ticks.CurrentTick);
        return true;
    }

    /// <summary>Lets the systems of a mod run again. The pipeline calls it when a mod is unloaded.</summary>
    internal void ReleaseQuarantine(string modId) => _quarantine.Release(modId);

    /// <summary>
    /// Runs every phase in order, then advances the tick counter. The first call runs tick 0.
    /// </summary>
    public void ExecuteTick(float delta)
    {
        foreach (SystemPhase phase in _graph.Phases)
            ExecutePhase(phase, delta);

        _ticks.Advance();
    }

    /// <summary>
    /// Replaces the graph. The new one is built and its systems are initialized first, so a throw
    /// leaves the old graph installed (MOD_OS_ARCHITECTURE section 8.3, the commit guarantee). The
    /// caller must have paused the simulation.
    /// </summary>
    /// <param name="newPhases">Phases in execution order, from <see cref="DependencyGraph"/>.</param>
    /// <param name="newSystemMetadata">Owner and cadence of each system of the new graph.</param>
    internal void Rebuild(
        IReadOnlyList<SystemPhase> newPhases,
        IReadOnlyDictionary<SystemBase, SystemMetadata> newSystemMetadata)
    {
        if (newPhases is null)
            throw new ArgumentNullException(nameof(newPhases));
        if (newSystemMetadata is null)
            throw new ArgumentNullException(nameof(newSystemMetadata));

        _graph = Prepare(newPhases, newSystemMetadata);
    }

    /// <summary>The installed graph, for a caller that may have to <see cref="Restore"/> it.</summary>
    internal InstalledGraph CurrentGraph => _graph;

    /// <summary>
    /// Installs a graph whose contexts exist and whose systems are initialized: one that was
    /// installed before, or a part of the installed one. It cannot fail.
    /// </summary>
    internal void Restore(InstalledGraph graph)
        => _graph = graph ?? throw new ArgumentNullException(nameof(graph));

    /// <summary>The installed phases.</summary>
    internal IReadOnlyList<SystemPhase> Phases => _graph.Phases;

    /// <summary>
    /// Runs <paramref name="body"/> once with an execution context, outside the graph.
    ///
    /// <para>
    /// This is how a world is seeded. The graph allows one writer for each component type, which
    /// is what makes the parallel phases safe without a lock, so a system that declared what a
    /// seeder writes would collide with every gameplay system that owns one of those types.
    /// </para>
    ///
    /// <para>A throw from <paramref name="body"/> reaches the caller.</para>
    /// </summary>
    /// <param name="name">Names the code in a fault report.</param>
    /// <param name="origin">Decides what a fault does that a handler subscribed by the code has later.</param>
    /// <param name="modId">The owning mod; null for the core.</param>
    /// <param name="body">The code to run.</param>
    /// <param name="modLoad">Which load of the mod the code belongs to.</param>
    /// <param name="stores">Finds the managed stores of that load; null leaves the question to the resolver of the scheduler.</param>
    internal void RunOutsideGraph(
        string name, SystemOrigin origin, string? modId, Action body, int modLoad = 0, IManagedStorageResolver? stores = null)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        if (body is null) throw new ArgumentNullException(nameof(body));

        SystemExecutionContext.PushContext(NewContext(name, origin, modId, modLoad, stores));
        try
        {
            body();
        }
        finally
        {
            SystemExecutionContext.PopContext();
        }
    }

    private SystemExecutionContext BuildContext(
        SystemBase system,
        IReadOnlyDictionary<SystemBase, SystemMetadata> metadata)
    {
        // Through the SystemBase hook, not the type: SystemAdapter<T> forwards the declaration of
        // the system it wraps.
        SystemAccessAttribute? attr = system.AccessDeclaration;
        if (attr is null)
            throw new InvalidOperationException(
                $"System '{system.ReportedName}' is missing [SystemAccess]. " +
                "The scheduler cannot build an execution context without a declaration.");

        SystemOrigin origin = SystemOrigin.Core;
        string? modId = null;
        int modLoad = 0;
        IManagedStorageResolver? stores = null;
        if (metadata.TryGetValue(system, out SystemMetadata? meta))
        {
            origin = meta.Origin;
            modId = meta.ModId;
            modLoad = meta.ModLoad;
            stores = meta.Stores;
        }

        return NewContext(system.ReportedName, origin, modId, modLoad, stores);
    }

    /// <summary>
    /// A context of a mod for its code that no system runs, such as a handler it subscribed while it was
    /// initialized. A fault of that code quarantines the mod like one of its systems.
    /// </summary>
    /// <param name="name">Names the code in a fault report.</param>
    /// <param name="modId">The mod.</param>
    /// <param name="modLoad">Which load of the mod the code belongs to.</param>
    /// <param name="stores">Finds the managed stores of that load; null leaves the question to the resolver of the scheduler.</param>
    internal SystemExecutionContext ContextOfMod(
        string name, string modId, int modLoad = 0, IManagedStorageResolver? stores = null)
        => NewContext(name, SystemOrigin.Mod, modId, modLoad, stores);

    private SystemExecutionContext NewContext(
        string name, SystemOrigin origin, string? modId, int modLoad, IManagedStorageResolver? stores)
        => new(name, origin, modId, this, _nativeWorld, _services, stores ?? _managedStorageResolver, modLoad);
}
