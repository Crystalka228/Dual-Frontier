using System;
using System.Collections.Generic;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Weather;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A mod pipeline wired as the composition root wires it: a registry-bound world, one bus
/// aggregator for the scheduler and the pipeline, the mod registry as the managed-store resolver,
/// and a live fault handler. A mod is either a deployed fixture directory or an in-memory
/// <see cref="ScriptedMod"/>.
/// </summary>
internal sealed class ApplyHarness : IDisposable
{
    internal NativeWorld World { get; }
    internal ModLoader Loader { get; } = new();
    internal ModRegistry Registry { get; } = new();
    internal ModContractStore Contracts { get; } = new();
    internal GameServices Services { get; } = new();
    internal ParallelSystemScheduler Scheduler { get; }
    internal ModIntegrationPipeline Pipeline { get; }

    internal ApplyHarness(params SystemBase[] coreSystems)
    {
        World = DualFrontier.Core.Interop.Bootstrap.Run(useRegistry: true);
        var ticks = new TickScheduler();
        Registry.SetTickSource(() => ticks.CurrentTick);
        Registry.SetPresentationSink(new RecordingSink());
        Registry.SetCoreSystems(coreSystems);

        var graph = new DependencyGraph();
        foreach (SystemBase system in coreSystems)
            graph.AddSystem(system);
        graph.Build();

        var faults = new ModFaultHandler();
        Scheduler = new ParallelSystemScheduler(
            graph.GetPhases(), ticks, SystemMetadataBuilder.Build(Registry), faults, World,
            Services, Registry);
        Pipeline = new ModIntegrationPipeline(
            Loader, Registry, new ContractValidator(), Contracts, Services, Scheduler, faults,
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

    /// <summary><see cref="Add"/> for a loader that belongs to someone else.</summary>
    internal static string AddTo(
        ModLoader loader,
        string modId,
        Action<IModApi> initialize,
        IReadOnlyList<Type>? declaredSystems = null,
        ModManifest? manifest = null,
        Action? unload = null)
    {
        ModManifest effective = manifest ?? new ModManifest { Id = modId, Name = modId, Version = "1.0.0" };
        loader.RegisterLoaded(new LoadedMod(
            modId, effective, new ScriptedMod(initialize, unload), new ModLoadContext(modId),
            declaredSystems ?? Array.Empty<Type>()));
        return modId;
    }

    internal PipelineResult Apply(params string[] paths) => Pipeline.Apply(paths);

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
