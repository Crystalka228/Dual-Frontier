using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// Puts what the engine knows about one row into words. Each reason says what the player can do. What an
/// exception or a validator has written is handed on as it is, apart from the words of the menu.
/// </summary>
internal sealed class ModWords
{
    private readonly MenuList _list;
    private readonly MenuTexts _texts;

    public ModWords(MenuList list, MenuTexts texts)
    {
        _list = list;
        _texts = texts;
    }

    /// <summary>The error of a refused commit that names the mod; null when none does.</summary>
    public static ValidationError? ErrorOf(CommitResult? refusal, string modId)
    {
        foreach (ValidationError error in refusal?.Errors ?? [])
        {
            if (error.ModId == modId)
                return error;
        }
        return null;
    }

    /// <summary>Everything about a row.</summary>
    /// <param name="item">The row.</param>
    /// <param name="refusal">The last commit when it was refused; null otherwise.</param>
    /// <param name="warnings">What the start and the commits have warned about, oldest first.</param>
    public MenuDetails DetailsOf(MenuItem item, CommitResult? refusal, IReadOnlyList<ValidationWarning> warnings)
    {
        if (item.Problem is { } problem)
            return DetailsOf(item, problem);

        EditableModInfo mod = item.Mod!;
        var boxes = new List<DetailsBox>();
        if (item.IsRefused)
            boxes.Add(RefusalOf(ErrorOf(refusal, mod.ModId)!));
        if (mod.Fault is { } fault)
            boxes.Add(FaultOf(item, mod, fault));
        if (!mod.Switch.IsPossible)
            boxes.Add(ReasonsOf(mod));
        if (RemarksOn(mod, warnings) is { } remarks)
            boxes.Add(remarks);
        return new MenuDetails(item.Name, $"{mod.ModId} {mod.Manifest.Version}", boxes, FactsOf(mod));
    }

    /// <summary>One obstacle as a sentence.</summary>
    internal string SentenceOf(SwitchObstacle obstacle, EditableModInfo mod)
    {
        string other = obstacle.OtherModId is { } id ? _list.NameOf(id) : "";
        switch (obstacle.Kind)
        {
            case SwitchObstacleKind.RootMod:
                return _texts[MenuText.PartOfTheGame];
            case SwitchObstacleKind.SharedBase:
                return _texts[mod.IsRoot ? MenuText.PartOfTheGame : MenuText.SharedBase];
            case SwitchObstacleKind.NeedsRestart:
                bool runs = mod is { IsCurrentlyActive: true, Fault: null };
                return _texts[runs ? MenuText.NeedsRestart : MenuText.BackAfterRestart];
            case SwitchObstacleKind.AtFault:
                return _texts[MenuText.LeavesAtFault];
            case SwitchObstacleKind.NeedsMod:
                bool isThere = _list.IndexOf(obstacle.OtherModId) >= 0 || IsRepeated(obstacle.OtherModId);
                return _texts.With(isThere ? MenuText.NeedsLockedMod : MenuText.NeedsAbsentMod, other);
            case SwitchObstacleKind.NeedsOtherVersion:
                return _texts.With(MenuText.NeedsOtherVersion, other, VersionIn(obstacle.Version!), VersionOf(obstacle.OtherModId!));
            case SwitchObstacleKind.NeededByMod:
                return _texts.With(MenuText.NeededByLocked, other);
            case SwitchObstacleKind.RepeatedId:
                return _texts[MenuText.IsRepeated];
            case SwitchObstacleKind.NeedsOtherEngine:
                return _texts[MenuText.ForOtherEngine];
            case SwitchObstacleKind.NotTheVersionNeeded:
                return _texts.With(MenuText.IsOtherVersion, other, obstacle.Version is { } needed ? VersionIn(needed) : "?");
            case SwitchObstacleKind.InACircle:
                return _texts.With(MenuText.IsInACircle, other);
            case SwitchObstacleKind.ReplacesTheSame:
                return _texts.With(MenuText.ChangesTheSame, other);
            case SwitchObstacleKind.NeedsCapability:
                return _texts[MenuText.AsksTooMuch];
            case SwitchObstacleKind.LibraryWithCode:
                return _texts[MenuText.LibraryThatRuns];
            default:
                return _texts[MenuText.IsGone];
        }
    }

