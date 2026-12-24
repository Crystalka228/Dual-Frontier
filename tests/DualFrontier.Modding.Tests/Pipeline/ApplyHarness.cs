using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A mod pipeline wired as <c>EngineComposer</c> wires it, and the only place where the tests build one:
/// a world with a component registry, which the pipeline fills; one set of buses for the scheduler and
/// the pipeline, because a queued event is delivered through those of the scheduler; one fault handler
/// for both and for the loader; one tick source. The world lives until the harness is disposed. A mod
/// is either a deployed directory or an in-memory <see cref="IMod"/>, and one of memory can have a new version.
///
/// <para>
/// The native system graph and the wake registry are left alone. They are one for the process, and a
/// test that changes them must not run beside another (TESTING_STRATEGY section 2.8, shared native
/// singletons).
/// </para>
/// </summary>
internal sealed class ApplyHarness : IDisposable
{
    internal NativeWorld World { get; }
    internal TickScheduler Ticks { get; } = new();
    internal ModLoader Loader { get; } = new();
    internal ModRegistry Registry { get; } = new();
    internal IModContractStore Contracts { get; }
    internal GameServices Services { get; }
    internal ModFaultHandler Faults { get; } = new();
    internal RecordingPresentationSink Sink { get; } = new();
    internal ParallelSystemScheduler Scheduler { get; }
    internal ModIntegrationPipeline Pipeline { get; }

    internal ApplyHarness(params SystemBase[] coreSystems)
        : this(new ApplyHarnessOptions(), coreSystems)
    {
    }

    internal ApplyHarness(ApplyHarnessOptions options, params SystemBase[] coreSystems)
    {
        World = DualFrontier.Core.Interop.Bootstrap.Run(useRegistry: true);
        Contracts = options.RevokingContractsFails ? new ThrowingRevokeAllContractStore() : new ModContractStore();
        Services = new GameServices(options.Scenario?.WorldSeed ?? 0, () => Ticks.CurrentTick);

        Registry.SetTickSource(() => Ticks.CurrentTick);
        Registry.SetPresentationSink(Sink);
        Registry.SetScenario(options.Scenario);
        Registry.SetCoreSystems(coreSystems);
        Loader.SetFaultHandler(Faults);

        var graph = new DependencyGraph();
        foreach (SystemBase system in coreSystems)
            graph.AddSystem(system);
        graph.Build();

        Scheduler = new ParallelSystemScheduler(
            graph.GetPhases(), Ticks, SystemMetadataBuilder.Build(Registry), Faults, World,
            Services, Registry);
        Pipeline = new ModIntegrationPipeline(
            Loader, Registry, new ContractValidator(), Contracts, Services, Scheduler, Faults,
            World.Registry);
    }

    /// <summary>Makes an in-memory mod loadable and returns the path that names it.</summary>
    internal string Add(
        string modId,
        Action<IModApi> initialize,
        IReadOnlyList<Type>? declaredSystems = null,
        ModManifest? manifest = null,
        Action? unload = null)
        => AddTo(Loader, modId, initialize, declaredSystems, manifest, unload);

    /// <summary>The same for a mod that the test has written as a class.</summary>
    internal string Add(
        string modId,
        IMod instance,
        IReadOnlyList<Type>? declaredSystems = null,
        ModManifest? manifest = null)
        => AddTo(Loader, modId, instance, declaredSystems, manifest);

    /// <summary>The same for a loader that belongs to someone else.</summary>
    internal static string AddTo(
        ModLoader loader,
        string modId,
        Action<IModApi> initialize,
        IReadOnlyList<Type>? declaredSystems = null,
        ModManifest? manifest = null,
        Action? unload = null)
        => AddTo(loader, modId, new ScriptedMod(initialize, unload), declaredSystems, manifest);

    private static string AddTo(
        ModLoader loader,
        string modId,
        IMod instance,
        IReadOnlyList<Type>? declaredSystems,
        ModManifest? manifest)
    {
        loader.RegisterLoaded(Loaded(modId, instance, declaredSystems, manifest));
        return modId;
    }

    /// <summary>
    /// Makes another version of a loaded in-memory mod loadable, beside the one that is loaded, and returns the path
    /// that names it.
    /// </summary>
    internal string AddVersion(
        string modId,
        Action<IModApi> initialize,
        IReadOnlyList<Type>? declaredSystems = null,
        ModManifest? manifest = null,
        Action? unload = null)
    {
        Loader.RegisterCandidate(Loaded(modId, new ScriptedMod(initialize, unload), declaredSystems, manifest));
        return modId;
    }

    private static LoadedMod Loaded(
        string modId, IMod instance, IReadOnlyList<Type>? declaredSystems, ModManifest? manifest)
        => new(
            modId, manifest ?? new ModManifest { Id = modId, Name = modId, Version = "1.0.0" }, instance,
            new ModLoadContext(modId), declaredSystems ?? Array.Empty<Type>());

    internal PipelineResult Apply(params string[] paths) => Pipeline.Apply(paths);

    /// <summary>Applies a change with which mods leave, as the menu does.</summary>
    internal PipelineResult Exchange(IReadOnlyList<string> paths, params string[] leaving)
    {
        ModIntegrationPipeline.ApplyRun run = Pipeline.BeginApply(paths, leaving);
        while (run.Advance())
            Thread.Sleep(run.Next.Pause);
        return run.Result!;
    }

    internal void Tick() => Scheduler.ExecuteTick(1f / 30f);

    internal IReadOnlyList<string> ActiveIds()
        => Pipeline.GetActiveMods().Select(m => m.ModId).ToList();

    internal bool Schedules<T>() where T : SystemBase
        => Scheduler.Phases.Any(p => p.Systems.Any(s => s is T));

    public void Dispose() => World.Dispose();

    internal static string Describe(PipelineResult result)
        => string.Join("; ", result.Errors.Select(e => $"{e.ModId}:{e.Kind}:{e.Message}"));

    /// <summary>A mod whose code is delegates of the test.</summary>
    private sealed class ScriptedMod : IMod
    {
        private readonly Action<IModApi> _initialize;
        private readonly Action? _unload;

        public ScriptedMod(Action<IModApi> initialize, Action? unload)
        {
            _initialize = initialize;
            _unload = unload;
        }

        public void Initialize(IModApi api) => _initialize(api);

        public void Unload() => _unload?.Invoke();
    }
}
