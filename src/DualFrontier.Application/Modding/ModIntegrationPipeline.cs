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

    /// <summary>
    /// The active mods that left because the change went well, in the order in which they left. One that is in
    /// <see cref="LoadedModIds"/> too was exchanged for another version. Empty on a failure: then they run on.
    /// </summary>
    public IReadOnlyList<string> ReleasedModIds { get; init; } = Array.Empty<string>();

    /// <summary>
    /// True for a refusal that came when systems of the batch had already started. They have had the world, and what
    /// they wrote into it stays (MOD_OS_ARCHITECTURE section 8.3, the commit guarantee).
    /// </summary>
    public bool WorldMayHaveChanged { get; init; }

    /// <summary>
    /// The id that the pipeline found in each folder of the batch, by the path it was given. The folder can hold another
    /// mod than the caller saw there. A folder that was not reached or could not be read is absent, so this accuses
    /// nobody of what was not seen.
    /// </summary>
    internal IReadOnlyDictionary<string, string> IdsByPath { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Loads, validates, starts and unloads mods, and keeps the scheduler graph in step with the active
/// set.
///
/// <para>
/// <see cref="Apply"/> is one transaction (MOD_OS_ARCHITECTURE section 8.3, the commit guarantee).
/// What the manifests alone can refuse is refused before anything is unloaded or loaded. A batch that fails at any
/// stage is discarded: its registrations and load contexts go, the graph that ran before runs again, and no active
/// mod is touched. Three things outlive a refused batch: a shared mod, because the shared context lasts as long as
/// the session (section 5.2, the shared ALC), whatever its systems and world seeders wrote into the world before the
/// failure, and the events it had published.
/// </para>
///
/// <para>
/// Mods can leave with the same transaction, also for another version of themselves. What comes is loaded and
/// started beside what runs, and nothing of a mod that leaves is released before the commit
/// (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 1.1, atomic commit, best-effort reclaim). Until then such a mod is
/// only hidden: it neither answers a question of a new one nor stands in its way. A mod at fault is the exception.
/// It leaves first, and a refusal does not bring it back.
/// </para>
///
/// <para>
/// Unloading is best effort (section 9.4, the unload chain): a step that fails becomes a warning
/// and the later steps still run.
/// </para>
///
/// <para>
/// Both exist in two forms with one body. <see cref="Apply"/> and <see cref="UnloadMod"/> return when all is
/// done. <c>BeginApply</c> and <see cref="UnloadInSteps"/> give the thread back after each step, so that
/// the thread that draws can do the work. No other change can begin before such a one has ended.
/// </para>
/// </summary>
internal sealed class ModIntegrationPipeline : ILoadedMods
{
    // Stands for the mod in an error that belongs to the batch as a whole.
    private const string GraphPseudoId = "<graph>";
    private const string BatchPseudoId = "<batch>";
    private const string SharedPseudoId = "<shared>";

    private const int Step7TimeoutMs = 10_000;
    private const int Step7PollIntervalMs = 100;
    private const int Step7MaxIterations = Step7TimeoutMs / Step7PollIntervalMs;

    // A context goes only after several collections, with a pause for the finalizers between them.
    private const int LastLookMaxIterations = 20;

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
    private readonly List<LoadedSharedMod> _activeShared = new();
    private readonly VResourceCleanup _vResourceCleanup = new();
    private readonly ComponentTypeRegistry? _componentRegistry;

    // The mods that have left and may still be held by one that runs. The question for the memory of a mod cleans it.
    private readonly List<LeftMod> _left = new();

    // The mods that have left, or were refused behind their load, for the last look at the end of the session. What is
    // gone from memory is taken off when the next one comes on.
    private readonly List<(string ModId, WeakReference Context)> _mayBeInMemory = new();

    // Replaced as a whole by the commit of an apply, so that nobody sees half of it.
    private List<LoadedMod> _activeMods = new();

    // False until the first Resume, so a pipeline can load mods before a simulation exists.
    private bool _isRunning;

    // True while a change that is done in steps has not ended.
    private bool _isChanging;

    /// <summary>
    /// Called with the id of a mod that has left the session, by an unload or with a refused batch, and of one whose
    /// last fault has ended because the version at fault left while another one runs. Whoever keeps something about
    /// the fault of the mod outside the pipeline drops it here.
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
    /// leaves before the session ends (MOD_OS_ARCHITECTURE section 5.2, the shared ALC).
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
    public IReadOnlyList<string> GetModsAtFault()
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
    public IReadOnlyList<string> InOrderOfLeaving(IReadOnlyCollection<string> modIds)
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
    /// What the manifests on the disk say against a change with which <paramref name="leaving"/> and the mods at fault
    /// leave and <paramref name="modPaths"/> come in. Nothing is changed. Empty when only the change itself can show
    /// whether it works.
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
    public IReadOnlyList<ValidationError> JudgeManifests(
        IReadOnlyDictionary<string, ModManifest> arriving, IReadOnlyDictionary<string, ModManifest> staying)
        => ManifestRules.Judge(arriving, staying, _kernelCapabilities);

    /// <summary>
    /// The manifest that a mod on the disk would run with. It is not always the one that lies there: a shared mod
    /// that was loaded once stays loaded, also after a refused batch. Null when the id of the mod belongs to
    /// such a one from another place, so that only a restart frees it.
    /// </summary>
    public ModManifest? ManifestAtLoad(DiscoveredModInfo mod)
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
    public ModFault? GetLastFault(string modId) => _faultHandler.GetLastFault(modId);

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

        /// <summary>
        /// The other way round, and for every manifest that could be read, also of a mod that was refused for its id.
        /// The load reads the manifest again, and what it finds counts.
        /// </summary>
        internal Dictionary<string, string> IdsByPath { get; } = new(StringComparer.Ordinal);

        /// <summary>Those of them that the loader does not hold yet.</summary>
        internal HashSet<string> ToLoad { get; } = new(StringComparer.Ordinal);

        /// <summary>False as long as nothing but manifests was read.</summary>
        internal bool LoadingHasBegun { get; set; }

        internal List<LoadedMod> Mods { get; } = new();
        internal List<LoadedSharedMod> SharedMods { get; } = new();

        /// <summary>
        /// The active mods that leave when the batch is committed, in the order of leaving, each hidden from the
        /// batch. A refusal shows them again.
        /// </summary>
        internal List<LoadedMod> Hidden { get; } = new();

        /// <summary>Their ids. The batch may bring another version of any of them.</summary>
        internal HashSet<string> LeavingIds { get; } = new(StringComparer.Ordinal);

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
        internal List<ValidationWarning> Warnings { get; set; } = new();
        internal List<string> FailedPaths { get; } = new();
    }

    /// <summary>
    /// One apply that is done in steps, on the thread that owns the mod set. It ends by its last step or by
    /// <see cref="Abandon"/>, and until then nothing else may change the mod set.
    ///
    /// <para>
    /// It has two parts. The first ends with the commit or with a refusal. The second runs behind either: it
    /// releases what has left and waits for the memory, and nothing in it takes the commit back.
    /// </para>
    /// </summary>
    internal sealed class ApplyRun
    {
        private readonly ModIntegrationPipeline _pipeline;
        private IEnumerator<ModChangeStep>? _steps;
        private bool _isBehindTheDecision;

        internal ApplyRun(
            ModIntegrationPipeline pipeline, IReadOnlyList<string> modPaths, IReadOnlyCollection<string> leaving)
        {
            _pipeline = pipeline;
            _steps = pipeline.RunApplyStages(modPaths, leaving, this);
            pipeline._isChanging = true;
        }

        /// <summary>The step that the next <see cref="Advance"/> does, once the first one has returned true.</summary>
        internal ModChangeStep Next { get; private set; }

        /// <summary>The result; null until the run has ended, and for ever when it was abandoned.</summary>
        internal PipelineResult? Result { get; private set; }

        /// <summary>What the result will be; null until the batch is committed or refused.</summary>
        internal PipelineResult? Decided { get; set; }

        /// <summary>
        /// What a refusal has to take out of the session. Null while the mods at fault leave, which stands, and
        /// behind the commit, which stands too.
        /// </summary>
        internal ApplyBatch? Batch { get; set; }

        /// <summary>
        /// The mods that the commit has replaced or taken out and that are still to be released, in the order of
        /// leaving. Empty before the commit.
        /// </summary>
        internal List<LoadedMod> Leaving { get; } = new();

        /// <summary>The ids of those that are released.</summary>
        internal List<string> Released { get; } = new();

        internal List<string> UnloadedAtFault { get; } = new();

        /// <summary>The load contexts of the released mods, whose memory is to come back.</summary>
        internal List<(string ModId, WeakReference Context)> ReleasedContexts { get; } = new();

        /// <summary>
        /// The same for the mods at fault. They leave first, and a mod that leaves later can still hold what they gave
        /// it, so their memory is waited for behind its release.
        /// </summary>
        internal List<(string ModId, WeakReference Context)> DrainedContexts { get; } = new();

        internal List<ValidationWarning> Warnings { get; } = new();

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
                goesOn = MoveNext();
                if (!goesOn && !_isBehindTheDecision)
                {
                    _steps.Dispose();
                    _steps = _pipeline.RunReleaseStages(this);
                    _isBehindTheDecision = true;
                    goesOn = MoveNext();
                }
                Next = goesOn ? _steps.Current : default;
                if (!goesOn)
                    Result = Decided;
            }
            finally
            {
                if (!goesOn)
                    End();
            }
            return goesOn;
        }

        private bool MoveNext()
        {
            try
            {
                return _steps!.MoveNext();
            }
            catch (Exception ex) when (Batch is not null)
            {
                // Every stage reports the failures it expects. This is for one it did not, such as a
                // type of the mod that reflection cannot load: the batch must leave all the same.
                Decided = _pipeline.RefuseWhole(
                    this, BatchPseudoId, ValidationErrorKind.MissingDependency,
                    $"Apply failed: {ExceptionText.Describe(ex)}");
            }
            catch (Exception ex) when (Decided is not null)
            {
                Warnings.Add(new ValidationWarning(
                    BatchPseudoId,
                    $"What left with a change of the mods was not released cleanly: {ExceptionText.Describe(ex)}. " +
                    "The change itself stands.")
                {
                    Kind = ValidationWarningKind.UnloadIncomplete,
                });
                _pipeline.ReleaseAllThatLeft(this);
            }
            return false;
        }

        /// <summary>
        /// Gives the apply up between two steps. Before the commit the batch leaves as a refused one does, and what
        /// was to leave runs on. Behind it, what has left is released without a wait for its memory: its code still
        /// has to hear that it goes. What was unloaded stays unloaded. Returns what went wrong meanwhile.
        /// </summary>
        internal IReadOnlyList<ValidationWarning> Abandon()
        {
            if (_steps is null)
                return Array.Empty<ValidationWarning>();

            IReadOnlyList<ValidationWarning> warnings = Batch?.Warnings ?? Warnings;
            if (Batch is not null)
                _pipeline.DiscardBatch(Batch);
            _pipeline.ReleaseAllThatLeft(this);
            End();
            return warnings;
        }

        // Nothing of a mod may stay reachable from here: whoever drives the run can keep it.
        private void End()
        {
            _steps?.Dispose();
            _steps = null;
            Batch = null;
            Leaving.Clear();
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
    internal ApplyRun BeginApply(IReadOnlyList<string> modPaths) => BeginApply(modPaths, Array.Empty<string>());

    /// <summary>
    /// The same for a change with which mods leave. They run until the batch is committed, and are released behind
    /// that; a refusal leaves them as they are.
    /// </summary>
    /// <param name="modPaths">The mods that come in. Another version of a mod that leaves may be among them.</param>
    /// <param name="leaving">The ids of the mods that leave. One that is not active is passed over.</param>
    /// <exception cref="InvalidOperationException">
    /// <see cref="IsRunning"/> is true, or another change has not ended.
    /// </exception>
    internal ApplyRun BeginApply(IReadOnlyList<string> modPaths, IReadOnlyCollection<string> leaving)
    {
        if (modPaths is null) throw new ArgumentNullException(nameof(modPaths));
        if (leaving is null) throw new ArgumentNullException(nameof(leaving));
        RequireChangeable("applying mods");
        return new ApplyRun(this, modPaths, leaving);
    }

    private void RequireChangeable(string what)
    {
        if (_isRunning)
            throw new InvalidOperationException($"Pause the scheduler before {what}");
        if (_isChanging)
            throw new InvalidOperationException($"Another change of the mods must end before {what}");
    }

    /// <summary>
    /// The first part of an apply, up to its commit or its refusal. No local here may hold a mod that leaves: the
    /// iterator keeps its locals from step to step.
    /// </summary>
    private IEnumerator<ModChangeStep> RunApplyStages(
        IReadOnlyList<string> modPaths, IReadOnlyCollection<string> leaving, ApplyRun run)
    {
        var batch = new ApplyBatch();
        run.Batch = batch;
        IReadOnlyList<string> atFault = InOrderOfLeaving(GetModsAtFault());
        var gone = new HashSet<string>(InOrderOfLeaving(leaving), StringComparer.Ordinal);
        gone.UnionWith(atFault);
        ReadBatch(modPaths, gone, batch);
        if (batch.LoadErrors.Count > 0)
        {
            run.Decided = Refuse(run, batch.LoadErrors);
            yield break;
        }

        run.Batch = null;
        EndFaultsOfAbsentMods(run.Warnings);
        foreach (string faultedId in atFault)
        {
            yield return new ModChangeStep(ModChangeStage.Unloading, faultedId);
            run.UnloadedAtFault.Add(faultedId);
            DrainModAtFault(faultedId, run);
        }
        run.Warnings.AddRange(batch.Warnings);
        batch.Warnings = run.Warnings;
        run.Batch = batch;
        batch.GraphBefore = _scheduler.CurrentGraph;
        HideThoseThatLeave(leaving, batch);

        foreach (ModChangeStep step in LoadBatch(batch))
            yield return step;

        yield return new ModChangeStep(ModChangeStage.Checking, ModId: null);
        ValidationReport report = _validator.Validate(
            batch.Mods,
            _registry.GetCoreSystemInstances(),
            kernelCapabilities: _kernelCapabilities,
            sharedMods: batch.SharedMods,
            activeMods: ModsThatStay(batch),
            activeSharedMods: _activeShared);
        batch.Warnings.AddRange(report.Warnings);

        if (!report.IsValid || batch.LoadErrors.Count > 0)
        {
            var errors = new List<ValidationError>(batch.LoadErrors);
            errors.AddRange(report.Errors);
            run.Decided = Refuse(run, errors);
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
            run.Decided = Refuse(run, initErrors);
            yield break;
        }

        yield return new ModChangeStep(ModChangeStage.Scheduling, ModId: null);
        run.Decided = InstallGraphWith(run);
        if (run.Decided is not null)
            yield break;

        for (int i = 0; i < batch.Mods.Count; i++)
        {
            foreach (Action<ISystemContext> seed in batch.Mods[i].Unit!.TakeSeeders())
            {
                yield return new ModChangeStep(ModChangeStage.Seeding, batch.Mods[i].ModId);
                run.Decided = RunWorldSeeder(run, batch.Mods[i], seed);
                if (run.Decided is not null)
                    yield break;
            }
        }

        Commit(run);
    }

    /// <summary>
    /// The second part of an apply: releases what the commit has replaced or taken out, then waits for the memory of
    /// all that left, but not of a mod that is held by right (<see cref="IsHeldByRight"/>). A refused apply has only
    /// the mods at fault to wait for.
    /// </summary>
    private IEnumerator<ModChangeStep> RunReleaseStages(ApplyRun run)
    {
        while (run.Leaving.Count > 0)
        {
            yield return new ModChangeStep(ModChangeStage.Unloading, run.Leaving[0].ModId);
            ReleaseNextThatLeft(run);
        }

        foreach ((string modId, WeakReference context) in run.ReleasedContexts)
        {
            if (IsHeldByRight(modId, run.Decided!.LoadedModIds))
                continue;
            foreach (ModChangeStep step in WaitForMemory(modId, context, run.Warnings))
                yield return step;
        }
        foreach ((string modId, WeakReference context) in run.DrainedContexts)
        {
            if (IsHeldByRight(modId, run.Decided!.LoadedModIds))
                continue;
            foreach (ModChangeStep step in WaitForMemory(modId, context, run.Warnings))
                yield return step;
        }
    }

    /// <summary>
    /// Hides every active mod among <paramref name="leaving"/> from the batch that is to come: in the contract
    /// store, in the claims of the registry and in the ledger. Its handlers stay on the bus.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void HideThoseThatLeave(IReadOnlyCollection<string> leaving, ApplyBatch batch)
    {
        _contractStore.BeginHiding();
        foreach (string modId in InOrderOfLeaving(leaving))
        {
            LoadedMod mod = FindActiveMod(modId)!;
            batch.LeavingIds.Add(modId);
            batch.Hidden.Add(mod);
            _contractStore.Hide(modId, mod.Load);
            _registry.Hide(mod.Unit!);
            _kernelCapabilities.Hide(OwnerOf(modId), mod.Load);
        }
    }

    /// <summary>
    /// Takes <see cref="HideThoseThatLeave"/> back. The batch must have left: a contract of it would stand in the way.
    /// Each mod is shown whatever became of the others.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ShowAgain(ApplyBatch batch)
    {
        foreach (LoadedMod mod in batch.Hidden)
        {
            _registry.Show(mod.Unit!);
            _kernelCapabilities.Show(OwnerOf(mod.ModId), mod.Load);
            try
            {
                _contractStore.Show(mod.ModId, mod.Load);
            }
            catch (Exception ex)
            {
                batch.Warnings.Add(new ValidationWarning(
                    mod.ModId,
                    $"Mod '{mod.ModId}' runs on, but its contracts are not given out any more: {ExceptionText.Describe(ex)}"));
            }
        }
        batch.Hidden.Clear();
        batch.LeavingIds.Clear();
    }

    /// <summary>
    /// The commit: the new mods are active, and what was hidden from them is to be released. From here on nothing can
    /// fail the apply and nothing goes back, so the graph from before is let go.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Commit(ApplyRun run)
    {
        ApplyBatch batch = run.Batch!;
        List<LoadedMod> activeNow = ModsAfter(batch);

        _activeMods = activeNow;
        run.Batch = null;
        run.Leaving.AddRange(batch.Hidden);
        batch.Hidden.Clear();
        batch.GraphBefore = null;
        run.Decided = new PipelineResult(
            Success: true,
            Errors: Array.Empty<ValidationError>(),
            LoadedModIds: CollectModIds(batch.Mods),
            FailedModIds: Array.Empty<string>())
        {
            Warnings = run.Warnings,
            UnloadedAtFault = run.UnloadedAtFault,
            ReleasedModIds = run.Released,
            IdsByPath = batch.IdsByPath,
        };

        foreach (LoadedMod mod in batch.Mods)
        {
            if (ReferenceEquals(_loader.TryGetCandidate(mod.ModId), mod))
                _loader.Promote(mod.ModId);
            _faultHandler.ForgetEndedFault(mod.ModId);
        }
        foreach (LoadedSharedMod shared in batch.SharedMods)
        {
            if (!_activeShared.Contains(shared))
                _activeShared.Add(shared);
        }
    }

    private List<LoadedMod> ModsThatStay(ApplyBatch batch)
    {
        var staying = new List<LoadedMod>(_activeMods.Count);
        foreach (LoadedMod mod in _activeMods)
        {
            if (!batch.LeavingIds.Contains(mod.ModId))
                staying.Add(mod);
        }
        return staying;
    }

    /// <summary>The mods that are active once the batch is committed, those of the batch last.</summary>
    private List<LoadedMod> ModsAfter(ApplyBatch batch)
    {
        List<LoadedMod> after = ModsThatStay(batch);
        after.AddRange(batch.Mods);
        return after;
    }

    /// <summary>
    /// Whether an active mod names <paramref name="modId"/>, which has left, among its dependencies, directly or
    /// through a mod that has left too and is still in memory. The active mod holds by right what it was given, and
    /// with it what the giver had from others. So the memory comes back only when it leaves too, and nothing has
    /// leaked. Every other mod that has left is forgotten here.
    /// </summary>
    /// <param name="modId">The mod that has left.</param>
    /// <param name="arrived">The mods that came with the same change. They never met the one that has left.</param>
    private bool IsHeldByRight(string modId, IReadOnlyList<string> arrived)
    {
        var needed = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedMod mod in _activeMods)
        {
            if (!Contains(arrived, mod.ModId))
                needed.UnionWith(NeedsOf(mod.Manifest));
        }

        // Each round but the last takes at least one mod off the list.
        var held = new List<LeftMod>();
        bool hasGrown = true;
        while (hasGrown)
        {
            hasGrown = false;
            for (int i = _left.Count - 1; i >= 0; i--)
            {
                LeftMod left = _left[i];
                if (!needed.Contains(left.ModId))
                    continue;
                _left.RemoveAt(i);
                if (!left.Context.IsAlive)
                    continue;
                held.Add(left);
                needed.UnionWith(left.Needs);
                hasGrown = true;
            }
        }
        _left.Clear();
        _left.AddRange(held);
        return needed.Contains(modId);
    }

    private static string[] NeedsOf(ModManifest manifest)
    {
        var needs = new string[manifest.Dependencies.Count];
        for (int i = 0; i < needs.Length; i++)
            needs[i] = manifest.Dependencies[i].ModId;
        return needs;
    }

    /// <summary>What is kept of a mod that has left: words, and a reference that does not hold it.</summary>
    private readonly record struct LeftMod(string ModId, string[] Needs, WeakReference Context);

    private static bool Contains(IReadOnlyList<string> modIds, string modId)
    {
        foreach (string one in modIds)
        {
            if (StringComparer.Ordinal.Equals(one, modId))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Builds the graph with the mods of the batch and initializes their systems. Returns the refusal when that
    /// does not work, and null when the graph is installed.
    /// </summary>
    private PipelineResult? InstallGraphWith(ApplyRun run)
    {
        ApplyBatch batch = run.Batch!;
        List<LoadedMod> modsAfter = ModsAfter(batch);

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
            _scheduler.Rebuild(graph.GetPhases(), SystemMetadataBuilder.Build(_registry, UnitsOf(modsAfter)));
        }
        catch (Exception ex)
        {
            string culprit = (ex as SystemInitializeException)?.ModId ?? GraphPseudoId;
            return RefuseWhole(run, culprit, ValidationErrorKind.MissingDependency,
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
            // An id in place of a path names a mod the loader already holds: another version of a loaded one first.
            LoadedMod? candidate = _loader.TryGetCandidate(path);
            LoadedMod? preloaded = candidate ?? _loader.TryGetLoaded(path);
            bool isLeaving = candidate is null && preloaded is not null && gone.Contains(preloaded.ModId);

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
            batch.IdsByPath[path] = id;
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
    private Dictionary<string, ModManifest> ManifestsBeside(ApplyBatch batch, IReadOnlySet<string> leaving)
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
        Dictionary<string, ModManifest> staying = ManifestsBeside(batch, batch.LeavingIds);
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
            LoadRegularMod(batch.Paths[manifest.Id], manifest.Id, AbsentOptional(manifest, known), batch);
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
    /// Names the loaded mod that holds <paramref name="id"/>, or returns null when the id is free. A dependency, a
    /// capability and the identity of a component name a mod by its id, so two mods that stay under one id would be
    /// one to them (MOD_OS_ARCHITECTURE section 1.5, one mod per id).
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
            batch.IdsByPath[path] = shared.ModId;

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

    private void LoadRegularMod(string path, string modId, IReadOnlyList<string> absentOptional, ApplyBatch batch)
    {
        try
        {
            LoadedMod mod = _loader.LoadRegularMod(
                path, _sharedAlc, absentOptional, besideTheLoaded: batch.LeavingIds.Contains(modId));
            batch.Mods.Add(mod);
            batch.IdsByPath[path] = mod.ModId;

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
                    _kernelCapabilities.RegisterOwner(OwnerOf(mod.ModId), mod.Load, assembly);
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
    /// Opens the unit of a mod of the batch, calls <c>IMod.Initialize</c> and gives its components their native ids.
    /// </summary>
    private void InitializeMod(LoadedMod mod, ApplyBatch batch, List<ValidationError> errors)
    {
        ModSubScheduler unit = _registry.Open(mod.ModId, mod.Load);
        mod.Unit = unit;
        var api = new RestrictedModApi(
            mod.ModId, mod.Manifest, _registry, unit, _contractStore, _services, _kernelCapabilities,
            ownContext: _scheduler.ContextOfMod(NameOutsideSystems(mod), mod.ModId, mod.Load, unit));
        mod.Api = api;
        unit.Api = api;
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
            RegisterModComponents(unit, batch.NewComponentRows);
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
    private void RegisterModComponents(ModSubScheduler unit, List<KeyValuePair<string, Type>> newRows)
    {
        string owner = OwnerOf(unit.ModId);
        foreach (Type componentType in unit.ComponentTypes)
        {
            if (!componentType.IsValueType)
                continue;

            if (_componentRegistry is null)
            {
                throw new InvalidOperationException(
                    $"Mod '{unit.ModId}' claims Path α component '{componentType.FullName}', but this " +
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

    // What a report calls the code of a mod that no system runs.
    private static string NameOutsideSystems(LoadedMod mod) => $"{mod.ModId} (outside its systems)";

    /// <summary>
    /// Runs a queued world seeder, after the systems have subscribed and before the first tick.
    /// A throw is not contained the way a tick fault is: a half-seeded world is a broken game and
    /// not a degraded one, so the batch is refused, and the refusal is what this returns then.
    /// </summary>
    private PipelineResult? RunWorldSeeder(ApplyRun run, LoadedMod mod, Action<ISystemContext> seed)
    {
        string modId = mod.ModId;
        SystemContextView view = _registry.CreateSeederView(mod.Unit!);
        try
        {
            _scheduler.RunOutsideGraph($"{modId}.worldSeeder", SystemOrigin.Mod, modId,
                () => seed(view), mod.Load, mod.Unit);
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
        run.Batch = null;
        return new PipelineResult(
            Success: false,
            Errors: errors,
            LoadedModIds: Array.Empty<string>(),
            FailedModIds: failedModIds)
        {
            Warnings = batch.Warnings,
            UnloadedAtFault = run.UnloadedAtFault,
            WorldMayHaveChanged = batch.CodeHasHadTheWorld,
            IdsByPath = batch.IdsByPath,
        };
    }

    /// <summary>
    /// Takes a refused batch out of the session. The old graph comes back first, so the scheduler
    /// never holds a system whose mod is going; the mods leave in reverse load order, so a dependent
    /// leaves before what it depends on. Last, what the batch was to replace is shown again.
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
            NoteThatItMayStayInMemory(mod.ModId, new WeakReference(mod.Context));
            Departure departure = DepartureOf(mod, "a refused version of ", batch.Warnings);
            ReleaseRegistrations(mod, departure);
            UnloadCode(mod, departure);

            // Its code may have faulted inside this Apply.
            EndFaults(departure);
        }
        ShowAgain(batch);
    }

    /// <summary>
    /// Releases the first mod of <see cref="ApplyRun.Leaving"/>, of which the commit has made an earlier version or no
    /// mod at all. It is off the list before anything of it is touched, so that nothing is released twice. Not
    /// inlined, so that no frame keeps the mod reachable while its memory is waited for.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ReleaseNextThatLeft(ApplyRun run)
    {
        LoadedMod mod = run.Leaving[0];
        run.Leaving.RemoveAt(0);
        run.Released.Add(mod.ModId);
        run.ReleasedContexts.Add((mod.ModId, NoteThatItLeaves(mod)));

        Departure departure = DepartureOf(mod, "an earlier version of ", run.Warnings);
        ReleaseRegistrations(mod, departure);
        UnloadCode(mod, departure);
        EndFaults(departure);
    }

    private void ReleaseAllThatLeft(ApplyRun run)
    {
        while (run.Leaving.Count > 0)
            ReleaseNextThatLeft(run);
    }

    /// <summary>
    /// Unloads a mod at fault for an apply. Its memory is not waited for here: a mod that leaves later in the same
    /// apply can still hold what this one gave it. Not inlined, for the reason
    /// <see cref="ReleaseNextThatLeft"/> gives.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DrainModAtFault(string modId, ApplyRun run)
    {
        WeakReference? context = RunUnloadSteps1Through6AndCaptureAlc(modId, run.Warnings);
        ForgetFault(modId, run.Warnings);
        if (context is not null)
            run.DrainedContexts.Add((modId, context));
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
    /// The unload chain (MOD_OS_ARCHITECTURE section 9.4, the unload chain) for a mod that leaves without a
    /// successor. Its step 7 asks whether the collector has released the load context, and warns when it has not
    /// within the timeout, which means that something still refers to the mod. It is left out for a mod that is held
    /// by right (<see cref="IsHeldByRight"/>).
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

        if (alcRef is null || IsHeldByRight(modId, Array.Empty<string>()))
            yield break;

        foreach (ModChangeStep step in WaitForMemory(modId, alcRef, warnings))
            yield return step;
    }

    /// <summary>
    /// Step 7 of the unload chain for a load context whose unload has begun. While another version of the mod runs,
    /// the warning is about the earlier one.
    /// </summary>
    private IEnumerable<ModChangeStep> WaitForMemory(string modId, WeakReference alcRef, List<ValidationWarning> warnings)
    {
        for (int i = 0; i < Step7MaxIterations; i++)
        {
            TimeSpan pause = i == 0 ? TimeSpan.Zero : i == 1 ? Step7FirstPause : Step7Pause;
            yield return new ModChangeStep(ModChangeStage.WaitingForMemory, modId, pause);
            GC.Collect();
            if (!alcRef.IsAlive)
                yield break;
        }

        bool idStays = FindActiveMod(modId) is not null;
        warnings.Add(new ValidationWarning(
            modId,
            $"ModUnloadTimeout: {(idStays ? "an earlier version of " : "")}mod '{modId}' assembly load context did not " +
            $"release within {Step7TimeoutMs} ms after Unload (MOD_OS_ARCHITECTURE section 9.4, " +
            "the unload chain: step 7). " +
            (idStays
                ? "The version that is active now is not affected; restart the game to fully reclaim memory."
                : "The mod has been removed from the active set; restart the game to fully reclaim memory."))
        {
            Kind = ValidationWarningKind.MemoryNotReleased,
        });
    }

    /// <summary>
    /// Ends the faults of a load that has left. While another load of the mod is active, the skip in the scheduler
    /// and what the host keeps go by the id of both, so they end only when that one has no fault of its own.
    /// </summary>
    private void EndFaults(Departure departure)
    {
        _faultHandler.EndFaultsOf(departure.ModId, departure.Load, keepRecord: !departure.IdStays);
        if (!departure.IdStays)
        {
            ForgetFault(departure.ModId, departure.Warnings);
            return;
        }
        if (_faultHandler.HasFault(departure.ModId))
            return;
        _scheduler.ReleaseQuarantine(departure.ModId);
        TellTheHost(departure.ModId, departure.Warnings);
    }

    /// <summary>
    /// Ends the fault of a mod that has left: the skip in the scheduler, the record in the fault
    /// handler, and what the owner of <see cref="OnModReleased"/> keeps.
    /// </summary>
    private void ForgetFault(string modId, List<ValidationWarning> warnings)
    {
        _scheduler.ReleaseQuarantine(modId);
        _faultHandler.ClearFault(modId);
        TellTheHost(modId, warnings);
    }

    private void TellTheHost(string modId, List<ValidationWarning> warnings)
    {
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

        Departure departure = new(modId, mod.Load, "", IdStays: false, warnings);
        ReleaseRegistrations(mod, departure);

        // The graph loses the systems of the mod before their assembly unloads.
        TryUnloadStep(4, departure, () =>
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

        UnloadCode(mod, departure);

        WeakReference alcRef = NoteThatItLeaves(mod);
        _activeMods.Remove(mod);
        _faultHandler.EndFaultsOf(modId, mod.Load, keepRecord: true);

        return alcRef;
    }

    /// <summary>
    /// Which load leaves, and how a warning about it speaks. It holds no mod.
    /// </summary>
    /// <param name="ModId">The mod.</param>
    /// <param name="Load">Its load.</param>
    /// <param name="Version">
    /// What stands before the name of the mod, when another version of it is the active one; empty otherwise.
    /// </param>
    /// <param name="IdStays">
    /// Whether another load of the mod is active. Then only what this load registered may go: what the host and the
    /// native side keep by the id is that of the other one too.
    /// </param>
    /// <param name="Warnings">Receives one warning for each step that failed.</param>
    private readonly record struct Departure(
        string ModId, int Load, string Version, bool IdStays, List<ValidationWarning> Warnings);

    private Departure DepartureOf(LoadedMod mod, string version, List<ValidationWarning> warnings)
    {
        bool idStays = FindActiveMod(mod.ModId) is not null;
        return new Departure(mod.ModId, mod.Load, idStays ? version : "", idStays, warnings);
    }

    /// <summary>
    /// Steps 1 to 3.6 of the unload chain: takes back everything this load of a mod can have registered with the
    /// host. The unload of an active mod, the release behind a commit and the discard of a refused batch share it, so
    /// that a new kind of registration is released on every way out. Each step does nothing for a mod that did
    /// not get that far. Not inlined, for the reason <see cref="UnloadMod"/> gives.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ReleaseRegistrations(LoadedMod mod, Departure departure)
    {
        string modId = mod.ModId;
        int load = mod.Load;

        // First, so that no code of the mod that still runs can put back what the steps take out.
        mod.Api?.Close();

        // The second takes what a system has subscribed past the API of its mod, where nothing records it.
        TryUnloadStep(1, departure, () => mod.Api?.UnsubscribeAll());
        TryUnloadStep(1, departure, () => _services.DropHandlersOf(modId, load));
        TryUnloadStep(2, departure, () => _contractStore.RevokeAll(modId, load));
        TryUnloadStep(25, departure, () => _kernelCapabilities.RemoveOwner(OwnerOf(modId), load));

        // A mod without a unit was never initialized, so no code of it can have registered anything more. The
        // native primitive refuses concurrent callers, so it is not called for nothing.
        if (mod.Unit is { } unit)
        {
            TryUnloadStep(3, departure, () => _registry.Close(unit));
            if (!departure.IdStays)
                TryUnloadStep(35, departure, () => ReleaseNativeState(modId, departure.Warnings));
            TryUnloadStep(35, departure, () => RunAsTheMod(mod, () => _registry.TearDown(unit)));
            foreach ((string system, string text) in unit.ThrownInTeardown)
                WarnOfAThrow(departure, $"OnDispose of system '{system}'", text);
        }

        if (!departure.IdStays)
            TryUnloadStep(36, departure, () => ReleaseGpuResources(modId, departure.Warnings));
    }

    /// <summary>
    /// Step 6 of the unload chain, and after it the queued events and the handlers of the load: <c>OnDispose</c> of
    /// its systems and <c>IMod.Unload</c> can both have left some, on the bus itself, which no closed API guards. Not
    /// inlined, for the reason <see cref="UnloadMod"/> gives.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UnloadCode(LoadedMod mod, Departure departure)
    {
        TryUnloadStep(6, departure, () => RunAsTheMod(
            mod, () => _loader.Unload(mod, text => WarnOfAThrow(departure, "IMod.Unload", text))));
        TryUnloadStep(6, departure, () => _services.DropDeferredOf(departure.ModId, departure.Load));
        TryUnloadStep(6, departure, () => _services.DropHandlersOf(departure.ModId, departure.Load));
    }

    /// <summary>
    /// Says that the last code of a mod threw. Its author hears of it nowhere else, because the unload goes on.
    /// </summary>
    private static void WarnOfAThrow(Departure departure, string what, string text)
        => departure.Warnings.Add(new ValidationWarning(
            departure.ModId,
            $"{what} of {departure.Version}mod '{departure.ModId}' threw: {text}. The unload went on, and what this " +
            "code was still to take back may have stayed (MOD_OS_ARCHITECTURE section 9.4, the unload chain).")
        {
            Kind = ValidationWarningKind.UnloadIncomplete,
        });

    /// <summary>
    /// Runs the last code of a mod in a context of its load. The bus reads there whose events it queues and whose
    /// handlers it takes off; without it they would be nobody's, or those of the version that runs.
    /// </summary>
    private void RunAsTheMod(LoadedMod mod, Action body)
        => _scheduler.RunOutsideGraph(
            NameOutsideSystems(mod), SystemOrigin.Mod, mod.ModId, body, mod.Load, mod.Unit);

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
    /// first. Returns the warnings of all of them. The shared mods stay until <see cref="ReleaseShared"/>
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

    /// <summary>
    /// Makes <paramref name="warnings"/> name each mod that has left during the session and is still in memory, and no
    /// other, for the end of it, once <see cref="ReleaseShared"/> has let go of what a shared mod held of a regular one.
    /// An unload that was given up between its steps has not waited for the memory, and neither has a refusal or the
    /// unload of a mod that another one held by right; and what step 7 waited for in vain can have gone since then. All
    /// of them together get a moment, and not the timeout of step 7 each.
    /// </summary>
    internal void NameThoseStillInMemory(List<ValidationWarning> warnings)
    {
        if (warnings is null) throw new ArgumentNullException(nameof(warnings));

        _mayBeInMemory.RemoveAll(static mod => !mod.Context.IsAlive);
        for (int i = 0; i < LastLookMaxIterations && _mayBeInMemory.Count > 0; i++)
        {
            Thread.Sleep(i == 0 ? TimeSpan.Zero : Step7FirstPause);
            GC.Collect();
            _mayBeInMemory.RemoveAll(static mod => !mod.Context.IsAlive);
        }

        var unnamed = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string modId, WeakReference _) in _mayBeInMemory)
            unnamed.Add(modId);
        warnings.RemoveAll(
            warning => warning.Kind == ValidationWarningKind.MemoryNotReleased && !unnamed.Contains(warning.ModId));
        foreach (ValidationWarning warning in warnings)
        {
            if (warning.Kind == ValidationWarningKind.MemoryNotReleased)
                unnamed.Remove(warning.ModId);
        }

        foreach ((string modId, WeakReference _) in _mayBeInMemory)
        {
            if (!unnamed.Remove(modId))
                continue;
            warnings.Add(new ValidationWarning(
                modId,
                $"Mod '{modId}' left during the session, and its assembly load context is still in memory at the end " +
                "(MOD_OS_ARCHITECTURE section 9.4, the unload chain: step 7). Something still refers to it; restart " +
                "the game to reclaim the memory.")
            {
                Kind = ValidationWarningKind.MemoryNotReleased,
            });
        }
        _mayBeInMemory.Clear();
    }

    /// <summary>
    /// Gives the shared context back, for the end of the session, once <see cref="UnloadAll"/> has taken out the
    /// regular mods. No mod can be loaded afterwards. A failure costs memory and nothing else, so it is a warning.
    /// </summary>
    internal void ReleaseShared(List<ValidationWarning> warnings)
    {
        if (warnings is null) throw new ArgumentNullException(nameof(warnings));

        _activeShared.Clear();
        _loader.ForgetShared();
        try
        {
            _sharedAlc.Release();
        }
        catch (Exception ex)
        {
            // A handler of the Unloading event of the context can throw, and a mod can have put one there.
            warnings.Add(new ValidationWarning(
                SharedPseudoId,
                $"The load context of the shared mods was not released cleanly: {ExceptionText.Describe(ex)}")
            {
                Kind = ValidationWarningKind.UnloadIncomplete,
            });
        }
    }

    private IReadOnlyList<string> SnapshotActiveModIds() => InOrderOfLeaving(CollectModIds(_activeMods));

    /// <summary>Builds the graph for <paramref name="mods"/> and hands it to the scheduler.</summary>
    private void InstallGraph(IReadOnlyList<LoadedMod> mods)
        => _scheduler.Rebuild(
            BuildGraph(mods).GetPhases(), SystemMetadataBuilder.Build(_registry, UnitsOf(mods)));

    private static List<ModSubScheduler> UnitsOf(IReadOnlyList<LoadedMod> mods)
    {
        var units = new List<ModSubScheduler>(mods.Count);
        foreach (LoadedMod mod in mods)
        {
            if (mod.Unit is not null)
                units.Add(mod.Unit);
        }
        return units;
    }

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
    /// Builds the graph of the core systems and those of <paramref name="mods"/>, except the core systems that one
    /// of these mods replaces (MOD_OS_ARCHITECTURE section 6.1, explicit replaces). The registry keeps a replaced
    /// system and the systems of a version that leaves, so <paramref name="mods"/> must name every mod that will be
    /// active and none beside.
    /// </summary>
    private DependencyGraph BuildGraph(IReadOnlyList<LoadedMod> mods)
    {
        HashSet<string> replacedFqns = CollectReplacedFqns(mods);
        var graph = new DependencyGraph();
        foreach (SystemRegistration registration in _registry.SystemsOf(UnitsOf(mods)))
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
    private static void TryUnloadStep(int stepNumber, Departure departure, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            departure.Warnings.Add(new ValidationWarning(
                departure.ModId,
                $"Unload step {stepNumber} failed for {departure.Version}mod '{departure.ModId}': " +
                $"{ExceptionText.Describe(ex)}. " +
                "Unload is best effort (MOD_OS_ARCHITECTURE section 9.4, the unload chain): " +
                "the later steps ran all the same, " +
                (departure.IdStays ? "and the version that is active is not affected." : "and the mod is not active."))
            {
                Kind = ValidationWarningKind.UnloadIncomplete,
            });
        }
    }

    /// <summary>
    /// Notes a mod for <see cref="IsHeldByRight"/> and gives the reference that step 7 asks. Not inlined, so that the
    /// context appears in no frame that lives through step 7.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference NoteThatItLeaves(LoadedMod mod)
    {
        var context = new WeakReference(mod.Context);
        _left.Add(new LeftMod(mod.ModId, NeedsOf(mod.Manifest), context));
        NoteThatItMayStayInMemory(mod.ModId, context);
        return context;
    }

    private void NoteThatItMayStayInMemory(string modId, WeakReference context)
    {
        _mayBeInMemory.RemoveAll(static mod => !mod.Context.IsAlive);
        _mayBeInMemory.Add((modId, context));
    }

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
                    errors.Add(MissingDependency(manifest.Id, dep.ModId));
                }
            }
        }

        return (errors, warnings);
    }

    /// <summary>The error of a required dependency that is absent, whoever finds it.</summary>
    internal static ValidationError MissingDependency(string modId, string absentModId) => new(
        modId,
        ValidationErrorKind.MissingDependency,
        $"Mod '{modId}' requires dependency '{absentModId}' " +
        "which is neither active nor in the load batch.",
        ConflictingModId: absentModId) { FileAtFault = true };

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

        // Each error names all the others, so what stands before and behind a member is cut out of one list.
        const string Between = ", ";
        string all = string.Join(Between, unprocessed);
        int begin = 0;
        var errors = new List<ValidationError>(unprocessed.Count);
        foreach (string memberId in unprocessed)
        {
            int next = begin + memberId.Length + Between.Length;
            string otherList = unprocessed.Count == 1 ? "<none>"
                : next > all.Length ? all[..(begin - Between.Length)]
                : string.Concat(all.AsSpan(0, begin), all.AsSpan(next));
            begin = next;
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