    /// <summary>One reason for a refusal as a sentence.</summary>
    internal string SentenceOf(ValidationError error)
    {
        switch (error.Kind)
        {
            case ValidationErrorKind.IncompatibleContractsVersion:
            case ValidationErrorKind.IncompatibleVersion:
                return _texts[MenuText.RefusedVersion];
            case ValidationErrorKind.MissingDependency:
                return _texts[error.FileAtFault ? MenuText.RefusedFile : MenuText.RefusedThrew];
            case ValidationErrorKind.CyclicDependency:
                return _texts[MenuText.RefusedCycle];
            case ValidationErrorKind.ComponentRegistrationFailed:
                return _texts[MenuText.RefusedData];
            case ValidationErrorKind.WriteWriteConflict:
            case ValidationErrorKind.BridgeReplacementConflict:
                return error.ConflictingModId is { } other
                    ? _texts.With(MenuText.RefusedConflict, _list.NameOf(other))
                    : _texts[MenuText.RefusedConflictWithGame];
            default:
                return _texts[MenuText.RefusedMod];
        }
    }

    /// <summary>One warning as a sentence; null when only its own message says it.</summary>
    internal string? SentenceOf(ValidationWarning warning) => warning.Kind switch
    {
        ValidationWarningKind.OptionalDependencyAbsent => _texts.With(MenuText.NoteOptional, _list.NameOf(warning.OtherModId ?? "")),
        ValidationWarningKind.TypesLeftOut => _texts[MenuText.NoteTypes],
        ValidationWarningKind.UnloadIncomplete => _texts[MenuText.NoteUnload],
        ValidationWarningKind.MemoryNotReleased => _texts[MenuText.NoteMemory],
        ValidationWarningKind.RepeatedId => _texts[MenuText.IsRepeated],
        _ => null,
    };

    /// <summary>A version that is asked for: "1.2.0", "2.x", "1.2.0 or newer (1.x)".</summary>
    internal string VersionIn(string constraint) => VersionIn(VersionConstraint.Parse(constraint));

    // A manifest from the disk can be read in this field. One that code has made is not checked, and what it says is
    // shown as it is.
    private string EngineFor(ModManifest manifest)
    {
        try
        {
            return VersionIn(manifest.EffectiveApiVersion);
        }
        catch (System.FormatException)
        {
            return manifest.RequiresContractsVersion;
        }
    }

    private string VersionIn(VersionConstraint constraint)
    {
        ContractsVersion floor = constraint.Floor;
        if (constraint.Kind == VersionConstraintKind.Exact)
            return floor.ToString();
        return floor is { Minor: 0, Patch: 0 } ? $"{floor.Major}.x" : _texts.With(MenuText.Or, floor, floor.Major);
    }

    // The name of a type without its namespace and without what fills a generic one in.
    private static string LastPartOf(string fullName)
    {
        int end = fullName.IndexOfAny(['`', '[']);
        string name = end < 0 ? fullName : fullName[..end];
        return name[(name.LastIndexOfAny(['.', '+']) + 1)..];
    }

    // Code of a mod that no system runs is reported under the id of the mod with a remark behind a space, and no
    // name of a type holds one.
    private static string? SystemIn(ModFaultReport report)
        => report.System is not { } name || name.StartsWith(report.ModId + " ", System.StringComparison.Ordinal) ? null : LastPartOf(name);

    private MenuDetails DetailsOf(MenuItem item, ModDiscoveryProblem problem)
    {
        DetailsBox box = problem.RepeatedId is null
            ? new DetailsBox(Tone.Bad, _texts[MenuText.CannotBeRead], [_texts[MenuText.CannotBeReadAdvice]], problem.Reason)
            : new DetailsBox(Tone.Bad, _texts[MenuText.SeveralTimes], [_texts[MenuText.SeveralTimesAdvice]]);
        var fact = new DetailsFact(
            _texts[problem.Paths.Count == 1 ? MenuText.Folder : MenuText.Folders], _texts.List(MenuList.FoldersOf(problem)));
        return new MenuDetails(item.Name, "", [box], [fact]);
    }

    private DetailsBox RefusalOf(ValidationError error)
        => new(Tone.Bad, _texts[MenuText.NotTurnedOn], [SentenceOf(error)], error.Message);

