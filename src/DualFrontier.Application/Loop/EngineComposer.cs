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
/// player's choice. Files that are missing, unreadable or do not fit are a
/// <see cref="CannotStartException"/>. Mods whose files are all right and that still do not load are a
/// defect, and that is another exception.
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
        var faultHandler = new ModFaultHandler(shutdownHooks?.Log, () => ticks.CurrentTick);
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
        // The loop drains the native Background tier through it on every tick (К-L15).
        var busBridge = new ManagedBusBridge();

        var loop = new GameLoop(scheduler, ticks, bridge, busBridge);
        var controller = new ModMenuController(pipeline, discoverer, new LoopHold(loop), manifest.RootMods);

        var session = new EngineSession(
            nativeWorld, busBridge, pipeline, services, loop, controller, scheduler, faultHandler,
            shutdownHooks);

        controller.OnEditingEnded = session.NoteModSetChanged;

        // ENGINE_LIFECYCLE_AND_TRANSACTIONS section 4.1: a quarantined mod degrades the session
        // until it is unloaded.
        scheduler.OnModQuarantined = (modId, tickId) =>
            session.ReportDegraded(DegradedReason.ForQuarantinedMod(modId, tickId));
        modLoader.OnModFaultReported = modId =>
            session.ReportDegraded(DegradedReason.ForReportedMod(modId, ticks.CurrentTick));
        pipeline.OnModReleased = modId =>
        {
            // First, because an observer of the health may throw.
            session.NoteModSetChanged();
            session.ClearDegradedForMod(modId);
        };

        bool composed = false;
        try
        {
            session.NoteStart(LoadRootMods(pipeline, discoverer, manifest.RootMods, modsRoot, distributionRoot));
            composed = true;
        }
        finally
        {
            // The caller gets no session to dispose, and the session owns the native world. Not a catch: a
            // caller says why in the filter of its own catch, which runs before this and not after it, and a
            // shutdown that misses its fence ends the process here.
            if (!composed) session.Dispose();
        }

        return session;
    }

    /// <summary>The mods directory, relative to the distribution root.</summary>
    internal const string ModsDirectoryName = "mods";

    // The Launcher does not build the mods, so its own build leaves the directory empty.
    private const string BuildTheSolution =
        "build the whole solution (dotnet build DualFrontier.sln -c Release)";

    /// <summary>
    /// Resolves each declared root mod id to the path the pipeline accepts, then applies the
    /// whole set once, in the manifest's order. Returns what it did not stop for.
    ///
    /// <para>
    /// The ids are resolved here and not left to <c>Apply</c>, because <c>Apply</c> knows paths: an
    /// id that is absent would be reported without the name the distribution gave it.
    /// </para>
    /// </summary>
    private static StartReport LoadRootMods(
        ModIntegrationPipeline pipeline,
        IModDiscoverer discoverer,
        IReadOnlyList<string> rootModIds,
        string modsRoot,
        string distributionRoot)
    {
        if (rootModIds.Count == 0) return StartReport.Empty;

        ModDiscovery discovery;
        try
        {
            discovery = discoverer.Discover();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CannotStartException(
                $"the folder of the mods '{modsRoot}' cannot be read ({ex.Message})",
                CannotStartException.CheckAccess, inner: ex);
        }

        // A repeated id refuses the start even when no root mod has it: this folder is not the one that was
        // unpacked. An unreadable manifest does not, because it can belong to a mod of the player.
        foreach (ModDiscoveryProblem problem in discovery.Problems)
        {
            if (problem.RepeatedId is null) continue;
            throw new CannotStartException(
                $"the game holds the mod '{problem.RepeatedId}' twice, in '{problem.Paths[0]}' and in '{problem.Paths[1]}'",
                "remove the one that does not belong to it, or unpack the game into an empty folder");
        }

        IReadOnlyList<DiscoveredModInfo> discovered = discovery.Mods;
        var byId = new Dictionary<string, DiscoveredModInfo>(StringComparer.Ordinal);
        foreach (DiscoveredModInfo info in discovered)
            byId.Add(info.Manifest.Id, info);

        var paths = new List<string>(rootModIds.Count);
        var kinds = new Dictionary<string, ModKind>(StringComparer.Ordinal);
        var regularAssemblies = new List<string>(rootModIds.Count);
        var sharedAssemblies = new List<string>();
        foreach (string id in rootModIds)
        {
            if (!byId.TryGetValue(id, out DiscoveredModInfo? info))
            {
                // A manifest that cannot be read does not say whose it is, so absent and unreadable look
                // alike here, and the refusal names every unreadable one.
                throw new CannotStartException(
                    (discovered.Count == 0
                        ? $"the game is incomplete: there are no mods in '{modsRoot}'"
                        : $"the game is incomplete: the mod '{id}' is missing from '{modsRoot}', or its " +
                          $"mod.manifest.json cannot be read (found: {string.Join(", ", Ids(discovered))})")
                    + Unreadable(discovery.Problems),
                    CannotStartException.UnpackAgain, BuildTheSolution);
            }
            paths.Add(info.Path);
            kinds[id] = info.Manifest.Kind;
            (info.Manifest.Kind == ModKind.Shared ? sharedAssemblies : regularAssemblies)
                .Add(ModLoader.AssemblyPathOf(info.Path, info.Manifest));
        }

        // Before the pipeline, because there a missing assembly is a throw of whatever code asks first.
        IReadOnlyList<string> missing =
            DistributionAssemblies.FindMissing(distributionRoot, regularAssemblies, sharedAssemblies);
        if (missing.Count > 0)
        {
            throw new CannotStartException(
                $"the game is incomplete: missing or unreadable in '{distributionRoot}': {string.Join(", ", missing)}",
                CannotStartException.UnpackAgain, BuildTheSolution);
        }

        PipelineResult result = pipeline.Apply(paths);
        if (!result.Success)
        {
            string reasons = string.Join("; ", Describe(result));
            if (!HasFileAtFault(result))
                throw new InvalidOperationException($"The distribution's root mods have a defect: {reasons}");

            throw new CannotStartException(
                $"the game is damaged: its mods cannot be loaded ({reasons})",
                CannotStartException.UnpackAgain, BuildTheSolution);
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
        return new StartReport(result.Warnings, discovery.Problems);
    }

    private static string Unreadable(IReadOnlyList<ModDiscoveryProblem> problems)
    {
        var messages = new List<string>();
        foreach (ModDiscoveryProblem problem in problems)
        {
            if (problem.RepeatedId is null)
                messages.Add(problem.Message);
        }
        return messages.Count == 0 ? "" : $" ({string.Join("; ", messages)})";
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

    // One is enough: what the other mods lack may follow from it, and the message holds every error.
    private static bool HasFileAtFault(PipelineResult result)
    {
        foreach (ValidationError error in result.Errors)
        {
            if (error.FileAtFault) return true;
        }
        return false;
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
