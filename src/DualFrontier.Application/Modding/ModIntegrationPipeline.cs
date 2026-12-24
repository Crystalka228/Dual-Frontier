using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using DualFrontier.Application.Bridge;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.Marshalling;
using DualFrontier.Core.Modding;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Result of <see cref="ModIntegrationPipeline.Apply"/>.
/// </summary>
/// <param name="Success">True only when every mod of the batch is active.</param>
/// <param name="Errors">Why the batch was refused; empty on success.</param>
/// <param name="LoadedModIds">
/// Ids of the regular mods this apply made active. A shared mod is not listed; one that did not
/// load makes the whole result a failure.
/// </param>
/// <param name="FailedModIds">
/// Every mod of a refused batch, at fault or not: its id, or its path when it could not be read or loaded.
/// Only <paramref name="Errors"/> says which mod is at fault.
/// </param>
public sealed record PipelineResult(
    bool Success,
    IReadOnlyList<ValidationError> Errors,
    IReadOnlyList<string> LoadedModIds,
    IReadOnlyList<string> FailedModIds)
{
    /// <summary>
    /// Advisories that block nothing, such as an absent optional dependency. Set on success and on
    /// failure.
    /// </summary>
    public IReadOnlyList<ValidationWarning> Warnings { get; init; } = Array.Empty<ValidationWarning>();

    /// <summary>
    /// The active mods that were at fault, and that this apply unloaded before it loaded anything. Set on success
    /// and on failure; empty when the manifests of the batch were the reason of the failure, because then
    /// nothing was unloaded.
    /// </summary>
    public IReadOnlyList<string> UnloadedAtFault { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Loads, validates, starts and unloads mods, and keeps the scheduler graph in step with the active
/// set.
///
/// <para>
/// <see cref="Apply"/> is one transaction (MOD_OS_ARCHITECTURE section 8.3, the commit guarantee).
/// What the manifests alone can refuse is refused before anything is unloaded or loaded. A batch that fails at any stage is discarded: its registrations and load contexts go, the graph
/// that ran before runs again, and no active mod is touched. Two things outlive a refused batch: a
/// shared mod, because the shared context cannot unload (section 5.2, the shared ALC), and whatever
/// its systems and world seeders wrote into the world before the failure.
/// </para>
///
/// <para>
/// Unloading is best effort (section 9.4, the unload chain): a step that fails becomes a warning
/// and the later steps still run.
/// </para>
///
/// <para>
/// Both exist in two forms with one body. <see cref="Apply"/> and <see cref="UnloadMod"/> return when all is
/// done. <see cref="BeginApply"/> and <see cref="UnloadInSteps"/> give the thread back after each step, so that
/// the thread that draws can do the work. No other change can begin before such a one has ended.
/// </para>
/// </summary>
internal sealed class ModIntegrationPipeline
{
    // Stands for the mod in an error that belongs to the batch as a whole.
    private const string GraphPseudoId = "<graph>";
    private const string BatchPseudoId = "<batch>";

    private const int Step7TimeoutMs = 10_000;
    private const int Step7PollIntervalMs = 100;
    private const int Step7MaxIterations = Step7TimeoutMs / Step7PollIntervalMs;

    // The first collection lets the finalizers of the runtime release the context, and only the next one can take
    // it. They need no more than a moment.
    private static readonly TimeSpan Step7FirstPause = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan Step7Pause = TimeSpan.FromMilliseconds(Step7PollIntervalMs);

    private readonly ModLoader _loader;
    private readonly ModRegistry _registry;
    private readonly ContractValidator _validator;
    private readonly IModContractStore _contractStore;
    private readonly IGameServices _services;
    private readonly ParallelSystemScheduler _scheduler;
    private readonly ModFaultHandler _faultHandler;
    private readonly KernelCapabilityRegistry _kernelCapabilities = new();
    private readonly SharedModLoadContext _sharedAlc = new();
    private readonly List<LoadedMod> _activeMods = new();
    private readonly List<LoadedSharedMod> _activeShared = new();
    private readonly VResourceCleanup _vResourceCleanup = new();
    private readonly ComponentTypeRegistry? _componentRegistry;

    // False until the first Resume, so a pipeline can load mods before a simulation exists.
    private bool _isRunning;

    // True while a change that is done in steps has not ended.
    private bool _isChanging;

    /// <summary>
    /// Called with the id of a mod that has left the session, by an unload or with a refused batch.
    /// Whoever keeps something about the mod outside the pipeline drops it here.
    /// </summary>
    internal Action<string>? OnModReleased { get; set; }

    /// <summary>Creates a pipeline over the given collaborators.</summary>
    /// <param name="loader">Loads and unloads the assemblies.</param>
    /// <param name="registry">Receives what the mods register.</param>
    /// <param name="validator">Judges a batch before its code is initialized.</param>
    /// <param name="contractStore">Holds the contracts mods publish for each other.</param>
    /// <param name="services">
    /// The buses mods publish to. It must be the instance the scheduler has, or a queued event is
    /// never delivered.
    /// </param>
    /// <param name="scheduler">Runs the graph this pipeline builds.</param>
    /// <param name="faultHandler">
    /// Collects the faulted mods that the next <see cref="Apply"/> unloads. It must be the sink the
    /// scheduler reports to.
    /// </param>
    /// <param name="componentRegistry">
    /// The component ids of the world. Without it, a mod that registers an unmanaged component
    /// fails to load.
    /// </param>
    public ModIntegrationPipeline(
        ModLoader loader,
        ModRegistry registry,
        ContractValidator validator,
        IModContractStore contractStore,
        IGameServices services,
        ParallelSystemScheduler scheduler,
        ModFaultHandler faultHandler,
        ComponentTypeRegistry? componentRegistry = null)
    {
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _contractStore = contractStore ?? throw new ArgumentNullException(nameof(contractStore));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _faultHandler = faultHandler ?? throw new ArgumentNullException(nameof(faultHandler));
        _componentRegistry = componentRegistry;
    }

    /// <summary>
    /// While true, <see cref="Apply"/>, <see cref="UnloadMod"/> and <see cref="UnloadAll"/> refuse
    /// (MOD_OS_ARCHITECTURE section 9.3, no live-tick reload). It is a flag of this pipeline and
    /// does not stop the simulation loop.
    /// </summary>
    public bool IsRunning => _isRunning;

    /// <summary>
    /// A snapshot of the active regular mods. It carries public data only, so the caller cannot
    /// hold a mod's load context.
    /// </summary>
    public IReadOnlyList<ActiveModInfo> GetActiveMods()
    {
        var result = new List<ActiveModInfo>(_activeMods.Count);
        foreach (LoadedMod mod in _activeMods)
            result.Add(new ActiveModInfo(mod.ModId, mod.Manifest));
        return result;
    }

    /// <summary>
    /// A snapshot of the shared mods that active mods can use. They hold types and run no code, and none of them
    /// leaves before the game ends (MOD_OS_ARCHITECTURE section 5.2, the shared ALC).
    /// </summary>
    public IReadOnlyList<ActiveModInfo> GetSharedMods()
    {
        var result = new List<ActiveModInfo>(_activeShared.Count);
        foreach (LoadedSharedMod mod in _activeShared)
            result.Add(new ActiveModInfo(mod.ModId, mod.Manifest));
        return result;
    }

    /// <summary>
    /// The files that an active mod was loaded from, regular or shared, to compare them with what lies on the disk
    /// now. Null when no active mod has the id, and for a mod that was built in memory.
    /// </summary>
    internal ModFileStamp? StampOf(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (FindActiveMod(modId) is { } regular)
            return regular.Files;

        foreach (LoadedSharedMod shared in _activeShared)
        {
            if (StringComparer.Ordinal.Equals(shared.ModId, modId))
                return shared.Files;
        }
        return null;
    }

    /// <summary>The ids of the active mods at fault, which the next <see cref="Apply"/> unloads.</summary>
    internal IReadOnlyList<string> GetModsAtFault()
    {
        var active = new List<string>();
        foreach (string modId in _faultHandler.GetFaultedMods())
        {
            if (FindActiveMod(modId) is not null)
                active.Add(modId);
        }
        return active;
    }

    /// <summary>
    /// The active mods among <paramref name="modIds"/> in the order in which they can leave: a mod before every
    /// other one that it depends on, also when that one was loaded after it, and otherwise the last loaded first.
    /// Not inlined, so that no frame keeps a mod reachable while its memory is waited for.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal IReadOnlyList<string> InOrderOfLeaving(IReadOnlyCollection<string> modIds)
    {
        var wanted = new HashSet<string>(modIds, StringComparer.Ordinal);
        var asked = new HashSet<string>(StringComparer.Ordinal);
        var order = new List<string>(wanted.Count);
        AddThoseThatDependOn(null);
        return order;

        void AddThoseThatDependOn(string? provider)
        {
            for (int i = _activeMods.Count - 1; i >= 0; i--)
            {
                LoadedMod mod = _activeMods[i];
                if ((provider is not null && !DependsOn(mod.Manifest, provider)) || !asked.Add(mod.ModId))
                    continue;
                AddThoseThatDependOn(mod.ModId);
                if (wanted.Contains(mod.ModId))
                    order.Add(mod.ModId);
            }
        }
    }

    // An optional dependency counts: the mod can hold what the other one gave it.
    private static bool DependsOn(ModManifest manifest, string modId)
    {
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (StringComparer.Ordinal.Equals(needed.ModId, modId))
                return true;
        }
        return false;
    }

    /// <summary>
    /// What the manifests on the disk say against a change that unloads <paramref name="leaving"/> and the mods at
    /// fault and then applies <paramref name="modPaths"/>. Nothing is changed. Empty when only the change itself
    /// can show whether it works.
    /// </summary>
    internal IReadOnlyList<ValidationError> JudgeBatch(
        IReadOnlyCollection<string> leaving, IReadOnlyList<string> modPaths)
    {
        var gone = new HashSet<string>(leaving, StringComparer.Ordinal);
        gone.UnionWith(GetModsAtFault());
        var batch = new ApplyBatch();
        ReadBatch(modPaths, gone, batch);
        return batch.LoadErrors;
    }

    /// <summary>The same for manifests that the caller holds, by the ids of their mods.</summary>
    /// <param name="arriving">The mods that come in, with the manifests of <see cref="ManifestAtLoad"/>.</param>
    /// <param name="staying">The other mods that will be active, regular and shared.</param>
    internal IReadOnlyList<ValidationError> JudgeManifests(
        IReadOnlyDictionary<string, ModManifest> arriving, IReadOnlyDictionary<string, ModManifest> staying)
        => ManifestRules.Judge(arriving, staying, _kernelCapabilities);

    /// <summary>
    /// The manifest that a mod on the disk would run with. It is not always the one that lies there: a shared mod
    /// that was loaded once stays loaded, also after a refused batch. Null when the id of the mod belongs to
    /// such a one from another place, so that only a restart frees it.
    /// </summary>
    internal ModManifest? ManifestAtLoad(DiscoveredModInfo mod)
    {
        if (_loader.TryGetLoadedShared(mod.Manifest.Id) is not { } resident)
            return mod.Manifest;
        return mod.Manifest.Kind == ModKind.Shared && IsLoadedFrom(resident, mod.Path) ? resident.Manifest : null;
    }

    /// <summary>
    /// Ends the faults of mods that are not active. Nothing unloads such a mod any more, so without this they would
    /// stand for ever.
    /// </summary>
    internal void EndFaultsOfAbsentMods(List<ValidationWarning> warnings)
    {
        foreach (string modId in _faultHandler.GetFaultedMods())
        {
            if (FindActiveMod(modId) is null)
                ForgetFault(modId, warnings);
        }
    }

    /// <summary>The fault of a mod, or that with which it was unloaded; null when it has none.</summary>
    internal ModFault? GetLastFault(string modId) => _faultHandler.GetLastFault(modId);

    /// <summary>Allows changes to the mod set. A second call does nothing.</summary>
    public void Pause() => _isRunning = false;

    /// <summary>Forbids changes to the mod set. A second call does nothing.</summary>
    public void Resume() => _isRunning = true;

    /// <summary>
    /// What one <see cref="Apply"/> has put into the session so far. <see cref="DiscardBatch"/>
    /// takes it out again.
    /// </summary>
    internal sealed class ApplyBatch
    {
        /// <summary>
        /// What a refusal puts back. Null until the mods at fault have left: a graph from before that would hold
        /// their systems, and with them their memory, while the unload waits for it.
        /// </summary>
        internal ParallelSystemScheduler.InstalledGraph? GraphBefore { get; set; }

        /// <summary>The mods of the batch whose manifests could be read, by id, in the order of the batch.</summary>
        internal Dictionary<string, ModManifest> Manifests { get; } = new(StringComparer.Ordinal);

        /// <summary>Where they lie.</summary>
        internal Dictionary<string, string> Paths { get; } = new(StringComparer.Ordinal);

        /// <summary>Those of them that the loader does not hold yet.</summary>
        internal HashSet<string> ToLoad { get; } = new(StringComparer.Ordinal);

        /// <summary>False as long as nothing but manifests was read.</summary>
        internal bool LoadingHasBegun { get; set; }

        internal List<LoadedMod> Mods { get; } = new();
        internal List<LoadedSharedMod> SharedMods { get; } = new();

        /// <summary>
        /// Component identities this batch created, as owner and type. An identity that an earlier
        /// load of the same mod left behind is not among them: it is how the mod finds its data
        /// again, so a refused reload must not remove it.
        /// </summary>
        internal List<KeyValuePair<string, Type>> NewComponentRows { get; } = new();

        /// <summary>
        /// True once systems of the batch may have been initialized. From then on its code has had
        /// the world and can have written it.
        /// </summary>
        internal bool CodeHasHadTheWorld { get; set; }

        internal List<ValidationError> LoadErrors { get; } = new();
        internal List<ValidationWarning> Warnings { get; } = new();
        internal List<string> FailedPaths { get; } = new();
    }

    /// <summary>
    /// One apply that is done in steps, on the thread that owns the mod set. It ends by its last step or by
    /// <see cref="Abandon"/>, and until then nothing else may change the mod set.
    /// </summary>
    internal sealed class ApplyRun
    {
        private readonly ModIntegrationPipeline _pipeline;
        private IEnumerator<ModChangeStep>? _steps;

        internal ApplyRun(ModIntegrationPipeline pipeline, IReadOnlyList<string> modPaths)
        {
            _pipeline = pipeline;
            _steps = pipeline.RunApplyStages(modPaths, this);
            pipeline._isChanging = true;
        }

        /// <summary>The step that the next <see cref="Advance"/> does, once the first one has returned true.</summary>
        internal ModChangeStep Next { get; private set; }

        /// <summary>The result; null until the run has ended, and for ever when it was abandoned.</summary>
        internal PipelineResult? Result { get; set; }

        /// <summary>
        /// What a refusal has to take out of the session; null while the mods at fault leave, which stands.
        /// </summary>
        internal ApplyBatch? Batch { get; set; }

        internal List<string> UnloadedAtFault { get; } = new();

        /// <summary>
        /// Does the announced step and announces the next one. False when there is none left; then the result
        /// is there. A fault of a mod is a failed result and not an exception.
        /// </summary>
        internal bool Advance()
        {
            if (_steps is null)
                return false;

            bool goesOn = false;
            try
            {
                goesOn = _steps.MoveNext();
                Next = goesOn ? _steps.Current : default;
            }
            catch (Exception ex) when (Batch is not null)
            {
                // Every stage reports the failures it expects. This is for one it did not, such as a
                // type of the mod that reflection cannot load: the batch must leave all the same.
                Result = _pipeline.RefuseWhole(
                    this, BatchPseudoId, ValidationErrorKind.MissingDependency,
                    $"Apply failed: {ExceptionText.Describe(ex)}");
            }
            finally
            {
                if (!goesOn)
                    End();
            }
            return goesOn;
        }

        /// <summary>
        /// Gives the apply up between two steps: the batch leaves as a refused one does. What was unloaded stays
        /// unloaded. Returns what went wrong meanwhile.
        /// </summary>
        internal IReadOnlyList<ValidationWarning> Abandon()
        {
            if (_steps is null)
                return Array.Empty<ValidationWarning>();

            ApplyBatch? batch = Batch;
            if (batch is not null)
                _pipeline.DiscardBatch(batch);
            End();
            return batch?.Warnings ?? (IReadOnlyList<ValidationWarning>)Array.Empty<ValidationWarning>();
        }

        // Nothing of a mod may stay reachable from here: whoever drives the run can keep it.
        private void End()
        {
            _steps?.Dispose();
            _steps = null;
            Batch = null;
            _pipeline._isChanging = false;
        }
    }

    /// <summary>
    /// Loads the mods at <paramref name="modPaths"/> and makes them active, all or none
    /// (MOD_OS_ARCHITECTURE section 8.2, the stages of Apply). A fault of a mod is a failed result
    /// and not an exception.
    ///
    /// <para>
    /// Mods that faulted since the last call are unloaded before the batch is loaded. That is a transition of its
    /// own and stands even when the batch is refused. Only a batch that its manifests alone refuse leaves them
    /// in too.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="IsRunning"/> is true.</exception>
    public PipelineResult Apply(IReadOnlyList<string> modPaths)
    {
        ApplyRun run = BeginApply(modPaths);
        while (run.Advance())
            Thread.Sleep(run.Next.Pause);
        return run.Result!;
    }

    /// <summary>
    /// <see cref="Apply"/> as steps. Nothing has happened when this returns; the caller drives the run.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <see cref="IsRunning"/> is true, or another change has not ended.
    /// </exception>
    internal ApplyRun BeginApply(IReadOnlyList<string> modPaths)
    {
        if (modPaths is null) throw new ArgumentNullException(nameof(modPaths));
        RequireChangeable("applying mods");
        return new ApplyRun(this, modPaths);
    }

    private void RequireChangeable(string what)
    {
        if (_isRunning)
            throw new InvalidOperationException($"Pause the scheduler before {what}");
        if (_isChanging)
            throw new InvalidOperationException($"Another change of the mods must end before {what}");
    }

    private IEnumerator<ModChangeStep> RunApplyStages(IReadOnlyList<string> modPaths, ApplyRun run)
    {
        var batch = new ApplyBatch();
        run.Batch = batch;
        IReadOnlyList<string> atFault = InOrderOfLeaving(GetModsAtFault());
        ReadBatch(modPaths, atFault, batch);
        if (batch.LoadErrors.Count > 0)
        {
            run.Result = Refuse(run, batch.LoadErrors);
            yield break;
        }

        run.Batch = null;
        var drainWarnings = new List<ValidationWarning>();
        EndFaultsOfAbsentMods(drainWarnings);
        foreach (string faultedId in atFault)
        {
            run.UnloadedAtFault.Add(faultedId);
            foreach (ModChangeStep step in UnloadSteps(faultedId, drainWarnings))
                yield return step;
        }
        batch.Warnings.InsertRange(0, drainWarnings);
        batch.GraphBefore = _scheduler.CurrentGraph;
        run.Batch = batch;

        foreach (ModChangeStep step in LoadBatch(batch))
            yield return step;

        yield return new ModChangeStep(ModChangeStage.Checking, ModId: null);
        ValidationReport report = _validator.Validate(
            batch.Mods,
            _registry.GetCoreSystemInstances(),
            kernelCapabilities: _kernelCapabilities,
            sharedMods: batch.SharedMods,
            activeMods: _activeMods,
            activeSharedMods: _activeShared);
        batch.Warnings.AddRange(report.Warnings);

        if (!report.IsValid || batch.LoadErrors.Count > 0)
        {
            var errors = new List<ValidationError>(batch.LoadErrors);
            errors.AddRange(report.Errors);
            run.Result = Refuse(run, errors);
            yield break;
        }

        var initErrors = new List<ValidationError>();
        for (int i = 0; i < batch.Mods.Count; i++)
        {
            yield return new ModChangeStep(ModChangeStage.Starting, batch.Mods[i].ModId);
            InitializeMod(batch.Mods[i], batch, initErrors);
        }
        if (initErrors.Count > 0)
        {
            run.Result = Refuse(run, initErrors);
            yield break;
        }

        yield return new ModChangeStep(ModChangeStage.Scheduling, ModId: null);
        run.Result = InstallGraphWith(run);
        if (run.Result is not null)
            yield break;

        foreach ((string modId, Action<ISystemContext> seed) in _registry.TakePendingSeeders())
        {
            yield return new ModChangeStep(ModChangeStage.Seeding, modId);
            run.Result = RunWorldSeeder(run, modId, seed);
            if (run.Result is not null)
                yield break;
        }

        // The commit. Nothing after this line can fail.
        _activeMods.AddRange(batch.Mods);
        foreach (LoadedSharedMod shared in batch.SharedMods)
        {
            if (!_activeShared.Contains(shared))
                _activeShared.Add(shared);
        }
        foreach (LoadedMod mod in batch.Mods)
            _faultHandler.ForgetEndedFault(mod.ModId);

        run.Result = new PipelineResult(
            Success: true,
            Errors: Array.Empty<ValidationError>(),
            LoadedModIds: CollectModIds(batch.Mods),
            FailedModIds: Array.Empty<string>())
        {
            Warnings = batch.Warnings,
            UnloadedAtFault = run.UnloadedAtFault,
        };
    }

    /// <summary>
    /// Builds the graph with the mods of the batch and initializes their systems. Returns the refusal when that
    /// does not work, and null when the graph is installed.
    /// </summary>
    private PipelineResult? InstallGraphWith(ApplyRun run)
    {
        ApplyBatch batch = run.Batch!;
        var modsAfter = new List<LoadedMod>(_activeMods);
        modsAfter.AddRange(batch.Mods);

        DependencyGraph graph;
        try
        {
            graph = BuildGraph(modsAfter);
        }
        catch (Exception ex)
        {
            return RefuseWhole(run, GraphPseudoId, ValidationErrorKind.CyclicDependency,
                $"Dependency graph build failed: {ExceptionText.Describe(ex)}");
        }

        batch.CodeHasHadTheWorld = true;
        try
        {
            _scheduler.Rebuild(graph.GetPhases(), SystemMetadataBuilder.Build(_registry));
        }
        catch (Exception ex)
        {
            return RefuseWhole(run, GraphPseudoId, ValidationErrorKind.MissingDependency,
                $"Scheduler rebuild failed: {ExceptionText.Describe(ex)}");
        }
        return null;
    }

    /// <summary>
    /// Reads the manifests of a batch and judges them against each other and against the active mods that are not
    /// <paramref name="leaving"/>. It loads and unloads nothing, and it does not stop at an error: the author gets
    /// all of them at once.
    /// </summary>
    private void ReadBatch(IReadOnlyList<string> modPaths, IReadOnlyCollection<string> leaving, ApplyBatch batch)
    {
        var gone = new HashSet<string>(leaving, StringComparer.Ordinal);
        foreach (string path in modPaths)
        {
            // An id in place of a path names a mod the loader already holds.
            LoadedMod? preloaded = _loader.TryGetLoaded(path);
            bool isLeaving = preloaded is not null && gone.Contains(preloaded.ModId);

            // It must not enter the batch: a refused batch unloads its mods.
            if (preloaded is not null && !isLeaving && _activeMods.Contains(preloaded))
            {
                AddLoadError(batch, path,
                    $"Failed to load mod from '{path}': mod '{preloaded.ModId}' is already active.");
                continue;
            }

            ModManifest manifest;
            try
            {
                manifest = preloaded?.Manifest ?? ModLoader.ReadManifestFromDirectory(path);
            }
            catch (Exception ex)
            {
                AddLoadError(
                    batch, path, $"Failed to read manifest for '{path}': {ExceptionText.Describe(ex)}",
                    fileAtFault: true);
                continue;
            }

            string id = preloaded?.ModId ?? manifest.Id;
            string? holder = batch.Paths.TryGetValue(id, out string? otherPath)
                ? $"the mod at '{otherPath}' in the same batch"
                : FindHolderOfId(id, path, manifest.Kind, gone.Contains(id) ? _loader.TryGetLoaded(id) : preloaded);
            if (holder is not null)
            {
                AddLoadError(batch, path,
                    $"Failed to load mod from '{path}': the id '{id}' belongs to {holder}. One id " +
                    "names one mod (MOD_OS_ARCHITECTURE section 1.5, one mod per id).");
                continue;
            }

            // A shared mod that is reused keeps the manifest of its load; the file may say another
            // thing by now (MOD_OS_ARCHITECTURE section 1.5).
            if (_loader.TryGetLoadedShared(id) is { } resident)
                manifest = resident.Manifest;

            batch.Manifests[id] = manifest;
            batch.Paths[id] = path;
            if (preloaded is not null && !isLeaving)
                batch.Mods.Add(preloaded);
            else
                batch.ToLoad.Add(id);
        }

        Dictionary<string, ModManifest> staying = ManifestsBeside(batch, gone);
        batch.LoadErrors.AddRange(ManifestRules.Judge(batch.Manifests, staying, _kernelCapabilities));
        batch.Warnings.AddRange(CheckDependencyPresence(
            batch.Manifests, new HashSet<string>(staying.Keys, StringComparer.Ordinal)).MissingOptionalWarnings);
    }

    /// <summary>The manifests of the active mods that stay and that the batch does not name.</summary>
    private Dictionary<string, ModManifest> ManifestsBeside(ApplyBatch batch, HashSet<string> leaving)
    {
        var staying = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        foreach (LoadedMod mod in _activeMods)
        {
            if (!leaving.Contains(mod.ModId) && !batch.Manifests.ContainsKey(mod.ModId))
                staying.Add(mod.ModId, mod.Manifest);
        }
        foreach (LoadedSharedMod mod in _activeShared)
        {
            if (!batch.Manifests.ContainsKey(mod.ModId))
                staying.Add(mod.ModId, mod.Manifest);
        }
        return staying;
    }

    /// <summary>
    /// Loads the assemblies of a batch that <see cref="ReadBatch"/> has found nothing against, each behind what it
    /// depends on and the shared mods first, so that a regular mod resolves their types (MOD_OS_ARCHITECTURE
    /// section 5.3, loader rules). It does not stop at an error either.
    /// </summary>
    private IEnumerable<ModChangeStep> LoadBatch(ApplyBatch batch)
    {
        batch.LoadingHasBegun = true;
        Dictionary<string, ModManifest> staying = ManifestsBeside(batch, new HashSet<string>());
        Dictionary<string, ModManifest> known = ManifestRules.Together(batch.Manifests, staying);
        foreach (ModManifest manifest in TopoSortSharedMods(ManifestRules.OfKind(known, ModKind.Shared), known).SortedShared)
        {
            if (!batch.ToLoad.Contains(manifest.Id))
                continue;
            yield return new ModChangeStep(ModChangeStage.Loading, manifest.Id);
            LoadSharedMod(batch.Paths[manifest.Id], manifest.Id, batch);
        }
        foreach (ModManifest manifest in TopoSortRegularMods(ManifestRules.OfKind(known, ModKind.Regular), known).Sorted)
        {
            if (!batch.ToLoad.Contains(manifest.Id))
                continue;
            yield return new ModChangeStep(ModChangeStage.Loading, manifest.Id);
            LoadRegularMod(batch.Paths[manifest.Id], AbsentOptional(manifest, known), batch);
        }
    }

    private static List<string> AbsentOptional(ModManifest manifest, Dictionary<string, ModManifest> known)
    {
        var absent = new List<string>();
        foreach (ModDependency dep in manifest.Dependencies)
        {
            if (dep.IsOptional && !known.ContainsKey(dep.ModId))
                absent.Add(dep.ModId);
        }
        return absent;
    }

    /// <summary>
    /// Names the loaded mod that holds <paramref name="id"/>, or returns null when the id is free.
    /// The capability ledger, the component registry and the unload steps know a mod by its id
    /// alone, so a second mod under the id would take the first one's entries with it when it leaves
    /// (MOD_OS_ARCHITECTURE section 1.5, one mod per id).
    /// </summary>
    /// <param name="id">The id in question.</param>
    /// <param name="path">Where the mod lies that wants it.</param>
    /// <param name="kind">The kind of that mod.</param>
    /// <param name="own">A loaded mod that does not stand in the way: the one that is asked for, or one that leaves.</param>
    private string? FindHolderOfId(string id, string path, ModKind kind, LoadedMod? own)
    {
        LoadedMod? regular = _loader.TryGetLoaded(id);
        if (regular is not null && !ReferenceEquals(regular, own))
            return "a mod that is already loaded";

        LoadedSharedMod? shared = _loader.TryGetLoadedShared(id);
        if (shared is null || (kind == ModKind.Shared && IsLoadedFrom(shared, path)))
            return null;
        return $"the shared mod '{shared.AssemblyPath}', which stays loaded until the game is " +
            "restarted";
    }

    private static bool IsLoadedFrom(LoadedSharedMod shared, string directory)
        => string.Equals(
            Path.GetDirectoryName(shared.AssemblyPath),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private void LoadSharedMod(string path, string modId, ApplyBatch batch)
    {
        try
        {
            // A shared mod stays loaded for the session, so a later batch that names it reuses it.
            LoadedSharedMod shared =
                _loader.TryGetLoadedShared(modId) ?? _loader.LoadSharedMod(path, _sharedAlc);
            batch.SharedMods.Add(shared);

            // Never removed, not even with a refused batch: the types stay loaded, and the ledger
            // says who owns them (MOD_OS_ARCHITECTURE section 3.4, the ledger).
            _kernelCapabilities.RegisterOwner(OwnerOf(shared.Manifest.Id), shared.Assembly);
        }
        catch (Exception ex)
        {
            AddLoadError(
                batch, path, $"Failed to load shared mod from '{path}': {ExceptionText.Describe(ex)}",
                IsOfTheFile(ex));
        }
    }

    private void LoadRegularMod(string path, IReadOnlyList<string> absentOptional, ApplyBatch batch)
    {
        try
        {
            LoadedMod mod = _loader.LoadRegularMod(path, _sharedAlc, absentOptional);
            batch.Mods.Add(mod);

            // The system names an assembly or a member and never a mod, so the warning gives its words and
            // does not claim that the absent mod is the cause.
            if (mod.LeftOutTypes is not null)
            {
                batch.Warnings.Add(new ValidationWarning(
                    mod.ModId,
                    $"Mod '{mod.ModId}' is loaded without types that do not load: {mod.LeftOutTypes}. " +
                    $"Absent of its optional dependencies: '{string.Join("', '", absentOptional)}'.")
                {
                    Kind = ValidationWarningKind.TypesLeftOut,
                });
            }

            foreach (Assembly assembly in mod.Context.Assemblies)
            {
                // An assembly the context delegated to belongs to the shared mod that vends it.
                if (AssemblyLoadContext.GetLoadContext(assembly) == mod.Context)
                    _kernelCapabilities.RegisterOwner(OwnerOf(mod.ModId), assembly);
            }
        }
        catch (Exception ex)
        {
            AddLoadError(
                batch, path, $"Failed to load mod from '{path}': {ExceptionText.Describe(ex)}",
                IsOfTheFile(ex));
        }
    }

    // A type that does not load was compiled against a file that is absent or of another version. What the
    // constructor of a mod throws is none of them: reflection wraps it.
    private static bool IsOfTheFile(Exception ex)
        => ex is IOException or UnauthorizedAccessException or BadImageFormatException or TypeLoadException;

    private static void AddLoadError(ApplyBatch batch, string path, string message, bool fileAtFault = false)
    {
        batch.FailedPaths.Add(path);
        batch.LoadErrors.Add(
            new ValidationError(path, ValidationErrorKind.MissingDependency, message) { FileAtFault = fileAtFault });
    }

    /// <summary>
    /// Calls <c>IMod.Initialize</c> on a mod of the batch and gives its components their native ids.
    /// </summary>
    private void InitializeMod(LoadedMod mod, ApplyBatch batch, List<ValidationError> errors)
    {
        var api = new RestrictedModApi(
            mod.ModId, mod.Manifest, _registry, _contractStore, _services, _kernelCapabilities,
            ownContext: _scheduler.ContextOfMod($"{mod.ModId} (outside its systems)", mod.ModId));
        mod.Api = api;
        _registry.RegisterRestrictedModApi(mod.ModId, api);
        _faultHandler.NoteLoaded(mod.ModId);

        try
        {
            mod.Instance.Initialize(api);
        }
        catch (Exception ex)
        {
            errors.Add(new ValidationError(
                mod.ModId,
                ValidationErrorKind.MissingDependency,
                $"Mod '{mod.ModId}' threw during Initialize: {ExceptionText.Describe(ex)}"));
            return;
        }
        finally
        {
            api.EndRegistration();
        }

        try
        {
            RegisterModComponents(mod.ModId, batch.NewComponentRows);
        }
        catch (Exception ex)
        {
            errors.Add(new ValidationError(
                mod.ModId,
                ValidationErrorKind.ComponentRegistrationFailed,
                $"Mod '{mod.ModId}' failed component registration: {ExceptionText.Describe(ex)}"));
        }
    }

    /// <summary>
    /// Allocates a native id, under the mod's own owner string, for each unmanaged component the mod
    /// registered. It happens here and not on first use, because here the owner is known: К-L4 wants
    /// an explicit registration for each mod, and two mods may name a type alike. A managed
    /// component lives in the mod's own store and takes no id.
    /// </summary>
    private void RegisterModComponents(string modId, List<KeyValuePair<string, Type>> newRows)
    {
        string owner = OwnerOf(modId);
        foreach (Type componentType in _registry.ComponentTypesOf(modId))
        {
            if (!componentType.IsValueType)
                continue;

            if (_componentRegistry is null)
            {
                throw new InvalidOperationException(
                    $"Mod '{modId}' claims Path α component '{componentType.FullName}', but this " +
                    "pipeline was built with no ComponentTypeRegistry. Construct the world through " +
                    "Bootstrap.Run(useRegistry: true) and pass NativeWorld.Registry to the pipeline, " +
                    "as the composition root does.");
            }

            string? fullName = componentType.FullName;
            bool alreadyRegistered =
                fullName is not null && _componentRegistry.IsIdentityRegistered(owner, fullName);

            _componentRegistry.Register(componentType, owner);

            if (!alreadyRegistered)
                newRows.Add(new KeyValuePair<string, Type>(owner, componentType));
        }
    }

    /// <summary>
    /// Runs a queued world seeder, after the systems have subscribed and before the first tick.
    /// A throw is not contained the way a tick fault is: a half-seeded world is a broken game and
    /// not a degraded one, so the batch is refused, and the refusal is what this returns then.
    /// </summary>
    private PipelineResult? RunWorldSeeder(ApplyRun run, string modId, Action<ISystemContext> seed)
    {
        SystemContextView view = _registry.CreateSeederView(modId);
        try
        {
            _scheduler.RunOutsideGraph($"{modId}.worldSeeder", SystemOrigin.Mod, modId,
                () => seed(view));
            return null;
        }
        catch (Exception ex)
        {
            return RefuseWhole(run, modId, ValidationErrorKind.MissingDependency,
                $"World seeder of mod '{modId}' failed: {ExceptionText.Describe(ex)}");
        }
        finally
        {
            view.CloseWorld();
        }
    }

    private PipelineResult RefuseWhole(
        ApplyRun run, string modId, ValidationErrorKind kind, string message)
        => Refuse(run, new[] { new ValidationError(modId, kind, message) });

    private PipelineResult Refuse(ApplyRun run, IReadOnlyList<ValidationError> errors)
    {
        ApplyBatch batch = run.Batch!;
        List<string> failedModIds = batch.LoadingHasBegun
            ? CollectModIds(batch.Mods)
            : new List<string>(batch.Manifests.Keys);
        foreach (LoadedSharedMod shared in batch.SharedMods)
            failedModIds.Add(shared.ModId);
        failedModIds.AddRange(batch.FailedPaths);

        DiscardBatch(batch);
        return new PipelineResult(
            Success: false,
            Errors: errors,
            LoadedModIds: Array.Empty<string>(),
            FailedModIds: failedModIds)
        {
            Warnings = batch.Warnings,
            UnloadedAtFault = run.UnloadedAtFault,
        };
    }

    /// <summary>
    /// Takes a refused batch out of the session. The old graph comes back first, so the scheduler
    /// never holds a system whose mod is going; the mods leave in reverse load order, so a dependent
    /// leaves before what it depends on.
    /// </summary>
    private void DiscardBatch(ApplyBatch batch)
    {
        if (batch.GraphBefore is not null)
            _scheduler.Restore(batch.GraphBefore);

        // World data is not rolled back. Without the identity rows no later load of the mod could
        // reach what was written under them.
        if (!batch.CodeHasHadTheWorld)
            WithdrawComponentRows(batch.NewComponentRows);

        for (int i = batch.Mods.Count - 1; i >= 0; i--)
        {
            LoadedMod mod = batch.Mods[i];
            ReleaseRegistrations(mod, batch.Warnings);
            TryUnloadStep(6, mod.ModId, batch.Warnings, () => _loader.UnloadMod(mod.ModId));

            // Its code may have faulted inside this Apply.
            ForgetFault(mod.ModId, batch.Warnings);
        }
    }

    private void WithdrawComponentRows(List<KeyValuePair<string, Type>> rows)
    {
        if (_componentRegistry is null)
            return;

        for (int i = rows.Count - 1; i >= 0; i--)
            _componentRegistry.RollbackRegistration(rows[i].Value, rows[i].Key);
        rows.Clear();
    }

    /// <summary>
    /// Unloads one mod (MOD_OS_ARCHITECTURE section 9.4, the unload chain). The mod leaves the
    /// active set whatever the steps report, and its fault ends, so that the same id can be loaded
    /// and run again. A mod that is not active gives an empty list.
    /// </summary>
    /// <param name="modId">Identifier from <see cref="ModManifest.Id"/>.</param>
    /// <returns>One warning for each step that failed.</returns>
    /// <exception cref="InvalidOperationException"><see cref="IsRunning"/> is true.</exception>
    public IReadOnlyList<ValidationWarning> UnloadMod(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        RequireChangeable("unloading mods");

        var warnings = new List<ValidationWarning>();
        foreach (ModChangeStep step in UnloadSteps(modId, warnings))
            Thread.Sleep(step.Pause);
        return warnings;
    }

    /// <summary>
    /// <see cref="UnloadMod"/> as steps: each is done when the next one is asked for. The mod is out after the
    /// first; what follows only waits for its memory, so the caller may give up there.
    /// </summary>
    /// <param name="modId">Identifier from <see cref="ModManifest.Id"/>.</param>
    /// <param name="warnings">Receives one warning for each step of the unload chain that failed.</param>
    internal IEnumerable<ModChangeStep> UnloadInSteps(string modId, List<ValidationWarning> warnings)
    {
        RequireChangeable("unloading mods");
        _isChanging = true;
        try
        {
            foreach (ModChangeStep step in UnloadSteps(modId, warnings))
                yield return step;
        }
        finally
        {
            _isChanging = false;
        }
    }

    /// <summary>
    /// The unload chain (MOD_OS_ARCHITECTURE section 9.4, the unload chain). Its step 7 asks whether the
    /// collector has released the load context, and warns when it has not within the timeout, which means that
    /// something still refers to the mod.
    /// </summary>
    private IEnumerable<ModChangeStep> UnloadSteps(string modId, List<ValidationWarning> warnings)
    {
        yield return new ModChangeStep(ModChangeStage.Unloading, modId);

        // Nothing here may hold a reference to the mod while step 7 waits for the collector, so the
        // steps that need the mod run in a frame of their own (CODING_STANDARDS section 2.9,
        // stack-frame retention).
        WeakReference? alcRef = RunUnloadSteps1Through6AndCaptureAlc(modId, warnings);

        // After the steps, because they still run code of the mod. For an id that is not active as
        // well: a host can have reported a fault of it.
        ForgetFault(modId, warnings);

        if (alcRef is null)
            yield break;

        for (int i = 0; i < Step7MaxIterations; i++)
        {
            TimeSpan pause = i == 0 ? TimeSpan.Zero : i == 1 ? Step7FirstPause : Step7Pause;
            yield return new ModChangeStep(ModChangeStage.WaitingForMemory, modId, pause);
            GC.Collect();
            if (!alcRef.IsAlive)
                yield break;
        }

        warnings.Add(new ValidationWarning(
            modId,
            $"ModUnloadTimeout: mod '{modId}' assembly load context did not " +
            $"release within {Step7TimeoutMs} ms after Unload (MOD_OS_ARCHITECTURE section 9.4, " +
            "the unload chain: step 7). " +
            "The mod has been removed from the active set; restart the game " +
            "to fully reclaim memory.")
        {
            Kind = ValidationWarningKind.MemoryNotReleased,
        });
    }

    /// <summary>
    /// Ends the fault of a mod that has left: the skip in the scheduler, the record in the fault
    /// handler, and what the owner of <see cref="OnModReleased"/> keeps.
    /// </summary>
    private void ForgetFault(string modId, List<ValidationWarning> warnings)
    {
        _scheduler.ReleaseQuarantine(modId);
        _faultHandler.ClearFault(modId);
        try
        {
            OnModReleased?.Invoke(modId);
        }
        catch (Exception ex)
        {
            warnings.Add(new ValidationWarning(
                modId,
                $"The host failed to note that mod '{modId}' was unloaded: {ExceptionText.Describe(ex)}")
            {
                Kind = ValidationWarningKind.UnloadIncomplete,
            });
        }
    }

    /// <summary>
    /// Runs the steps of the unload chain up to the unload of the context and takes the mod out of
    /// the active set. Returns null when no such mod is active. Not inlined, for the reason
    /// <see cref="UnloadMod"/> gives.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference? RunUnloadSteps1Through6AndCaptureAlc(
        string modId,
        List<ValidationWarning> warnings)
    {
        LoadedMod? mod = FindActiveMod(modId);
        if (mod is null)
            return null;

        ReleaseRegistrations(mod, warnings);

        // The graph loses the systems of the mod before their assembly unloads.
        TryUnloadStep(4, modId, warnings, () =>
        {
            var modsAfter = new List<LoadedMod>(_activeMods);
            modsAfter.Remove(mod);
            try
            {
                InstallGraph(modsAfter);
            }
            catch
            {
                // A core system the mod replaced comes back here, and it can throw or conflict with
                // a mod that stays. The mod leaves all the same, and its systems with it.
                _scheduler.Restore(WithoutSystemsOf(modId, _scheduler.CurrentGraph));
                throw;
            }
        });

        TryUnloadStep(6, modId, warnings, () => _loader.UnloadMod(modId));

        WeakReference alcRef = CaptureAlcWeakReference(mod);
        _activeMods.Remove(mod);

        return alcRef;
    }

    /// <summary>
    /// Steps 1 to 3.6 of the unload chain: takes back everything a mod can have registered with the
    /// host. The unload of an active mod and the discard of a refused one share it, so that a new
    /// kind of registration is released on both ways out. Each step does nothing for a mod that did
    /// not get that far. Not inlined, for the reason <see cref="UnloadMod"/> gives.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ReleaseRegistrations(LoadedMod mod, List<ValidationWarning> warnings)
    {
        string modId = mod.ModId;

        // First, so that no code of the mod that still runs can put back what the steps take out.
        mod.Api?.Close();

        // The second takes what a system has subscribed past the API of its mod, where nothing records it.
        TryUnloadStep(1, modId, warnings, () => mod.Api?.UnsubscribeAll());
        TryUnloadStep(1, modId, warnings, () => _services.DropHandlersOf(modId));
        TryUnloadStep(2, modId, warnings, () => _contractStore.RevokeAll(modId));
        TryUnloadStep(25, modId, warnings, () => _kernelCapabilities.RemoveOwner(OwnerOf(modId)));
        TryUnloadStep(3, modId, warnings, () => _registry.RemoveMod(modId));

        // A mod without an API was never initialized, so no code of it can have registered native
        // state. The native primitive refuses concurrent callers, so it is not called for nothing.
        if (mod.Api is not null)
            TryUnloadStep(35, modId, warnings, () => ReleaseNativeState(modId, warnings));
        TryUnloadStep(35, modId, warnings, () => _registry.RemoveSubScheduler(modId));

        TryUnloadStep(36, modId, warnings, () => ReleaseGpuResources(modId, warnings));
    }

    private static void ReleaseNativeState(string modId, List<ValidationWarning> warnings)
    {
        uint modIdHash = ModUnloadInterop.HashModId(modId);
        if (ModUnloadInterop.UnloadModNativeState(modIdHash, out ModUnloadResult result))
            return;

        for (int i = 0; i < result.ErrorCount; i++)
        {
            warnings.Add(new ValidationWarning(
                modId,
                $"Step 3.5 (native unload) reported: {result.GetErrorMessage(i)}")
            {
                Kind = ValidationWarningKind.UnloadIncomplete,
            });
        }
    }

    private void ReleaseGpuResources(string modId, List<ValidationWarning> warnings)
    {
        VResourceCleanup.Result result = _vResourceCleanup.UnloadModResources(modId);
        if (result.Success)
            return;

        foreach (string message in result.ErrorMessages)
        {
            warnings.Add(new ValidationWarning(
                modId,
                $"Step 3.6 (release of graphics resources) reported: {message}")
            {
                Kind = ValidationWarningKind.UnloadIncomplete,
            });
        }
    }

    /// <summary>
    /// Unloads every active regular mod, a dependent before what it depends on and otherwise the last loaded
    /// first. Returns the warnings of all of them. The shared mods stay
    /// (MOD_OS_ARCHITECTURE section 8.5, UnloadAll).
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="IsRunning"/> is true.</exception>
    public IReadOnlyList<ValidationWarning> UnloadAll()
    {
        RequireChangeable("unloading mods");

        var warnings = new List<ValidationWarning>();

        IReadOnlyList<string> modIds = SnapshotActiveModIds();
        foreach (string modId in modIds)
            warnings.AddRange(UnloadMod(modId));

        // Otherwise UnloadMod has put a graph without the last mod in force.
        if (modIds.Count == 0)
            InstallGraph(_activeMods);

        return warnings;
    }

    private IReadOnlyList<string> SnapshotActiveModIds() => InOrderOfLeaving(CollectModIds(_activeMods));

    /// <summary>Builds the graph for <paramref name="mods"/> and hands it to the scheduler.</summary>
    private void InstallGraph(IReadOnlyList<LoadedMod> mods)
        => _scheduler.Rebuild(BuildGraph(mods).GetPhases(), SystemMetadataBuilder.Build(_registry));

    /// <summary>
    /// The part of an installed graph that does not belong to <paramref name="modId"/>. Without a
    /// system, no phase order can become wrong, and the contexts and the initialized systems are
    /// taken over, so this cannot fail.
    /// </summary>
    private static ParallelSystemScheduler.InstalledGraph WithoutSystemsOf(
        string modId, ParallelSystemScheduler.InstalledGraph graph)
    {
        var phases = new List<SystemPhase>(graph.Phases.Count);
        var metadata = new Dictionary<SystemBase, SystemMetadata>();
        var contexts = new Dictionary<SystemBase, SystemExecutionContext>();
        foreach (SystemPhase phase in graph.Phases)
        {
            var kept = new List<SystemBase>(phase.Systems.Count);
            foreach (SystemBase system in phase.Systems)
            {
                bool known = graph.Metadata.TryGetValue(system, out SystemMetadata? owner);
                if (known && StringComparer.Ordinal.Equals(owner!.ModId, modId))
                    continue;

                kept.Add(system);
                contexts[system] = graph.Contexts[system];
                if (known)
                    metadata[system] = owner!;
            }
            if (kept.Count > 0)
                phases.Add(new SystemPhase(kept));
        }
        return new ParallelSystemScheduler.InstalledGraph(phases, metadata, contexts);
    }

    /// <summary>
    /// Builds the graph of every registered system except the core systems that one of
    /// <paramref name="mods"/> replaces (MOD_OS_ARCHITECTURE section 6.1, explicit replaces). The
    /// registry keeps a replaced system, so <paramref name="mods"/> must name every mod that will
    /// be active, or the system comes back next to its replacement.
    /// </summary>
    private DependencyGraph BuildGraph(IReadOnlyList<LoadedMod> mods)
    {
        HashSet<string> replacedFqns = CollectReplacedFqns(mods);
        var graph = new DependencyGraph();
        foreach (SystemRegistration registration in _registry.GetAllSystems())
        {
            if (registration.Origin == SystemOrigin.Core
                && registration.Instance.GetType().FullName is { } fqn
                && replacedFqns.Contains(fqn))
            {
                continue;
            }
            graph.AddSystem(registration.Instance);
        }
        graph.Build();
        return graph;
    }

    /// <summary>
    /// Runs one step of the unload chain. A throw becomes a warning, so that the later steps run:
    /// what is already released cannot be put back, and stopping would only leave more behind.
    /// </summary>
    private static void TryUnloadStep(
        int stepNumber,
        string modId,
        List<ValidationWarning> warnings,
        Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            warnings.Add(new ValidationWarning(
                modId,
                $"Unload step {stepNumber} failed for mod '{modId}': {ExceptionText.Describe(ex)}. " +
                "Unload is best effort (MOD_OS_ARCHITECTURE section 9.4, the unload chain): " +
                "the later steps ran all the same, and the mod is not active.")
            {
                Kind = ValidationWarningKind.UnloadIncomplete,
            });
        }
    }

    /// <summary>
    /// Not inlined, so that the context appears in no frame that lives through step 7.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CaptureAlcWeakReference(LoadedMod mod)
        => new WeakReference(mod.Context);

    /// <summary>Test seam: the fault handler, to report a fault without causing one.</summary>
    internal ModFaultHandler GetFaultHandlerForTests() => _faultHandler;

    /// <summary>Test seam: the capability ledger.</summary>
    internal KernelCapabilityRegistry GetKernelCapabilitiesForTests() => _kernelCapabilities;

    /// <summary>
    /// Test seam: an active mod, to take a weak reference to its load context before an unload.
    /// </summary>
    internal LoadedMod? GetActiveModForTests(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return FindActiveMod(modId);
    }

    private LoadedMod? FindActiveMod(string modId)
    {
        foreach (LoadedMod mod in _activeMods)
        {
            if (StringComparer.Ordinal.Equals(mod.ModId, modId))
                return mod;
        }
        return null;
    }

    /// <summary>
    /// The owner string of a mod in the capability ledger and in the component registry
    /// (MOD_OS_ARCHITECTURE section 3.3, reserved namespaces).
    /// </summary>
    private static string OwnerOf(string modId) => "mod." + modId;

    private static List<string> CollectModIds(IReadOnlyList<LoadedMod> mods)
    {
        var ids = new List<string>(mods.Count);
        foreach (LoadedMod mod in mods)
            ids.Add(mod.ModId);
        return ids;
    }

    /// <summary>The full names of all core systems that <paramref name="mods"/> replace.</summary>
    private static HashSet<string> CollectReplacedFqns(IReadOnlyList<LoadedMod> mods)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedMod mod in mods)
        {
            foreach (string fqn in mod.Manifest.Replaces)
                result.Add(fqn);
        }
        return result;
    }

    /// <summary>Test seam over <see cref="CollectReplacedFqns"/>.</summary>
    internal static HashSet<string> CollectReplacedFqnsForTests(IReadOnlyList<LoadedMod> loaded)
        => CollectReplacedFqns(loaded);

    /// <summary>
    /// Orders shared mods by their dependencies on each other (MOD_OS_ARCHITECTURE section 5.5,
    /// cycle rules). An edge to a regular mod does not count here.
    /// </summary>
    internal static (IReadOnlyList<ModManifest> SortedShared, IReadOnlyList<ValidationError> CycleErrors)
        TopoSortSharedMods(
            IReadOnlyList<ModManifest> sharedManifests,
            IReadOnlyDictionary<string, ModManifest> manifestsById)
        => TopoSortByPredicate(
            sharedManifests,
            manifestsById,
            (_, dep) => dep.Kind == ModKind.Shared);

    /// <summary>
    /// Orders regular mods by their dependencies on each other. An edge to a shared mod does not
    /// count: it is loaded before.
    /// </summary>
    internal static (IReadOnlyList<ModManifest> Sorted, IReadOnlyList<ValidationError> CycleErrors)
        TopoSortRegularMods(
            IReadOnlyList<ModManifest> regularManifests,
            IReadOnlyDictionary<string, ModManifest> allManifestsById)
        => TopoSortByPredicate(
            regularManifests,
            allManifestsById,
            (_, dep) => dep.Kind == ModKind.Regular);

    /// <summary>
    /// Checks that each declared dependency of the batch is in the batch or already active. An
    /// absent required one is an error of the dependent mod, an absent optional one a warning. The
    /// versions are the validator's concern.
    /// </summary>
    /// <param name="allManifestsById">The manifests of the batch.</param>
    /// <param name="activeModIds">Ids of the active mods, regular and shared.</param>
    internal static (IReadOnlyList<ValidationError> MissingErrors, IReadOnlyList<ValidationWarning> MissingOptionalWarnings)
        CheckDependencyPresence(
            IReadOnlyDictionary<string, ModManifest> allManifestsById,
            IReadOnlySet<string>? activeModIds = null)
    {
        if (allManifestsById is null) throw new ArgumentNullException(nameof(allManifestsById));

        var errors = new List<ValidationError>();
        var warnings = new List<ValidationWarning>();

        foreach (ModManifest manifest in allManifestsById.Values)
        {
            foreach (ModDependency dep in manifest.Dependencies)
            {
                if (allManifestsById.ContainsKey(dep.ModId))
                    continue;
                if (activeModIds is not null && activeModIds.Contains(dep.ModId))
                    continue;

                if (dep.IsOptional)
                {
                    warnings.Add(new ValidationWarning(
                        manifest.Id,
                        $"Optional dependency '{dep.ModId}' for mod '{manifest.Id}' " +
                        "is neither active nor in the load batch; behavior may degrade.")
                    {
                        Kind = ValidationWarningKind.OptionalDependencyAbsent,
                        OtherModId = dep.ModId,
                    });
                }
                else
                {
                    errors.Add(new ValidationError(
                        manifest.Id,
                        ValidationErrorKind.MissingDependency,
                        $"Mod '{manifest.Id}' requires dependency '{dep.ModId}' " +
                        "which is neither active nor in the load batch.",
                        ConflictingModId: dep.ModId) { FileAtFault = true });
                }
            }
        }

        return (errors, warnings);
    }

    /// <summary>
    /// Orders manifests so that a dependency comes before its dependents (Kahn's algorithm). A
    /// dependency of a mod on itself, or on a manifest that is not being sorted, makes no edge.
    /// </summary>
    /// <param name="manifestsToSort">The manifests to order.</param>
    /// <param name="allManifestsById">
    /// Every manifest a dependency can point at, so that <paramref name="shouldIncludeEdge"/> can see
    /// its target.
    /// </param>
    /// <param name="shouldIncludeEdge">Whether a dependency (from, to) makes an edge.</param>
    /// <returns>
    /// The order, and one <see cref="ValidationErrorKind.CyclicDependency"/> error for each
    /// manifest that is in a cycle or depends on one. Those manifests are not in the order.
    /// </returns>
    internal static (IReadOnlyList<ModManifest> Sorted, IReadOnlyList<ValidationError> CycleErrors)
        TopoSortByPredicate(
            IReadOnlyList<ModManifest> manifestsToSort,
            IReadOnlyDictionary<string, ModManifest> allManifestsById,
            Func<ModManifest, ModManifest, bool> shouldIncludeEdge)
    {
        if (manifestsToSort is null) throw new ArgumentNullException(nameof(manifestsToSort));
        if (allManifestsById is null) throw new ArgumentNullException(nameof(allManifestsById));
        if (shouldIncludeEdge is null) throw new ArgumentNullException(nameof(shouldIncludeEdge));

        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var byId = new Dictionary<string, ModManifest>(StringComparer.Ordinal);

        foreach (ModManifest m in manifestsToSort)
        {
            inDegree[m.Id] = 0;
            dependents[m.Id] = new List<string>();
            byId[m.Id] = m;
        }

        foreach (ModManifest m in manifestsToSort)
        {
            foreach (ModDependency dep in m.Dependencies)
            {
                if (!allManifestsById.TryGetValue(dep.ModId, out ModManifest? depManifest))
                    continue;
                if (!shouldIncludeEdge(m, depManifest))
                    continue;
                if (!inDegree.ContainsKey(dep.ModId))
                    continue;
                if (StringComparer.Ordinal.Equals(dep.ModId, m.Id))
                    continue;
                dependents[dep.ModId].Add(m.Id);
                inDegree[m.Id]++;
            }
        }

        var queue = new Queue<string>();
        foreach (KeyValuePair<string, int> kvp in inDegree)
        {
            if (kvp.Value == 0) queue.Enqueue(kvp.Key);
        }

        var sortedIds = new List<string>(manifestsToSort.Count);
        while (queue.Count > 0)
        {
            string id = queue.Dequeue();
            sortedIds.Add(id);
            foreach (string dependent in dependents[id])
            {
                inDegree[dependent]--;
                if (inDegree[dependent] == 0)
                    queue.Enqueue(dependent);
            }
        }

        var sortedManifests = new List<ModManifest>(sortedIds.Count);
        foreach (string id in sortedIds)
            sortedManifests.Add(byId[id]);

        if (sortedIds.Count == manifestsToSort.Count)
            return (sortedManifests, Array.Empty<ValidationError>());

        var sortedSet = new HashSet<string>(sortedIds, StringComparer.Ordinal);
        var unprocessed = new List<string>();
        foreach (ModManifest m in manifestsToSort)
        {
            if (!sortedSet.Contains(m.Id)) unprocessed.Add(m.Id);
        }

        var errors = new List<ValidationError>(unprocessed.Count);
        foreach (string memberId in unprocessed)
        {
            var others = new List<string>(unprocessed.Count - 1);
            foreach (string otherId in unprocessed)
            {
                if (!StringComparer.Ordinal.Equals(otherId, memberId))
                    others.Add(otherId);
            }
            string otherList = others.Count == 0 ? "<none>" : string.Join(", ", others);
            errors.Add(new ValidationError(
                memberId,
                ValidationErrorKind.CyclicDependency,
                $"Mod '{memberId}' participates in a dependency cycle with: " +
                $"{otherList}. Cycles are forbidden (MOD_OS_ARCHITECTURE section 5.5, cycle " +
                "rules). " +
                $"Resolve by removing one of the dependency edges."));
        }

        return (sortedManifests, errors);
    }
}