    private DetailsBox FaultOf(MenuItem item, EditableModInfo mod, ModFault fault)
    {
        var sentences = new List<string>();
        string? system = SystemIn(fault.First);
        sentences.Add((system, fault.First.Activity) switch
        {
            (null, _) => _texts[MenuText.BrokeOutside],
            (_, ModActivity.Update) => _texts.With(MenuText.BrokeInUpdate, system),
            (_, ModActivity.EventHandler) when fault.First.EventType is { } happened
                => _texts.With(MenuText.BrokeInHandler, system, LastPartOf(happened)),
            _ => _texts.With(MenuText.BrokeElsewhere, system),
        });
        if (item.IsBroken)
        {
            sentences.Add(_texts[MenuText.GoesOnWithout]);
            List<string> dependents = NeededBy(mod.ModId, activeOnly: true);
            if (dependents.Count > 0)
                sentences.Add(_texts.With(MenuText.OthersMayFail, _texts.List(dependents)));
            if (mod is { IsPendingActive: false, Switch.IsPossible: true })
                sentences.Add(_texts[MenuText.StartAnew]);
        }
        MenuText title = item.IsBroken ? MenuText.StoppedAt : MenuText.WasStoppedAt;
        return new DetailsBox(
            Tone.Bad, _texts.With(title, fault.FirstTick), sentences, fault.First.Text, LastPartOf(fault.First.ExceptionKind));
    }

    private DetailsBox ReasonsOf(EditableModInfo mod)
    {
        var sentences = new List<string>();
        foreach (SwitchObstacle obstacle in mod.Switch.Obstacles)
        {
            // Who builds on a shared mod stands among the facts, and the first sentence says that they do.
            if (obstacle.Kind == SwitchObstacleKind.NeededByMod
                && mod.Switch.Obstacles[0].Kind == SwitchObstacleKind.SharedBase)
                continue;
            sentences.Add(SentenceOf(obstacle, mod));
        }
        return new DetailsBox(
            Tone.Accent, _texts[mod.IsPendingActive ? MenuText.WhyNotOff : MenuText.WhyNotOn], sentences);
    }

    private DetailsBox? RemarksOn(EditableModInfo mod, IReadOnlyList<ValidationWarning> warnings)
    {
        var sentences = new List<string>();
        string? verbatim = null;
        foreach (ValidationWarning warning in warnings)
        {
            if (warning.ModId != mod.ModId)
                continue;
            if (SentenceOf(warning) is not { } sentence)
                verbatim = warning.Message;
            else if (!sentences.Contains(sentence))
                sentences.Add(sentence);
        }
        return sentences.Count == 0 && verbatim is null
            ? null
            : new DetailsBox(Tone.Warning, _texts[MenuText.Notes], sentences, verbatim);
    }

    private List<DetailsFact> FactsOf(EditableModInfo mod)
    {
        ModManifest manifest = mod.Manifest;
        var facts = new List<DetailsFact>();
        if (mod.Fault is { } fault)
        {
            facts.Add(new DetailsFact(
                _texts[MenuText.Faults],
                fault.Count == 1 ? "1" : _texts.With(MenuText.FaultsLast, fault.Count, fault.LastTick)));
        }
        facts.Add(new DetailsFact(
            _texts[MenuText.Author],
            string.IsNullOrWhiteSpace(manifest.Author) ? _texts[MenuText.AuthorUnknown] : manifest.Author));
        facts.Add(new DetailsFact(_texts[MenuText.ForEngine], EngineFor(manifest)));
        if (manifest.Kind == ModKind.Shared)
            facts.Add(new DetailsFact(_texts[MenuText.Kind], _texts[MenuText.Library]));
        facts.Add(new DetailsFact(_texts[MenuText.Needs], _texts.List(NeedsOf(manifest))));
        facts.Add(new DetailsFact(_texts[MenuText.NeededBy], _texts.List(NeededBy(mod.ModId, activeOnly: false))));
        return facts;
    }

    private List<string> NeedsOf(ModManifest manifest)
    {
        var names = new List<string>();
        foreach (ModDependency needed in manifest.Dependencies)
        {
            string name = _list.NameOf(needed.ModId);
            if (_list.IndexOf(needed.ModId) < 0 && !IsRepeated(needed.ModId))
                name = _texts.With(MenuText.Absent, name);
            names.Add(needed.IsOptional ? _texts.With(MenuText.Optional, name) : name);
        }
        return names;
    }

    private List<string> NeededBy(string modId, bool activeOnly)
    {
        var names = new List<string>();
        foreach (MenuItem item in _list.Items)
        {
            if (item.Mod is not { } mod || (activeOnly && !mod.IsCurrentlyActive))
                continue;
            foreach (ModDependency needed in mod.Manifest.Dependencies)
            {
                if (!needed.IsOptional && needed.ModId == modId)
                {
                    names.Add(item.Name);
                    break;
                }
            }
        }
        return names;
    }

    private string VersionOf(string modId)
    {
        int row = _list.IndexOf(modId);
        return row >= 0 ? _list.Items[row].Version : "?";
    }

    private bool IsRepeated(string? modId)
    {
        foreach (MenuItem item in _list.Items)
        {
            if (modId is not null && item.Problem?.RepeatedId == modId)
                return true;
        }
        return false;
    }
}
