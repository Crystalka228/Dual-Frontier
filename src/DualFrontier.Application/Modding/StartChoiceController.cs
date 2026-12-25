using System;
using System.Collections.Generic;
using System.IO;
using DualFrontier.Application.Settings;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The mod menu where no scene runs. The player chooses from manifests alone, by the rules of <see cref="ModChoice"/>, and
/// a commit changes no mod: it hands over what he has switched on, for the next start. Each session begins with what is
/// kept then and reads the mods folder once.
///
/// <para>
/// It writes nothing itself. Who keeps the choice and the records of mods that are off after an error is the caller.
/// </para>
/// </summary>
internal sealed class StartChoiceController : IModMenu
{
    private static readonly IReadOnlySet<string> NoMods = new HashSet<string>();

    private readonly IModDiscoverer _discoverer;
    private readonly IReadOnlySet<string> _rootMods;
    private readonly Func<IReadOnlyCollection<string>> _switchedOn;
    private readonly Func<string, ModOffRecord?> _offRecordOf;
    private readonly Action<IReadOnlyList<string>> _keep;
    private readonly Action<string> _forgetOff;

    private ModChoice? _choice;

    /// <param name="discoverer">Reads the mods folder.</param>
    /// <param name="rootMods">The mods the distribution names, which cannot be taken out.</param>
    /// <param name="switchedOn">What the player had switched on, as it is kept.</param>
    /// <param name="offRecordOf">Why a mod is off after an error; null when it is not.</param>
    /// <param name="keep">Takes what the player has switched on now, without root mods and what only comes along.</param>
    /// <param name="forgetOff">
    /// Drops the record of a mod that the player wants to run again. Called behind <paramref name="keep"/>.
    /// </param>
    public StartChoiceController(
        IModDiscoverer discoverer,
        IReadOnlyCollection<string> rootMods,
        Func<IReadOnlyCollection<string>> switchedOn,
        Func<string, ModOffRecord?> offRecordOf,
        Action<IReadOnlyList<string>> keep,
        Action<string> forgetOff)
    {
        _discoverer = discoverer ?? throw new ArgumentNullException(nameof(discoverer));
        _rootMods = new HashSet<string>(
            rootMods ?? throw new ArgumentNullException(nameof(rootMods)), StringComparer.Ordinal);
        _switchedOn = switchedOn ?? throw new ArgumentNullException(nameof(switchedOn));
        _offRecordOf = offRecordOf ?? throw new ArgumentNullException(nameof(offRecordOf));
        _keep = keep ?? throw new ArgumentNullException(nameof(keep));
        _forgetOff = forgetOff ?? throw new ArgumentNullException(nameof(forgetOff));
    }

    /// <summary>Closed or editing: there is no simulation to wait for, and a commit is done at once.</summary>
    public ModMenuState State => _choice is null ? ModMenuState.Closed : ModMenuState.Editing;

    /// <inheritdoc />
    public bool IsEditing => _choice is not null;

    /// <inheritdoc />
    public long Revision { get; private set; }

    /// <inheritdoc />
    public string? OpenFailure { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<ModDiscoveryProblem> DiscoveryProblems
        => _choice?.Discovery.Problems ?? Array.Empty<ModDiscoveryProblem>();

    /// <inheritdoc />
    public IReadOnlyList<string> ChosenButNotOnDisk => _choice?.ChosenButNotOnDisk ?? Array.Empty<string>();

    /// <summary>Always null: a commit is done when <see cref="BeginCommit"/> returns.</summary>
    public CommitProgress? Progress => null;

    /// <summary>
    /// The result of the last commit, until the next session begins; null when there is none. It succeeds always and
    /// names no mod, because none has become active or inactive.
    /// </summary>
    public CommitResult? LastCommit { get; private set; }

    /// <inheritdoc />
    public bool RunsAScene => false;

    /// <inheritdoc />
    public void BeginEditing()
    {
        if (_choice is not null) return;

        OpenFailure = null;
        LastCommit = null;
        Revision++;
        ModDiscovery discovery;
        try
        {
            discovery = _discoverer.Discover();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OpenFailure = ExceptionText.Describe(ex);
            return;
        }
        _choice = new ModChoice(new NothingLoaded(), discovery, _rootMods, spent: NoMods, _switchedOn(), _offRecordOf);
    }

    /// <summary>Does nothing: nothing is ever under way.</summary>
    public void Update()
    {
    }

    /// <inheritdoc />
    public void Cancel()
    {
        if (_choice is not null)
            End();
    }

    /// <inheritdoc />
    public ToggleResult Toggle(string modId, bool withOthers = false)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (WhyNoChoice(modId) is { } refusal)
            return refusal;

        ToggleResult result = ModMenuController.ResultOf(_choice!.JudgeSwitch(modId), withOthers);
        if (result == ToggleResult.Toggled)
        {
            _choice.Switch(modId);
            Revision++;
        }
        return result;
    }

    /// <summary>Always <see cref="ToggleResult.NoSession"/>: nothing runs that could be loaded anew.</summary>
    public ToggleResult Reload(string modId, bool withOthers = false) => ToggleResult.NoSession;

    /// <inheritdoc />
    public bool CanToggle(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return WhyNoChoice(modId) is null && _choice!.JudgeSwitch(modId).IsPossible;
    }

    /// <inheritdoc />
    public IReadOnlyList<EditableModInfo> GetEditableState()
    {
        if (_choice is null)
            throw new InvalidOperationException(
                "GetEditableState requires an active editing session: call BeginEditing first");
        return _choice.Rows(faultOf: _ => null, hasNewVersion: _ => false);
    }

    /// <summary>The name that the manifest on the disk gives, or the id when there is none or no session is open.</summary>
    public string NameOf(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        foreach (DiscoveredModInfo mod in _choice?.Discovery.Mods ?? Array.Empty<DiscoveredModInfo>())
        {
            if (mod.Manifest.Id == modId && !string.IsNullOrWhiteSpace(mod.Manifest.Name))
                return mod.Manifest.Name;
        }
        return modId;
    }

    /// <summary>
    /// Hands over what the player has switched on, drops the records of the mods that shall run again, and ends the
    /// session. False when none is open. A mod that cannot start as things are is handed over too, because the player has
    /// not taken it out; <see cref="StartChoice.Resolve"/> names it at the start.
    /// </summary>
    public bool BeginCommit()
    {
        if (_choice is not { } choice)
            return false;

        // In this order, so that a mod whose record is gone is never missing in what is kept.
        _keep(choice.SwitchedOnByThePlayer());
        foreach (string modId in choice.SwitchedOnAgain())
            _forgetOff(modId);

        LastCommit = new CommitResult(
            Success: true,
            Array.Empty<ValidationError>(),
            Array.Empty<ValidationWarning>(),
            Array.Empty<string>(),
            Array.Empty<string>());
        End();
        return true;
    }

    private void End()
    {
        _choice = null;
        Revision++;
    }

    private ToggleResult? WhyNoChoice(string modId)
    {
        if (_choice is null)
            return ToggleResult.NoSession;
        if (_choice.HasSwitch(modId))
            return null;
        return _choice.IsRepeated(modId) ? ToggleResult.RejectedRepeatedId : ToggleResult.UnknownMod;
    }
}
