using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>Where the editing session of the mod menu is.</summary>
internal enum ModMenuState
{
    /// <summary>There is no session, and the simulation is not held.</summary>
    Closed,

    /// <summary>The simulation is asked to stand still, and its tick in progress has not ended.</summary>
    WaitingForTick,

    /// <summary>The player chooses.</summary>
    Editing,

    /// <summary>A commit changes the mods.</summary>
    Committing,
}

/// <summary>
/// The editing session behind the mod menu (MOD_OS_ARCHITECTURE section 9.2, hot reload through the
/// menu): <see cref="BeginEditing"/> holds the simulation, <see cref="Toggle"/> and <see cref="Reload"/> collect
/// the wishes of the player, and a commit or <see cref="Cancel"/> ends it and lets the simulation go on. It
/// holds no user interface.
///
/// <para>
/// It belongs to the thread that owns the mod set, which also draws, so nothing here waits:
/// <see cref="Update"/> is called once in each frame and does at most one step. Only <see cref="Commit"/> does all
/// of them at once, for a caller without a picture.
/// </para>
///
/// <para>
/// A commit that is refused leaves the session open and the simulation held, so that the player
/// can change the choice and try again.
/// </para>
///
/// <para>
/// While the player chooses, it looks whether other bytes lie on the disk than a loaded mod runs from
/// (<see cref="DiskVersions"/>), and the row of such a mod says so. When that changes, and after a refused commit, the
/// mods folder is read again, because a new version can need other mods. The choice stays.
/// </para>
///
/// <para>
/// A mod that discovery could not offer has no row, because there is no one manifest to show.
/// <see cref="DiscoveryProblems"/> says what is missing and why.
/// </para>
/// </summary>
internal sealed class ModMenuController : IModMenu
{
    private readonly ModIntegrationPipeline _pipeline;
    private readonly IModDiscoverer _discoverer;
    private readonly ISimulationHold? _hold;
    private readonly IReadOnlySet<string> _rootMods;
    private readonly DiskVersions _versions;

    // The mods that left at fault and may not be reloaded, from all sessions.
    private readonly HashSet<string> _spent = new(StringComparer.Ordinal);

    private ModMenuState _state;
    private ModChoice? _choice;
    private CommitRun? _commit;
    private long _stepEnded;
    private bool _isAbandoned;

    /// <summary>
    /// Called when a session that had begun has ended, after the simulation is let go. A refused commit does not
    /// end it. An exception of the hook is swallowed: the session is over all the same.
    /// </summary>
    internal Action? OnEditingEnded { get; set; }

