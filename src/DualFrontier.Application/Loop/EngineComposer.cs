using System;
using System.Collections.Generic;
using System.IO;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bus;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Contracts.Services;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Modding;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Application.Loop;

/// <summary>
/// Builds an <see cref="EngineSession"/> out of engine parts and loads the root mods of the
/// distribution into it, and behind them the mods that the player has chosen. It names no component, event or system:
/// the whole game arrives through the mod pipeline, and the core system set is empty.
///
/// <para>
/// A root mod that does not load is fatal. The root set defines the product, so a session without
/// part of it is not a degraded one. Files that are missing, unreadable or do not fit are a
/// <see cref="CannotStartException"/>. Mods whose files are all right and that still do not load are a
/// defect, and that is another exception.
/// </para>
///
/// <para>
/// A chosen mod that does not load is left out and named in the <see cref="StartReport"/>, and the scene starts with
/// the others. A process may build one session after another; only one may exist at a time.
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
    /// Composes the session and loads the manifest's root mods, then the chosen ones. A chosen mod that is refused when
    /// its code has already had the world costs the session: it is closed, and another one is made without the mod.
    /// </summary>
    /// <param name="bridge">The one-way presentation queue the renderer drains.</param>
    /// <param name="manifest">The distribution definition.</param>
    /// <param name="distributionRoot">
    /// The directory the manifest was found in. The mods root is derived from it, so the manifest
    /// and the content it names cannot disagree about where they live, and no code path has to
    /// know the process working directory.
    /// </param>
    /// <param name="shutdownHooks">Test seam for the shutdown transaction.</param>
    /// <param name="chosenMods">
    /// The ids of the mods that the player has switched on. What they need besides comes along. Null for none.
    /// </param>
    /// <param name="offRecordOf">Why a mod is off after an error; null when no mod is.</param>
    /// <exception cref="CannotStartException">The folder of the game does not allow a start.</exception>
    /// <exception cref="InvalidOperationException">A root mod has a defect.</exception>
    internal static EngineSession CreateSession(
        PresentationBridge bridge,
        DistributionManifest manifest,
        string distributionRoot,
        ShutdownTransactionHooks? shutdownHooks = null,
        IReadOnlyList<string>? chosenMods = null,
        Func<string, ModOffRecord?>? offRecordOf = null)
    {
        if (bridge is null) throw new ArgumentNullException(nameof(bridge));
        if (manifest is null) throw new ArgumentNullException(nameof(manifest));
        if (distributionRoot is null) throw new ArgumentNullException(nameof(distributionRoot));

        var chosen = new ChosenMods(manifest.RootMods, chosenMods ?? Array.Empty<string>(), offRecordOf);
        FoundMods? found = null;

        // Each session but the last leaves a mod out or begins to try the mods apart, so there is a last one.
        while (true)
        {
            EngineSession session = Compose(
                bridge, manifest, distributionRoot, shutdownHooks, out ModIntegrationPipeline pipeline);
            bool hasThrown = true;
            try
            {
                // Read once: what the disk does meanwhile cannot make the tries go on.
                found ??= FindMods(manifest, distributionRoot, chosen.AreNone);
                IReadOnlyList<ValidationWarning> warnings = LoadRootMods(pipeline, found);
                bool canBeUsed = chosen.TryLoad(pipeline, found.Discovery);
                if (canBeUsed)
                    session.NoteStart(chosen.Report(warnings, found.Discovery));
                hasThrown = false;
                if (canBeUsed)
                    return session;
            }
            finally
            {
                // The caller gets no session to dispose, and the session owns the native world. Not a catch: a
                // caller says why in the filter of its own catch, which runs before this and not after it, and a
                // shutdown that misses its fence ends the process here.
                if (hasThrown) CloseBehindAnException(session, shutdownHooks?.Log ?? EngineLog.Shared);
            }

            chosen.KeepWhatMayHaveStayed(session.Close().Warnings);

            // What the closed session has queued would be drawn into the next one.
            bridge.DrainCommands(static _ => { });
        }
    }

    // The exception on its way says why the scene does not start. One of the shutdown would take its place.
    private static void CloseBehindAnException(EngineSession session, EngineLog log)
    {
        try
        {
            session.Close();
        }
        catch (Exception ex)
        {
            log.Write(
                EngineLogLevel.Error, "shutdown",
                $"The session of a start that failed was not closed to its end: {ExceptionText.Describe(ex)}",
                mark: "[SHUTDOWN][ERROR]");

            // The exception that goes on can end the process, and the line with it.
            log.Flush();
        }
    }

    /// <summary>
    /// The checks of a start that need no session: the native library, the folder of the mods, the root mods and the
    /// assemblies they need. A host asks before it opens a window. <see cref="CreateSession"/> asks all of it again,
    /// because the folder can change in between.
    /// </summary>
    /// <param name="manifest">The distribution definition.</param>
    /// <param name="distributionRoot">The directory the manifest was found in.</param>
    /// <param name="abiVersion">Test seam: replaces the question to the native library for its version.</param>
    /// <exception cref="CannotStartException">The folder of the game does not allow a start.</exception>
    internal static void Probe(DistributionManifest manifest, string distributionRoot, Func<int>? abiVersion = null)
    {
        if (manifest is null) throw new ArgumentNullException(nameof(manifest));
        if (distributionRoot is null) throw new ArgumentNullException(nameof(distributionRoot));

        DualFrontier.Core.Interop.Bootstrap.RequireCompatibleAbi(abiVersion ?? NativeMethods.df_abi_version);
        FindMods(manifest, distributionRoot, noneChosen: true);
    }

    /// <summary>A session without a mod in it, and its pipeline.</summary>
    private static EngineSession Compose(
        PresentationBridge bridge,
        DistributionManifest manifest,
        string distributionRoot,
        ShutdownTransactionHooks? shutdownHooks,
        out ModIntegrationPipeline modPipeline)
    {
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

        // The native graph, the wake registry, the compute slots and the list of dispatches are process-wide, so a
        // second session in one process would inherit the first one's. The graph covers the core systems only; mod
        // systems are not mirrored into it, and the managed scheduler runs every tick. The slots are reset here and not at the
        // end of a session, whose fence asks whether one is in flight and ends the process then.
        SystemGraphInterop.Clear();
        WakeRegistryInterop.Clear();
        PipelineSlotInterop.Reset();
        PhaseComputeInterop.Reset();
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

        var discoverer = new DefaultModDiscoverer(ModsRootOf(distributionRoot));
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

        modPipeline = pipeline;
        return session;
    }

    /// <summary>The mods directory, relative to the distribution root.</summary>
    internal const string ModsDirectoryName = "mods";

    private static string ModsRootOf(string distributionRoot) => Path.Combine(distributionRoot, ModsDirectoryName);

    // The Launcher does not build the mods, so its own build leaves the directory empty.
    private const string BuildTheSolution =
        "build the whole solution (dotnet build DualFrontier.sln -c Release)";

    /// <summary>What the start has found in the folder of the mods.</summary>
    /// <param name="Discovery">All of it.</param>
    /// <param name="RootMods">The root mods, in the order of the manifest.</param>
    private sealed record FoundMods(ModDiscovery Discovery, IReadOnlyList<DiscoveredModInfo> RootMods);

    /// <summary>
    /// Reads the folder of the mods and resolves each declared root mod id in it. The folder is not touched when no
    /// mod is asked for.
    ///
    /// <para>
    /// The ids are resolved here and not left to <c>Apply</c>, because <c>Apply</c> knows paths: an
    /// id that is absent would be reported without the name the distribution gave it.
    /// </para>
    /// </summary>
    private static FoundMods FindMods(DistributionManifest manifest, string distributionRoot, bool noneChosen)
    {
        IReadOnlyList<string> rootModIds = manifest.RootMods;
        string modsRoot = ModsRootOf(distributionRoot);
        if (rootModIds.Count == 0 && noneChosen)
            return new FoundMods(ModDiscovery.Of(Array.Empty<DiscoveredModInfo>()), Array.Empty<DiscoveredModInfo>());

        ModDiscovery discovery;
        try
        {
            discovery = new DefaultModDiscoverer(modsRoot).Discover();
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

        var rootMods = new List<DiscoveredModInfo>(rootModIds.Count);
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
            rootMods.Add(info);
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
        return new FoundMods(discovery, rootMods);
    }

    /// <summary>
    /// Applies the whole root set once, in the manifest's order. Returns what the pipeline warned about.
    /// </summary>
    private static IReadOnlyList<ValidationWarning> LoadRootMods(ModIntegrationPipeline pipeline, FoundMods found)
    {
        if (found.RootMods.Count == 0) return Array.Empty<ValidationWarning>();

        var paths = new List<string>(found.RootMods.Count);
        foreach (DiscoveredModInfo mod in found.RootMods)
            paths.Add(mod.Path);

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
        foreach (DiscoveredModInfo mod in found.RootMods)
        {
            if (mod.Manifest.Kind == ModKind.Shared) continue;
            if (!Contains(result.LoadedModIds, mod.Manifest.Id))
            {
                throw new InvalidOperationException(
                    $"Distribution root mod '{mod.Manifest.Id}' reported no load failure but is absent from " +
                    "the loaded set. This should be unreachable and indicates the pipeline " +
                    "reported success for a batch it did not fully apply.");
            }
        }
        return result.Warnings;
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
