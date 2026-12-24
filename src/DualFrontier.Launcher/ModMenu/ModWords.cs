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

    /// <summary>Everything about a row.</summary>
    /// <param name="item">The row.</param>
    /// <param name="warnings">What the start and the commits have warned about, oldest first.</param>
    public MenuDetails DetailsOf(MenuItem item, IReadOnlyList<ValidationWarning> warnings)
    {
        if (item.Problem is { } problem)
            return DetailsOf(item, problem);

        EditableModInfo mod = item.Mod!;
        var boxes = new List<DetailsBox>();
        if (item.Refusal is { } refusal)
            boxes.Add(RefusalOf(mod, refusal));
        if (mod.Fault is { } fault)
            boxes.Add(FaultOf(item, mod, fault));
        if (!mod.Switch.IsPossible)
            boxes.Add(ReasonsOf(mod));
        if (RemarksOn(item, mod, warnings) is { } remarks)
            boxes.Add(remarks);
        return new MenuDetails(item.Name, $"{mod.ModId} {mod.Manifest.Version}", boxes, FactsOf(mod))
        {
            Description = DescriptionOf(mod.Manifest),
            HasRestart = mod.Reload is not null,
        };
    }

    /// <summary>
    /// What the key of a restart says on a mod that has none to mark; null when there is nothing to say, because it does
    /// not run or is marked already.
    /// </summary>
    internal string? NoRestartOf(MenuItem item)
    {
        EditableModInfo mod = item.Mod!;
        if (mod.Reload is not null)
            return null;
        if (mod is { IsCurrentlyActive: true, Manifest.Kind: ModKind.Shared })
            return _texts[MenuText.ReloadNotWhileRunning];
        if (!item.IsBroken || mod.Change == ModChange.Reload)
            return null;
        return _texts[mod is { IsPendingActive: false, Switch.IsPossible: true } ? MenuText.StartAnew : MenuText.LeavesAtFault];
    }

    /// <summary>One obstacle to a restart as a sentence.</summary>
    internal string SentenceOfRestart(SwitchObstacle obstacle, EditableModInfo mod) => obstacle.Kind switch
    {
        SwitchObstacleKind.NeedsRestart => _texts[MenuText.ReloadNotWhileRunning],
        SwitchObstacleKind.NeededByMod
            => _texts.With(WhyItHolds(obstacle.OtherModId!, mod), _list.NameOf(obstacle.OtherModId!)),
        _ => SentenceOf(obstacle, mod),
    };

    /// <summary>
    /// What stands in the way of the load that is chosen for a mod, as one sentence; null when nothing does.
    /// </summary>
    internal string? LoadObstacleOf(EditableModInfo mod)
        => mod.LoadObstacles.Count == 0 ? null : SentencesOfTheLoad(mod)[0];

    private List<string> SentencesOfTheLoad(EditableModInfo mod)
        => mod.Reload is null
            ? SentencesOf(mod.LoadObstacles, obstacle => SentenceOf(obstacle, mod))
            : SentencesOf(mod.LoadObstacles, obstacle => SentenceOfRestart(obstacle, mod));

    // Why another mod forbids that this one is put in or restarted, or that it goes on as it runs.
    private MenuText WhyItHolds(string otherId, EditableModInfo mod)
    {
        EditableModInfo? other = ModOf(otherId);
        if (other is { IsCurrentlyActive: true, Manifest.HotReload: false })
            return MenuText.NeededByLockedForRestart;
        if (other is not { Change: ModChange.PutIn or ModChange.Reload })
            return other is { Reload.IsPossible: false } ? MenuText.NeededByOneThatCannotCome : MenuText.NewVersionDoesNotFit;
        if (other is { IsRoot: true, Change: ModChange.Reload })
            return MenuText.NeededByMarkedRoot;
        return mod.Change == ModChange.Reload ? MenuText.NeededByChosenForNewVersion : MenuText.NeededByChosenAsItIs;
    }

    // It is there, or the disk holds it more than once, or it can be missing altogether.
    private MenuText WhyItIsMissing(string? modId)
    {
        if (IsAbsent(modId))
            return MenuText.NeedsAbsentMod;
        return ModOf(modId) is { IsPendingActive: false, Switch.IsPossible: true }
            ? MenuText.NeedsModThatIsOff
            : MenuText.NeedsLockedMod;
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
                // The start brings back what the game consists of, and nothing that the player has switched on.
                bool runs = mod is { IsCurrentlyActive: true, Fault: null };
                if (!runs && mod.Fault is null)
                    return _texts[MenuText.IdIsLoadedAlready];
                return _texts[runs ? MenuText.NeedsRestart : mod.IsRoot ? MenuText.BackAfterRestart : MenuText.OnAfterRestart];
            case SwitchObstacleKind.AtFault:
                return _texts[MenuText.LeavesAtFault];
            case SwitchObstacleKind.NeedsMod:
                return _texts.With(WhyItIsMissing(obstacle.OtherModId), other);
            case SwitchObstacleKind.NeedsOtherVersion:
                return _texts.With(MenuText.NeedsOtherVersion, other, VersionIn(obstacle.Version!), VersionOf(obstacle.OtherModId!));
            case SwitchObstacleKind.NeededByMod:
                // One that is off is held by a mod that would have to restart with it, or by one that is chosen too.
                return _texts.With(mod.IsPendingActive ? MenuText.NeededByLocked : WhyItHolds(obstacle.OtherModId!, mod), other);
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
            case ValidationErrorKind.MissingDependency when error.ConflictingModId is { } needed:
                // The menu has read the folder since, and the mod that was missing can be in the choice now.
                return _texts.With(
                    ModOf(needed) switch
                    {
                        { IsPendingActive: true, IsCurrentlyActive: true, Fault: null } => MenuText.RefusedNeedsModThatStays,
                        { IsPendingActive: true } => MenuText.RefusedNeedsModNowOn,
                        _ => WhyItIsMissing(needed),
                    },
                    _list.NameOf(needed));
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
        box = box with { Weight = DetailsWeight.Reasons };
        var fact = new DetailsFact(
            _texts[problem.Paths.Count == 1 ? MenuText.Folder : MenuText.Folders], _texts.List(MenuList.FoldersOf(problem)));
        return new MenuDetails(item.Name, "", [box], [fact]);
    }

    private DetailsBox RefusalOf(EditableModInfo mod, ValidationError error)
    {
        IReadOnlyList<string> sentences = error.ModId == mod.ModId
            ? [SentenceOf(error)]
            : [_texts.With(MenuText.RefusedForAnother, _list.NameOf(error.ModId)), SentenceOf(error)];
        // A mod that is loaded already was to be restarted.
        MenuText title = mod.IsCurrentlyActive ? MenuText.RestartRefused : MenuText.NotTurnedOn;
        return new DetailsBox(Tone.Bad, _texts[title], sentences, error.Message);
    }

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
        List<string> sentences = SentencesOf(mod.Switch.Obstacles, obstacle => SentenceOf(obstacle, mod));
        var more = new string[sentences.Count - 1];
        for (int i = 0; i < more.Length; i++)
            more[i] = _texts.With(MenuText.AndMore, i + 1);
        return new DetailsBox(
            Tone.Accent, _texts[mod.IsPendingActive ? MenuText.WhyNotOff : MenuText.WhyNotOn], sentences)
        {
            Weight = DetailsWeight.Reasons,
            More = more,
        };
    }

    private List<string> SentencesOf(IReadOnlyList<SwitchObstacle> obstacles, System.Func<SwitchObstacle, string> sentenceOf)
    {
        List<string> absent = AbsentIn(obstacles);
        var sentences = new List<string>();
        bool namesTheAbsent = false;
        foreach (SwitchObstacle obstacle in obstacles)
        {
            if (absent.Count > 1 && obstacle is { Kind: SwitchObstacleKind.NeedsMod, OtherModId: { } id } && absent.Contains(id))
            {
                if (!namesTheAbsent)
                    sentences.Add(_texts.With(MenuText.NeedsAbsentMods, _texts.List(absent)));
                namesTheAbsent = true;
                continue;
            }

            // Who builds on a shared mod stands among the facts, and the first sentence says what it is for.
            if (obstacle.Kind == SwitchObstacleKind.NeededByMod
                && obstacles[0].Kind == SwitchObstacleKind.SharedBase)
                continue;
            sentences.Add(sentenceOf(obstacle));
        }
        return sentences;
    }

    // They share one sentence: what the player does about one of them he does about all.
    private List<string> AbsentIn(IReadOnlyList<SwitchObstacle> obstacles)
    {
        var absent = new List<string>();
        foreach (SwitchObstacle obstacle in obstacles)
        {
            if (obstacle is { Kind: SwitchObstacleKind.NeedsMod, OtherModId: { } id } && IsAbsent(id) && !absent.Contains(id))
                absent.Add(id);
        }
        return absent;
    }

    private DetailsBox? RemarksOn(MenuItem item, EditableModInfo mod, IReadOnlyList<ValidationWarning> warnings)
    {
        var sentences = new List<string>();
        string? verbatim = null;
        string? refused = item.Refusal is { } refusal ? SentenceOf(refusal) : null;
        foreach (string inTheWay in SentencesOfTheLoad(mod))
        {
            if (inTheWay != refused)
                sentences.Add(inTheWay);
        }
        if (NewVersionOf(mod) is { } newVersion)
            sentences.Add(newVersion);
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
            : new DetailsBox(Tone.Warning, _texts[MenuText.Notes], sentences, verbatim) { Weight = DetailsWeight.Remarks };
    }

    // When another version on the disk can be taken. A mod that is marked for a restart takes it anyway, and one that
    // is turned off or at fault says nothing: it is loaded from the disk when it comes in again. What keeps the version
    // on the disk out is said without a newer one too when another row sends the player here for it.
    private string? NewVersionOf(EditableModInfo mod)
    {
        if (mod.NewVersionOnDisk && mod.Manifest.Kind == ModKind.Shared)
            return _texts[MenuText.NewOnDiskShared];
        if (mod is not { Reload: { } restart, Change: ModChange.None } || !(mod.NewVersionOnDisk || IsGivenAsTheReason(mod.ModId)))
            return null;
        return restart.IsPossible
            ? mod.NewVersionOnDisk ? _texts[MenuText.NewOnDiskAdvice] : null
            : SentenceOfRestart(restart.Obstacles[0], mod);
    }

    private bool IsGivenAsTheReason(string modId)
    {
        foreach (MenuItem item in _list.Items)
        {
            if (item.Mod is not { } mod)
                continue;
            if ((!mod.IsPendingActive && Names(mod.Switch, mod)) || (mod.Reload is { } restart && Names(restart, mod)))
                return true;
        }
        return false;

        bool Names(ModSwitch judged, EditableModInfo mod)
        {
            foreach (SwitchObstacle obstacle in judged.Obstacles)
            {
                if (obstacle.Kind == SwitchObstacleKind.NeededByMod && obstacle.OtherModId == modId
                    && WhyItHolds(modId, mod) == MenuText.NeededByOneThatCannotCome)
                    return true;
            }
            return false;
        }
    }

    // In the language of the menu, and as one paragraph: the details break it where their width asks for it.
    private string DescriptionOf(ModManifest manifest)
    {
        string? said = manifest.Description.In(_texts.Language == Language.Russian ? "ru" : "en");
        return said?.ReplaceLineEndings(" ").Trim() ?? "";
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
            if (IsAbsent(needed.ModId))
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

    private EditableModInfo? ModOf(string? modId)
    {
        int row = _list.IndexOf(modId);
        return row >= 0 ? _list.Items[row].Mod : null;
    }

    // A mod whose id the disk holds more than once has no row of its own and is there all the same.
    private bool IsAbsent(string? modId) => _list.IndexOf(modId) < 0 && !IsRepeated(modId);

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