    /// <param name="pipeline">Changes the mod set.</param>
    /// <param name="discoverer">Reads the mods folder, never while no session is open.</param>
    /// <param name="hold">Holds the simulation; null when there is none.</param>
    /// <param name="rootMods">The mods the distribution names, which cannot be taken out.</param>
    /// <param name="clock">Times the looks at the disk; the clock of the system when null.</param>
    /// <param name="files">The disk that is looked at for newer versions; that of the system when null.</param>
    public ModMenuController(
        ModIntegrationPipeline pipeline,
        IModDiscoverer discoverer,
        ISimulationHold? hold = null,
        IReadOnlyCollection<string>? rootMods = null,
        TimeProvider? clock = null,
        IModFiles? files = null)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _discoverer = discoverer ?? throw new ArgumentNullException(nameof(discoverer));
        _hold = hold;
        _rootMods = new HashSet<string>(rootMods ?? Array.Empty<string>(), StringComparer.Ordinal);
        _versions = new DiskVersions(_pipeline.StampOf, clock, files);
    }

    /// <summary>Where the session is.</summary>
    public ModMenuState State => _state;

    /// <summary>Whether a session is open and has its rows, also while a commit runs.</summary>
    public bool IsEditing => _state is ModMenuState.Editing or ModMenuState.Committing;

    /// <summary>
    /// Grows with every change of what this object shows, so that a screen is laid out again only then.
    /// </summary>
    public long Revision { get; private set; }

    /// <summary>
    /// Why the last <see cref="BeginEditing"/> opened no session: what the disk said. Null when it opened one.
    /// </summary>
    public string? OpenFailure { get; private set; }

    /// <summary>
    /// What was found in this session and cannot be loaded: an id that occurs more than once, a manifest
    /// that cannot be read. Empty without a session.
    /// </summary>
    public IReadOnlyList<ModDiscoveryProblem> DiscoveryProblems
        => _choice?.Discovery.Problems ?? Array.Empty<ModDiscoveryProblem>();

    /// <summary>
    /// The mods that are chosen, do not run and are gone from the disk. A commit warns of them and goes on without them.
    /// Empty without a session.
    /// </summary>
    public IReadOnlyList<string> ChosenButNotOnDisk => _choice?.ChosenButNotOnDisk ?? Array.Empty<string>();

    /// <summary>Where the commit is; null when none runs.</summary>
    public CommitProgress? Progress => _commit?.Progress;

    /// <summary>
    /// The result of the last commit, until the next one or the next session begins; null when there is none.
    /// </summary>
    public CommitResult? LastCommit { get; private set; }

    /// <summary>Always true: a commit changes the mods of the pipeline.</summary>
    public bool RunsAScene => true;

    /// <summary>
    /// Asks for a session with the active mods as the choice. The simulation is held at once, and the session
    /// is open when the tick in progress has ended: now, or in a later <see cref="Update"/>. Does nothing while a
    /// session is open or opens.
    /// </summary>
    public void BeginEditing()
    {
        if (_state != ModMenuState.Closed || _isAbandoned) return;

        OpenFailure = null;
        LastCommit = null;
        _hold?.Take();
        Enter(ModMenuState.WaitingForTick);
        Update();
    }

    /// <summary>
    /// Goes on with what is under way: opens the session when the simulation stands still, does one step of the
    /// commit, or looks at one mod on the disk while the player chooses. Call it once in each frame.
    /// </summary>
    public void Update()
    {
        if (_state == ModMenuState.WaitingForTick && (_hold is null || _hold.IsStill))
            Open();
        else if (_commit is { } run && Stopwatch.GetElapsedTime(_stepEnded) >= run.Progress.Step.Pause)
            Advance(run);
        else if (_state == ModMenuState.Editing)
            LookAtTheDisk();
    }

    /// <summary>
    /// Ends the session and drops the choice, or takes back the request for one. The mods at fault that a refused
    /// commit has unloaded stay unloaded. A commit that runs goes on to its end.
    /// </summary>
    public void Cancel()
    {
        if (_state == ModMenuState.WaitingForTick)
            Close();
        else if (_state == ModMenuState.Editing)
            EndSession();
    }

    /// <summary>
    /// Puts a mod into the choice or takes it out. The result says why it did not. The rules are checked here
    /// too, whatever the menu showed.
    /// </summary>
    /// <param name="modId">The mod.</param>
    /// <param name="withOthers">Whether the mods that have to change with it may.</param>
    public ToggleResult Toggle(string modId, bool withOthers = false)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (WhyNoChoice(modId) is { } refusal)
            return refusal;

        ModSwitch judged = _choice!.JudgeSwitch(modId);
        ToggleResult result = ResultOf(judged, withOthers);
        if (result == ToggleResult.Toggled)
        {
            _choice.Switch(modId);
            Revision++;
        }
        return result;
    }

    /// <summary>
    /// Marks an active mod for a reload in the same commit, or takes the mark away: the version that lies on the
    /// disk is loaded anew and takes the place of the one that runs. Taking a mod out and putting it back is none;
    /// that leaves it as it is.
    /// </summary>
    /// <param name="modId">The mod.</param>
    /// <param name="withOthers">Whether the mods that have to be loaded anew with it may.</param>
    public ToggleResult Reload(string modId, bool withOthers = false)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (WhyNoChoice(modId) is { } refusal)
            return refusal;
        if (_choice!.JudgeReload(modId) is not { } judged)
            return ToggleResult.UnknownMod;

        ToggleResult result = ResultOf(judged, withOthers);
        if (result == ToggleResult.Toggled)
        {
            _choice.Reload(modId);
            Revision++;
        }
        return result;
    }

    /// <summary>
    /// Whether <see cref="Toggle"/> would accept the mod, alone or with others. False without a session.
    /// </summary>
    public bool CanToggle(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return WhyNoChoice(modId) is null && _choice!.JudgeSwitch(modId).IsPossible;
    }

    /// <summary>
    /// One row for each mod the menu can show: the active ones first, then the others that
    /// discovery found.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no session.</exception>
    public IReadOnlyList<EditableModInfo> GetEditableState()
    {
        if (_choice is null)
            throw new InvalidOperationException(
                "GetEditableState requires an active editing session: call BeginEditing first");
        return _choice.Rows(_pipeline.GetLastFault, _versions.HasNewVersion);
    }

    /// <summary>The name of a loaded mod, or the id when it is not loaded or has no name. A session is not needed.</summary>
    public string NameOf(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        foreach (ActiveModInfo mod in _pipeline.GetActiveMods())
        {
            if (mod.ModId == modId && !string.IsNullOrWhiteSpace(mod.Manifest.Name))
                return mod.Manifest.Name;
        }
        return modId;
    }

    /// <summary>
    /// Begins to make the choice true, the mods at fault leaving with it. A commit that brings a mod in is one
    /// change: refused, it leaves the mods as they were, but those at fault. <see cref="Update"/> goes on with it,
    /// <see cref="Progress"/> says where it is, and <see cref="LastCommit"/> holds the result once
    /// <see cref="State"/> is no longer <see cref="ModMenuState.Committing"/>. False when the session cannot
    /// commit now, because it is not open or a commit runs.
    /// </summary>
    public bool BeginCommit()
    {
        if (_state != ModMenuState.Editing)
            return false;

        LastCommit = null;
        _commit = new CommitRun(_pipeline, _choice!);
        Enter(ModMenuState.Committing);
        return true;
    }

    /// <summary>
    /// The whole commit at once. The thread does nothing else until it is done, which can take seconds.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no session, or a commit runs.</exception>
    public CommitResult Commit()
    {
        if (!BeginCommit())
            throw new InvalidOperationException(
                "Commit requires an editing session that does not commit already: call BeginEditing first");

        CommitRun run = _commit!;
        while (Advance(run))
            Thread.Sleep(run.Progress.Step.Pause);
        return LastCommit!;
    }

    /// <summary>
    /// Ends everything that is under way, for the shutdown. A commit that has not exchanged the mods yet takes back
    /// what it had begun to load; one that has still releases the old versions. The simulation has ended by then, so it
    /// is not let go, and no session opens any more. Returns what went wrong.
    /// </summary>
    internal IReadOnlyList<ValidationWarning> Abandon()
    {
        IReadOnlyList<ValidationWarning> warnings = _commit?.Abandon() ?? Array.Empty<ValidationWarning>();
        _isAbandoned = true;
        _commit = null;
        _choice = null;
        Enter(ModMenuState.Closed);
        return warnings;
    }

    private void Open()
    {
        ModDiscovery discovery;
        try
        {
            discovery = _discoverer.Discover();
        }
        catch (Exception ex)
        {
            Close();
            if (ex is not (IOException or UnauthorizedAccessException))
                throw;
            OpenFailure = ExceptionText.Describe(ex);
            return;
        }

        _pipeline.Pause();
        _choice = new ModChoice(_pipeline, discovery, _rootMods, _spent);
        WatchTheLoaded();
        Enter(ModMenuState.Editing);
    }

    // A shared mod is loaded too, and a newer version of it waits for the next start.
    private void WatchTheLoaded()
    {
        var loaded = new List<string>();
        foreach (ActiveModInfo mod in _pipeline.GetActiveMods())
            loaded.Add(mod.ModId);
        foreach (ActiveModInfo mod in _pipeline.GetSharedMods())
            loaded.Add(mod.ModId);
        _versions.Watch(loaded);
    }

    private void LookAtTheDisk()
    {
        long before = _versions.Revision;
        _versions.Look();
        if (_versions.Revision == before)
            return;
        ReadTheFolderAgain(afterRefusal: false);
        Revision++;
    }

    private void ReadTheFolderAgain(bool afterRefusal)
    {
        ModDiscovery discovery = _choice!.Discovery;
        try
        {
            discovery = _discoverer.Discover();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The session goes on with what it knows; the commit reads the manifests once more.
        }
        _choice.Refresh(discovery, afterRefusal);
    }

    private bool Advance(CommitRun run)
    {
        bool goesOn = false;
        try
        {
            goesOn = run.Advance();
        }
        finally
        {
            _stepEnded = Stopwatch.GetTimestamp();
            Revision++;
            if (!goesOn)
                EndCommit(run.Result);
        }
        return goesOn;
    }

    private void EndCommit(CommitResult? result)
    {
        _commit = null;
        LastCommit = result;
        foreach (string modId in result?.UnloadedAtFault ?? Array.Empty<string>())
        {
            if (!_choice!.CanComeBack(modId))
                _spent.Add(modId);
        }

        if (result is { Success: true })
        {
            EndSession();
            return;
        }

        // A refused commit takes the mods at fault out all the same. With the old picture the next commit would take
        // one of them for active and not load it, and the mark of its files would stay. The disk can have been the
        // reason of the refusal.
        ReadTheFolderAgain(afterRefusal: true);
        WatchTheLoaded();
        Enter(ModMenuState.Editing);
    }

    private void EndSession()
    {
        _choice = null;
        _pipeline.Resume();
        Close();
        try
        {
            OnEditingEnded?.Invoke();
        }
        catch (Exception)
        {
            // The session is over without the hook.
        }
    }

    private void Close()
    {
        Enter(ModMenuState.Closed);
        _hold?.Release();
    }

    private void Enter(ModMenuState state)
    {
        _state = state;
        Revision++;
    }

    private ToggleResult? WhyNoChoice(string modId)
    {
        if (_state == ModMenuState.Closed)
            return ToggleResult.NoSession;
        if (_state != ModMenuState.Editing)
            return ToggleResult.Busy;
        if (_choice!.HasSwitch(modId))
            return null;
        return _choice.IsRepeated(modId) ? ToggleResult.RejectedRepeatedId : ToggleResult.UnknownMod;
    }

    /// <summary>The answer of a menu to a switch or a reload that was judged.</summary>
    internal static ToggleResult ResultOf(ModSwitch judged, bool withOthers)
    {
        if (judged.IsPossible)
            return judged.Others.Count == 0 || withOthers ? ToggleResult.Toggled : ToggleResult.NeedsOthers;

        return judged.Obstacles[0].Kind switch
        {
            SwitchObstacleKind.RootMod => ToggleResult.RejectedRootMod,
            SwitchObstacleKind.SharedBase => ToggleResult.RejectedSharedBase,
            SwitchObstacleKind.NeedsRestart or SwitchObstacleKind.AtFault => ToggleResult.RejectedHotReloadDisabled,
            SwitchObstacleKind.NeededByMod => ToggleResult.RejectedNeededByMod,
            SwitchObstacleKind.RepeatedId => ToggleResult.RejectedRepeatedId,
            SwitchObstacleKind.NotOnDisk => ToggleResult.RejectedNotOnDisk,
            SwitchObstacleKind.NeedsMod or SwitchObstacleKind.NeedsOtherVersion => ToggleResult.RejectedNeedsMod,
            _ => ToggleResult.RejectedDoesNotFit,
        };
    }
}
