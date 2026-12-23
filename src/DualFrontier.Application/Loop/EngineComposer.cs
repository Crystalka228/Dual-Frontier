using System;
using System.Collections.Generic;
using System.IO;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bus;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Contracts.Services;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Application.Loop;

/// <summary>
/// Builds an <see cref="EngineSession"/> out of engine parts and loads the root mods of the
/// distribution into it. It names no component, event or system: the whole game arrives through
/// the mod pipeline, and the core system set is empty.
///
/// <para>
/// A root mod that does not load is fatal. The root set defines the product, so a session without
/// part of it is not a degraded one. The mod menu reports instead, because what it loads is the
/// player's choice.
/// </para>
///
/// <para>
/// It is not named "Bootstrap": DFK005 keeps that name for the one entry point in
/// <c>DualFrontier.Core.Interop</c> (К-L5).
/// </para>
/// </summary>
internal static class EngineComposer
{
    /// <summary>
    /// Composes the session and loads the manifest's root mods.
    /// </summary>
    /// <param name="bridge">The one-way presentation queue the renderer drains.</param>
    /// <param name="manifest">The distribution definition.</param>
    /// <param name="distributionRoot">
    /// The directory the manifest was found in. The mods root is derived from it, so the manifest
    /// and the content it names cannot disagree about where they live, and no code path has to
    /// know the process working directory.
    /// </param>
    /// <param name="shutdownHooks">Test seam for the shutdown transaction.</param>
    internal static EngineSession CreateSession(
        PresentationBridge bridge,
        DistributionManifest manifest,
        string distributionRoot,
        ShutdownTransactionHooks? shutdownHooks = null)
    {
        if (bridge is null) throw new ArgumentNullException(nameof(bridge));
        if (manifest is null) throw new ArgumentNullException(nameof(manifest));
        if (distributionRoot is null) throw new ArgumentNullException(nameof(distributionRoot));

        // К-L4: component ids come from an explicit registry, which the pipeline fills for each mod.
        var nativeWorld = DualFrontier.Core.Interop.Bootstrap.Run(useRegistry: true);

        var ticks = new TickScheduler();
        var services = new GameServices(manifest.Scenario.WorldSeed, () => ticks.CurrentTick);

        var modRegistry = new ModRegistry();
        modRegistry.SetTickSource(() => ticks.CurrentTick);
        modRegistry.SetPresentationSink(new BridgePresentationSink(bridge));
        modRegistry.SetScenario(manifest.Scenario);
        modRegistry.SetCoreSystems(Array.Empty<SystemBase>());

        IReadOnlyList<SystemBase> coreSystems = modRegistry.GetCoreSystemInstances();

        var graph = new DependencyGraph();
        foreach (SystemBase s in coreSystems)
            graph.AddSystem(s);
        graph.Build();

        // The native graph and the wake registry are process-wide, so a second session in one process
        // would inherit the first one's. The graph covers the core systems only; mod systems are
        // not mirrored into it, and the managed scheduler runs every tick.
        SystemGraphInterop.Clear();
        WakeRegistryInterop.Clear();
        for (uint i = 0; i < coreSystems.Count; i++)
        {
            SystemBase s = coreSystems[(int)i];
            SystemGraphInterop.RegisterSystem(
                systemId: i,
                systemFqn: s.GetType().FullName ?? s.GetType().Name,
                readComponentIds: ReadOnlySpan<uint>.Empty,
                writeComponentIds: ReadOnlySpan<uint>.Empty,
                priorityClass: 2,
                wakeType: 0);
            WakeRegistryInterop.SubscribeTimer(i, 1);
        }
        SystemGraphInterop.ComputeStaticGraph();

        var modLoader = new ModLoader();
        var faultHandler = new ModFaultHandler();
        modLoader.SetFaultHandler(faultHandler);

        IReadOnlyDictionary<SystemBase, SystemMetadata> initialMetadata =
            SystemMetadataBuilder.Build(modRegistry);

        var scheduler = new ParallelSystemScheduler(
            graph.GetPhases(),
            ticks,
            initialMetadata,
            faultHandler,
            nativeWorld,
            services,
            modRegistry);

        var modValidator = new ContractValidator();
        var modContractStore = new ModContractStore();
        var pipeline = new ModIntegrationPipeline(
            modLoader, modRegistry, modValidator, modContractStore, services, scheduler,
            faultHandler, nativeWorld.Registry);

        string modsRoot = Path.Combine(distributionRoot, ModsDirectoryName);
        var discoverer = new DefaultModDiscoverer(modsRoot);
        var controller = new ModMenuController(pipeline, discoverer);

        // The loop drains the native Background tier through it on every tick (К-L15).
        var busBridge = new ManagedBusBridge();

        var loop = new GameLoop(scheduler, ticks, bridge, busBridge);

        var session = new EngineSession(
            nativeWorld, busBridge, pipeline, services, loop, controller, scheduler, faultHandler,
            shutdownHooks);

        controller.OnEditingBegan = () => loop.SetPaused(true);
        controller.OnEditingEnded = () =>
        {
            loop.SetPaused(false);
            session.NoteModSetChanged();
        };

        // ENGINE_LIFECYCLE_AND_TRANSACTIONS section 4.1: a quarantined mod degrades the session
        // until it is unloaded.
        scheduler.OnModQuarantined = (modId, tickId) =>
            session.ReportDegraded(DegradedReason.ForQuarantinedMod(modId, tickId));
        pipeline.OnModReleased = modId =>
        {
            // First, because an observer of the health may throw.
            session.NoteModSetChanged();
            session.ClearDegradedForMod(modId);
        };

        try
        {
            LoadRootMods(pipeline, discoverer, manifest.RootMods, modsRoot);
        }
        catch
        {
            // The caller gets no session to dispose, and the session owns the native world.
            session.Dispose();
            throw;
        }

        return session;
    }

