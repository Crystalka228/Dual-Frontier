using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The editing session behind the mod menu (MOD_OS_ARCHITECTURE section 9.2, hot reload through the
/// menu): <see cref="BeginEditing"/> pauses, <see cref="Toggle"/> collects the wishes of the player,
/// and <see cref="Commit"/> or <see cref="Cancel"/> ends it and resumes. It holds no user interface.
///
/// <para>
/// A commit that is refused leaves the session open and the simulation paused, so that the player
/// can change the choice and try again.
/// </para>
///
/// <para>
/// An active mod whose manifest says <c>hotReload: false</c> cannot be taken out (section 9.7,
/// hot-reload-disabled mods). One that is not active can be put in, because a first load is not a
/// reload.
/// </para>
///
/// <para>
/// A mod that discovery could not offer has no row, because there is no one manifest to show.
/// <see cref="DiscoveryProblems"/> says what is missing and why.
/// </para>
/// </summary>
internal sealed class ModMenuController
{
    private readonly ModIntegrationPipeline _pipeline;
    private readonly IModDiscoverer _discoverer;

    private bool _isEditing;
    private HashSet<string>? _pendingActiveIds;

    // What the pipeline has active, as of the last change this session made to it.
    private Dictionary<string, ActiveModInfo>? _active;
    private Dictionary<string, DiscoveredModInfo>? _sessionDiscovered;
    private ModDiscovery? _discovery;

    /// <summary>
    /// Called when editing begins, after the pipeline is paused. The composer pauses the loop here,
    /// because the flag of the pipeline does not stop it. An exception of the hook is swallowed: it
    /// must not leave the session half open.
    /// </summary>
    internal Action? OnEditingBegan { get; set; }

    /// <summary>
    /// Called when editing has ended, after the pipeline is resumed. A refused commit does not end
    /// it. An exception of the hook is swallowed.
    /// </summary>
    internal Action? OnEditingEnded { get; set; }

    public ModMenuController(
        ModIntegrationPipeline pipeline,
        IModDiscoverer discoverer)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _discoverer = discoverer ?? throw new ArgumentNullException(nameof(discoverer));
    }

    /// <summary>True between <see cref="BeginEditing"/> and the end of the session.</summary>
    public bool IsEditing => _isEditing;

    /// <summary>
    /// What was found in this session and cannot be loaded: an id that occurs more than once, a manifest
    /// that cannot be read. Empty without a session.
    /// </summary>
    public IReadOnlyList<ModDiscoveryProblem> DiscoveryProblems
        => _discovery?.Problems ?? Array.Empty<ModDiscoveryProblem>();

    /// <summary>
    /// Opens a session with the active mods as the choice, and pauses. Does nothing while a session
    /// is open.
    /// </summary>
    public void BeginEditing()
    {
        if (_isEditing) return;
        _pipeline.Pause();

        _active = ReadActiveMods();

        _discovery = _discoverer.Discover();
        _sessionDiscovered = new Dictionary<string, DiscoveredModInfo>(StringComparer.Ordinal);
        foreach (DiscoveredModInfo info in _discovery.Mods)
            _sessionDiscovered.Add(info.Manifest.Id, info);

        _pendingActiveIds = new HashSet<string>(_active.Keys, StringComparer.Ordinal);
        _isEditing = true;
        RaiseHook(OnEditingBegan);
    }

    /// <summary>
    /// Ends the session and drops the choice. What a refused commit has already unloaded stays
    /// unloaded. Without a session it does nothing, so it cannot start a pipeline that never ran.
    /// </summary>
    public void Cancel()
    {
        if (!_isEditing) return;
        EndSession();
    }

    /// <summary>
    /// Puts a mod into the choice or takes it out. The result says why it did not. The hot-reload
    /// rule is checked here too, whatever the menu showed.
    /// </summary>
    public ToggleResult Toggle(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (!_isEditing) return ToggleResult.NoSession;

        if (_active!.TryGetValue(modId, out ActiveModInfo? active)
            && !active.Manifest.HotReload)
        {
            return ToggleResult.RejectedHotReloadDisabled;
        }

        bool knownActive = _active.ContainsKey(modId);
        bool knownDiscovered = _sessionDiscovered!.ContainsKey(modId);
        if (!knownActive && !knownDiscovered)
        {
            return _discovery!.RepetitionOf(modId) is null
                ? ToggleResult.UnknownMod
                : ToggleResult.RejectedRepeatedId;
        }

        if (_pendingActiveIds!.Contains(modId))
            _pendingActiveIds.Remove(modId);
        else
            _pendingActiveIds.Add(modId);

        return ToggleResult.Toggled;
    }

    /// <summary>Whether <see cref="Toggle"/> would accept the mod. False without a session.</summary>
    public bool CanToggle(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (!_isEditing) return false;
        if (_active!.TryGetValue(modId, out ActiveModInfo? active)
            && !active.Manifest.HotReload)
        {
            return false;
        }
        return _active.ContainsKey(modId)
            || _sessionDiscovered!.ContainsKey(modId);
    }

    /// <summary>
    /// One row for each mod the menu can show: the active ones first, then the others that
    /// discovery found.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no session.</exception>
    public IReadOnlyList<EditableModInfo> GetEditableState()
    {
        if (!_isEditing)
            throw new InvalidOperationException(
                "GetEditableState requires an active editing session — call BeginEditing first");

        var result = new List<EditableModInfo>();
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        foreach (KeyValuePair<string, ActiveModInfo> kv in _active!)
        {
            result.Add(BuildRow(kv.Key, kv.Value.Manifest));
            emitted.Add(kv.Key);
        }
        foreach (KeyValuePair<string, DiscoveredModInfo> kv in _sessionDiscovered!)
        {
            if (emitted.Contains(kv.Key)) continue;
            result.Add(BuildRow(kv.Key, kv.Value.Manifest));
        }
        return result;
    }

    /// <summary>
    /// Makes the choice true: unloads what was taken out, then applies what was put in as one batch.
    /// The unloads are not undone when the batch is refused.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no session.</exception>
    public CommitResult Commit()
    {
        if (!_isEditing)
            throw new InvalidOperationException(
                "Commit requires an active editing session — call BeginEditing first");

        var pending = _pendingActiveIds!;
        var removed = new List<string>();
        foreach (string id in _active!.Keys)
            if (!pending.Contains(id)) removed.Add(id);

        var aggregatedWarnings = new List<ValidationWarning>();
        var addedPaths = new List<string>();
        foreach (string id in pending)
        {
            if (_active.ContainsKey(id)) continue;
            if (_sessionDiscovered!.TryGetValue(id, out DiscoveredModInfo? info))
                addedPaths.Add(info.Path);
            else if (_discovery!.RepetitionOf(id) is { } repetition)
                // It was active when the session began and left with a refused commit.
                aggregatedWarnings.Add(new ValidationWarning(id, repetition.Message));
        }

        foreach (string id in removed)
        {
            IReadOnlyList<ValidationWarning> w = _pipeline.UnloadMod(id);
            foreach (ValidationWarning entry in w) aggregatedWarnings.Add(entry);
        }

        IReadOnlyList<ValidationError> errors = Array.Empty<ValidationError>();
        IReadOnlyList<string> newlyActive = Array.Empty<string>();
        bool applySucceeded = true;
        if (addedPaths.Count > 0)
        {
            PipelineResult result = _pipeline.Apply(addedPaths);
            errors = result.Errors;
            newlyActive = result.LoadedModIds;
            foreach (ValidationWarning w in result.Warnings) aggregatedWarnings.Add(w);
            applySucceeded = result.Success;
        }

        if (applySucceeded)
        {
            EndSession();
            return new CommitResult(
                Success: true,
                Errors: Array.Empty<ValidationError>(),
                Warnings: aggregatedWarnings,
                NewlyActiveModIds: newlyActive,
                NewlyInactiveModIds: removed);
        }

        // The unloads above stand, and Apply first unloads the mods that faulted. With the old
        // snapshot the next commit would take a mod that is gone for active and not load it.
        _active = ReadActiveMods();
        return new CommitResult(
            Success: false,
            Errors: errors,
            Warnings: aggregatedWarnings,
            NewlyActiveModIds: Array.Empty<string>(),
            NewlyInactiveModIds: removed);
    }

    private void EndSession()
    {
        _pendingActiveIds = null;
        _active = null;
        _sessionDiscovered = null;
        _discovery = null;
        _isEditing = false;
        _pipeline.Resume();
        RaiseHook(OnEditingEnded);
    }

    private Dictionary<string, ActiveModInfo> ReadActiveMods()
    {
        var active = new Dictionary<string, ActiveModInfo>(StringComparer.Ordinal);
        foreach (ActiveModInfo info in _pipeline.GetActiveMods())
            active[info.ModId] = info;
        return active;
    }

    private EditableModInfo BuildRow(string modId, ModManifest manifest)
    {
        bool currentlyActive = _active!.ContainsKey(modId);
        bool pendingActive = _pendingActiveIds!.Contains(modId);
        bool canToggle = !(currentlyActive && !manifest.HotReload);
        return new EditableModInfo(
            modId, manifest, currentlyActive, pendingActive, canToggle);
    }

    private static void RaiseHook(Action? hook)
    {
        if (hook is null) return;
        try { hook(); }
        catch { /* The session goes on without the hook. */ }
    }
}