    /// <summary>The mods directory, relative to the distribution root.</summary>
    internal const string ModsDirectoryName = "mods";

    /// <summary>
    /// Resolves each declared root mod id to the path the pipeline accepts, then applies the
    /// whole set once, in the manifest's order.
    ///
    /// <para>
    /// The ids are resolved here and not left to <c>Apply</c>, because <c>Apply</c> knows paths: an
    /// id that is absent would be reported without the name the distribution gave it.
    /// </para>
    /// </summary>
    private static void LoadRootMods(
        ModIntegrationPipeline pipeline,
        IModDiscoverer discoverer,
        IReadOnlyList<string> rootModIds,
        string modsRoot)
    {
        if (rootModIds.Count == 0) return;

        IReadOnlyList<DiscoveredModInfo> discovered = discoverer.Discover();
        var byId = new Dictionary<string, DiscoveredModInfo>(StringComparer.Ordinal);
        foreach (DiscoveredModInfo info in discovered)
        {
            // Discovery returns file-system order, so taking either one would let that order choose
            // which build of a mod the product runs.
            if (byId.TryGetValue(info.Manifest.Id, out DiscoveredModInfo? existing))
            {
                throw new InvalidOperationException(
                    $"Two mods in '{modsRoot}' both declare the id '{info.Manifest.Id}': " +
                    $"'{existing.Path}' and '{info.Path}'. Discovery returns filesystem order, so " +
                    "resolving this by taking one of them would make the product depend on " +
                    "directory ordering. Remove the stale one.");
            }
            byId[info.Manifest.Id] = info;
        }

        var paths = new List<string>(rootModIds.Count);
        var kinds = new Dictionary<string, ModKind>(StringComparer.Ordinal);
        foreach (string id in rootModIds)
        {
            if (!byId.TryGetValue(id, out DiscoveredModInfo? info))
            {
                throw new InvalidOperationException(
                    $"Distribution root mod '{id}' was not found in '{modsRoot}'. " +
                    $"Discovered ids: {(discovered.Count == 0 ? "(none)" : string.Join(", ", Ids(discovered)))}. " +
                    "A root mod is part of the product's definition, so a missing one is fatal " +
                    "rather than a warning. Note the discoverer swallows a malformed manifest " +
                    "silently, so an id listed here and absent above may be present on disk but " +
                    "unreadable." +
                    (discovered.Count == 0
                        ? " NOTHING was discovered at all, which usually means the distribution " +
                          "was never assembled rather than that a mod is missing: the mods " +
                          "deploy into this directory from their own build, so building or " +
                          "publishing the launcher alone leaves it empty. Build the solution " +
                          "(dotnet build DualFrontier.sln) and run again."
                        : string.Empty));
            }
            paths.Add(info.Path);
            kinds[id] = info.Manifest.Kind;
        }

        PipelineResult result = pipeline.Apply(paths);
        if (!result.Success)
        {
            throw new InvalidOperationException(
                "The distribution's root mod set failed to load: " +
                string.Join("; ", Describe(result)) +
                ". The composer refuses a partial root set; the mod menu's warn-and-continue " +
                "path exists for optional content, not for the product's own definition.");
        }

        // LoadedModIds lists regular mods only. A shared mod needs no check here: one that did not
        // load has already made the result a failure.
        foreach (string id in rootModIds)
        {
            if (kinds[id] == ModKind.Shared) continue;
            if (!Contains(result.LoadedModIds, id))
            {
                throw new InvalidOperationException(
                    $"Distribution root mod '{id}' reported no load failure but is absent from " +
                    "the loaded set. This should be unreachable and indicates the pipeline " +
                    "reported success for a batch it did not fully apply.");
            }
        }
    }

    private static IEnumerable<string> Ids(IReadOnlyList<DiscoveredModInfo> discovered)
    {
        foreach (DiscoveredModInfo info in discovered)
            yield return info.Manifest.Id;
    }

    private static IEnumerable<string> Describe(PipelineResult result)
    {
        foreach (ValidationError error in result.Errors)
            yield return $"{error.ModId}: {error.Kind} {error.Message}";
    }

    private static bool Contains(IReadOnlyList<string> values, string value)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (string.Equals(values[i], value, StringComparison.Ordinal)) return true;
        }
        return false;
    }

}
