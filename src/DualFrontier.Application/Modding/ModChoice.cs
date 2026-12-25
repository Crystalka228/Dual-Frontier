using System;
using System.Collections.Generic;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What the player has chosen in one editing session, and which further choices the rules leave open. It decides
/// from manifests alone and changes no mod. A change is tried on a copy of the choice, and the manifests of the whole
/// copy are judged as the commit judges them (<see cref="ManifestRules"/>), so what is offered here is not refused there for a
/// reason that manifests show. The disk can change under a choice that is made already; <see cref="Refresh"/> says
/// what becomes of it.
///
/// <para>
/// A mod at fault leaves with the next commit (MOD_OS_ARCHITECTURE section 9.5, the fault path), so it is not in
/// the choice from the start. Chosen again, it is loaded anew.
/// </para>
///
/// <para>
/// A mod that runs and stays as it is asks for nothing: it runs, also beside a provider that is at fault or has
/// left. Only when the player takes out a provider that is well does it have to go along.
/// </para>
///
/// <para>
/// But it can hold what the version before gave it. So whenever a mod is loaded, whether for a reload or because it
/// is put in, the running mods that name it are loaded anew with it.
/// </para>
///
/// <para>
/// Where no scene runs, the choice is for the next start. The mods that the player has switched on are all there is to
/// keep; which mods a start makes of them is found out from the start for each choice (<see cref="StartWith"/>), so that
/// the same mods come along here and there. One that cannot start stays switched on, and its row says why.
/// </para>
/// </summary>
internal sealed class ModChoice
{
    private readonly ILoadedMods _loaded;
    private readonly IReadOnlySet<string> _rootMods;
    private readonly IReadOnlySet<string> _spent;

    // The mods on the disk with the manifests they would run with, and those whose id only a restart frees.
    private readonly Dictionary<string, DiscoveredModInfo> _onDisk = new(StringComparer.Ordinal);
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);

    private readonly List<string> _loadOrder = new();
    private readonly Dictionary<string, ModManifest> _active = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModManifest> _shared = new(StringComparer.Ordinal);
    private readonly HashSet<string> _atFault = new(StringComparer.Ordinal);

    // The mods that cannot come in with the change that is tried now. Without it a mod that is missing would be asked
    // for on every way that leads to it, and the ways double with each mod.
    private readonly HashSet<string> _cannotCome = new(StringComparer.Ordinal);

    // What the player had switched on when the choice for the next start began; null for a choice over what runs.
    private readonly IReadOnlyCollection<string>? _switchedOnBefore;
    private readonly Func<string, ModOffRecord?>? _offRecordOf;

    // What a start would do with that, as it lies on the disk now: a change is measured against it.
    private readonly HashSet<string> _chosenBefore = new(StringComparer.Ordinal);

    // The mods that the required dependencies bring in whatever gives a capability, while a start is worked out.
    private readonly HashSet<string> _foreseen = new(StringComparer.Ordinal);

    private ModDiscovery _discovery;
    private Wish _wish = new();

    // What besides the wish belongs to a choice for the next start; empty in one over what runs.
    private StartState _start = new();

    /// <param name="loaded">What is loaded, and what is at fault.</param>
    /// <param name="discovery">What lies on the disk.</param>
    /// <param name="rootMods">The mods the distribution names.</param>
    /// <param name="spent">
    /// The mods that only a restart brings back: they faulted, and their manifest says <c>hotReload: false</c>.
    /// </param>
    /// <param name="chosenAtStart">
    /// What the player has switched on, for a choice of the next start, where nothing is loaded. Null for a choice that
    /// begins with the mods that run.
    /// </param>
    /// <param name="offRecordOf">
    /// Why a mod is off after an error, so that a start goes without it until the player switches it on again. Only a
    /// choice of the next start asks.
    /// </param>
    public ModChoice(
        ILoadedMods loaded,
        ModDiscovery discovery,
        IReadOnlySet<string> rootMods,
        IReadOnlySet<string> spent,
        IReadOnlyCollection<string>? chosenAtStart = null,
        Func<string, ModOffRecord?>? offRecordOf = null)
    {
        _loaded = loaded;
        _discovery = discovery;
        _rootMods = rootMods;
        _spent = spent;
        _switchedOnBefore = chosenAtStart;
        _offRecordOf = offRecordOf;

        ReadDisk();
        ReadLoaded();
        if (chosenAtStart is not null)
        {
            TakeOver(StartWithWhatWasBefore());
            return;
        }
        foreach (string modId in _loadOrder)
        {
            if (!_atFault.Contains(modId))
                _wish.Chosen.Add(modId);
        }
    }

    /// <summary>What the disk held when the choice last looked.</summary>
    public ModDiscovery Discovery => _discovery;

    /// <summary>
    /// The chosen ids that no manifest on the disk has, so that there is no row for them. An id that is there more than
    /// once is not here: <see cref="ModDiscovery.Problems"/> names it.
    /// </summary>
    public IReadOnlyList<string> ChosenButNotOnDisk
    {
        get
        {
            var gone = new List<string>();
            foreach (string modId in IsForTheNextStart ? _start.LeftOut.Keys : (IEnumerable<string>)_wish.Chosen)
            {
                if (!Knows(modId) && !IsRepeated(modId))
                    gone.Add(modId);
            }
            gone.Sort(StringComparer.Ordinal);
            return gone;
        }
    }

    /// <summary>
    /// Takes over what lies on the disk now, and what a refused commit has changed. What the player has chosen stays.
    /// What a new manifest needs besides joins the choice, but for a running mod that the player has taken out. When it
    /// cannot be had, the mod stays chosen all the same, and its row says what stands in the way
    /// (<see cref="EditableModInfo.LoadObstacles"/>). In a choice of the next start that is all, and no mod leaves it. In
    /// one over what runs a mod leaves the choice only when it does not run and cannot come
    /// back, or needs one that cannot, or came only for another one that does not need it any more.
    /// </summary>
    /// <param name="discovery">What lies on the disk now.</param>
    /// <param name="afterRefusal">
    /// Whether a commit was refused. Then a running mod whose new version cannot come in loses its mark, so that its
    /// row can show what stands in the way; not when the version that runs needs a mod that the player has taken out.
    /// </param>
    public void Refresh(ModDiscovery discovery, bool afterRefusal)
    {
        _discovery = discovery;
        ReadDisk();
        if (IsForTheNextStart)
        {
            StartWithWhatWasBefore();
            TakeOver(StartWith(SwitchedOnByThePlayer(), _start.Again));
            return;
        }
        HashSet<string> refusedByTheDisk = RefusedIn(_wish);

        var ranWell = new HashSet<string>(StringComparer.Ordinal);
        foreach (string modId in _wish.Chosen)
        {
            if (IsWell(modId))
                ranWell.Add(modId);
        }
        ReadLoaded();
        _wish.Reload.RemoveWhere(modId => !IsWell(modId));
        _wish.Marked.RemoveWhere(modId => !IsWell(modId));
        var markedBefore = new List<string>(_wish.Reload);
        var markedByThePlayer = new HashSet<string>(_wish.Marked, StringComparer.Ordinal);
        markedByThePlayer.ExceptWith(_wish.Stranded);

        TakeBackWhatIsLost(ranWell);
        LetGo(_wish);
        while (FirstNewIn(RefusedIn(_wish), refusedByTheDisk) is { } refused)
        {
            TakeBack(refused, _wish);
            LetGo(_wish);
        }

        foreach (string modId in new List<string>(_wish.Chosen))
        {
            if (!_wish.Chosen.Contains(modId) || !IsLoadedAnew(modId, _wish) || Complete(modId))
                continue;

            // A mod that was gone for a while has let its holders go. Back on the disk, it is not loaded without them,
            // and not at all beside one that may not be loaded anew.
            if (WhyItCannotLoad(modId) is null)
            {
                List<string> holders = HoldersOf(modId, _wish);
                if (holders.Exists(holder => !_active[holder].HotReload))
                {
                    TakeBack(modId, _wish);
                    continue;
                }
                _wish.Reload.UnionWith(holders);
            }
            if (afterRefusal && IsWell(modId) && !ComesWithOneThatIsPutIn(modId))
                TakeBack(modId, _wish);
        }
        LetGo(_wish);

        // The player could take out what only the version that runs needs. That version does not go on without it, so the
        // mark stays, and the commit refuses until the player decides.
        while (FirstWithoutAProvider(markedBefore, _wish) is { } stranded)
        {
            _wish.Marked.Add(stranded);
            if (!markedByThePlayer.Contains(stranded))
                _wish.Stranded.Add(stranded);
            _wish.Reload.Add(stranded);
            _wish.Reload.UnionWith(HoldersOf(stranded, _wish));
        }
        LetGoOfTheStranded();
    }

    // Such a mark goes when the version that runs has again what it needs, unless a chosen mod counts on the new one.
    private void LetGoOfTheStranded()
    {
        foreach (string modId in new List<string>(_wish.Stranded))
        {
            if (LacksAProvider(modId, _wish))
                continue;
            Wish after = _wish.Copy();
            after.Stranded.Remove(modId);
            after.Marked.Remove(modId);
            LetGo(after);
            if (FirstNewIn(RefusedIn(after), RefusedIn(_wish)) is null)
                _wish = after;
        }
    }

    /// <summary>Whether there is a row for the mod.</summary>
    public bool Knows(string modId)
        => _active.ContainsKey(modId) || _shared.ContainsKey(modId) || _onDisk.ContainsKey(modId);

    /// <summary>
    /// Whether the mod can be asked for a switch: it has a row, or it is chosen and gone from the disk and can only be
    /// taken out.
    /// </summary>
    public bool HasSwitch(string modId)
    {
        if (Knows(modId))
            return true;
        foreach (string gone in ChosenButNotOnDisk)
        {
            if (gone == modId)
                return true;
        }
        return false;
    }

    /// <summary>
    /// The mods that the player has switched on, by their ids: without the root mods, and without those that are in only
    /// because another one needs them. In a choice of the next start those that cannot start are among them, because
    /// nobody has taken them out.
    /// </summary>
    public IReadOnlyList<string> SwitchedOnByThePlayer()
    {
        var switchedOn = new List<string>(_start.LeftOut.Keys);
        foreach (string modId in _wish.Chosen)
        {
            if (IsSwitchedOnIn(_wish, modId))
                switchedOn.Add(modId);
        }
        switchedOn.Sort(StringComparer.Ordinal);
        return switchedOn;
    }

    /// <summary>
    /// The mods that were off after an error and are to run again with the next start, by their ids: the player has
    /// switched them on, or a mod that needs them.
    /// </summary>
    public IReadOnlyList<string> SwitchedOnAgain()
    {
        var again = new List<string>();
        foreach (string modId in _start.Again)
        {
            if (IsChosen(modId))
                again.Add(modId);
        }
        again.Sort(StringComparer.Ordinal);
        return again;
    }

    /// <summary>
    /// The mods that the next start brings in, by those that the player has switched on: each with the mods it needs,
    /// which stand before it. A mod that several need is in each of their groups, and a root mod in none.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> GroupsOfTheStart()
    {
        var groups = new List<IReadOnlyList<string>>();
        foreach (string modId in SwitchedOnByThePlayer())
        {
            if (!_wish.Chosen.Contains(modId))
                continue;
            var group = new List<string>();
            AddWithWhatItNeeds(modId, group, new HashSet<string>(_rootMods, StringComparer.Ordinal));
            groups.Add(group);
        }
        return groups;
    }

    /// <summary>The mods that are in only because another one needs them, by their ids.</summary>
    public IReadOnlyList<string> CameAlong()
    {
        var cameAlong = new List<string>(_wish.CameAlong);
        cameAlong.Sort(StringComparer.Ordinal);
        return cameAlong;
    }

    /// <summary>The switched-on mods that the next start goes without, by their ids.</summary>
    public IReadOnlyList<ModLeftOut> LeftOut()
    {
        var leftOut = new List<ModLeftOut>(_start.LeftOut.Count);
        foreach (LeftOutMod mod in _start.LeftOut.Values)
            leftOut.Add(mod.Mod);
        leftOut.Sort((one, other) => string.CompareOrdinal(one.ModId, other.ModId));
        return leftOut;
    }

    /// <summary>How many of the mods on the disk the next start brings in, the root mods among them.</summary>
    public int CountOfTheStart()
    {
        int count = 0;
        foreach (string modId in _wish.Chosen)
        {
            if (_onDisk.ContainsKey(modId))
                count++;
        }
        return count;
    }

    /// <summary>Whether the disk holds the id more than once.</summary>
    public bool IsRepeated(string modId) => _discovery.RepetitionOf(modId) is not null;

    /// <summary>
    /// One row for each mod: the active ones in load order, the shared ones in use, then the others on the disk.
    /// </summary>
    /// <param name="faultOf">The fault of a mod; null when it has none.</param>
    /// <param name="hasNewVersion">Whether other bytes lie on the disk than a mod was loaded from.</param>
    public IReadOnlyList<EditableModInfo> Rows(Func<string, ModFault?> faultOf, Func<string, bool> hasNewVersion)
    {
        var rows = new List<EditableModInfo>(_active.Count + _shared.Count + _onDisk.Count);
        foreach (string modId in _loadOrder)
            rows.Add(RowOf(modId, _active[modId], faultOf, hasNewVersion));
        foreach (KeyValuePair<string, ModManifest> mod in _shared)
            rows.Add(RowOf(mod.Key, mod.Value, faultOf, hasNewVersion));
        foreach (KeyValuePair<string, DiscoveredModInfo> mod in _onDisk)
        {
            if (!_active.ContainsKey(mod.Key) && !_shared.ContainsKey(mod.Key))
                rows.Add(RowOf(mod.Key, mod.Value.Manifest, faultOf, hasNewVersion));
        }
        return rows;
    }

    /// <summary>What stands between the mod and its other state.</summary>
    public ModSwitch JudgeSwitch(string modId) => PlanSwitch(modId).Switch;

    /// <summary>
    /// Puts the mod into the choice with those it needs, and with the running ones that name it, which are loaded
    /// anew; or takes it out with those that need it and those that had only come with it. A switch that has an
    /// obstacle changes nothing.
    /// </summary>
    public void Switch(string modId)
    {
        Take(PlanSwitch(modId));
        LetGoOfTheStranded();
    }

    /// <summary>
    /// What stands between the mod and a reload, or between a chosen reload and none; null when it is not
    /// running or is about to leave. The running mods that name it among their dependencies, optional or not, can
    /// hold what it gave them, so they are loaded anew too.
    /// </summary>
    public ModSwitch? JudgeReload(string modId) => PlanReload(modId)?.Switch;

    /// <summary>
    /// Marks the mod and the others for a reload, or takes the mark away, and with it the marks that came only with
    /// it.
    /// </summary>
    public void Reload(string modId)
    {
        if (PlanReload(modId) is not { } plan)
            return;
        Take(plan);
        _wish.CameAlong.Remove(modId);
        LetGoOfTheStranded();
    }

    /// <summary>
    /// What the commit does with the mod; in a choice of the next start, in what it differs from the one that is kept.
    /// </summary>
    public ModChange ChangeOf(string modId)
    {
        if (IsForTheNextStart)
        {
            bool isChosen = IsChosen(modId);
            return isChosen == _chosenBefore.Contains(modId) ? ModChange.None
                : isChosen ? ModChange.PutIn
                : ModChange.TakeOut;
        }
        if (_shared.ContainsKey(modId))
            return ModChange.None;
        bool chosen = _wish.Chosen.Contains(modId);
        if (!_active.ContainsKey(modId))
            return chosen ? ModChange.PutIn : ModChange.None;
        if (!chosen)
            return ModChange.TakeOut;
        return IsLoadedAnew(modId, _wish) ? ModChange.Reload : ModChange.None;
    }

    /// <summary>The mods that the commit unloads, each before what it depends on.</summary>
    public IReadOnlyList<string> Leaving()
    {
        var leaving = new List<string>();
        foreach (string modId in _loadOrder)
        {
            if (ChangeOf(modId) != ModChange.None)
                leaving.Add(modId);
        }
        return _loaded.InOrderOfLeaving(leaving);
    }

    /// <summary>
    /// The directories that the commit loads. A chosen mod that does not run and cannot be found any more becomes a
    /// warning. One that runs well and was to be loaded anew becomes an error, because it would be taken out for
    /// nothing.
    /// </summary>
    public IReadOnlyList<string> Arriving(List<ValidationWarning> warnings, List<ValidationError> errors)
    {
        var paths = new List<string>();
        foreach (string modId in _wish.Chosen)
        {
            if (ChangeOf(modId) is not (ModChange.PutIn or ModChange.Reload))
                continue;
            if (_onDisk.TryGetValue(modId, out DiscoveredModInfo? mod))
            {
                paths.Add(mod.Path);
                continue;
            }

            ModDiscoveryProblem? repetition = _discovery.RepetitionOf(modId);
            string message = repetition?.Message ?? $"The mod '{modId}' is not loaded again: it is no longer on the disk.";
            if (IsWell(modId))
                errors.Add(new ValidationError(modId, ValidationErrorKind.MissingDependency, message) { FileAtFault = true });
            else if (repetition is not null)
                warnings.Add(new ValidationWarning(modId, message) { Kind = ValidationWarningKind.RepeatedId });
            else
                warnings.Add(new ValidationWarning(modId, message));
        }
        return paths;
    }

    /// <summary>The id of the mod that the disk holds at a path; what was given when it holds none there.</summary>
    public string IdAt(string path)
    {
        foreach (KeyValuePair<string, DiscoveredModInfo> mod in _onDisk)
        {
            if (string.Equals(mod.Value.Path, path, StringComparison.Ordinal))
                return mod.Key;
        }
        return path;
    }

    /// <summary>Whether the mod was at fault when the choice last looked.</summary>
    public bool IsAtFault(string modId) => _atFault.Contains(modId);

    /// <summary>Whether the manifest of the active mod lets it come back in this run of the game.</summary>
    public bool CanComeBack(string modId) => !_active.TryGetValue(modId, out ModManifest? manifest) || manifest.HotReload;

    private bool IsForTheNextStart => _switchedOnBefore is not null;

    // Whether the choice holds the mod, also when a start has to go without it as things are. One that is off after an
    // error is switched on as far as what is kept goes, and yet it is not in: the player has to switch it on again.
    private bool IsChosen(string modId)
        => _wish.Chosen.Contains(modId) || IsWaiting(modId);

    private bool IsWaiting(string modId)
        => _start.LeftOut.TryGetValue(modId, out LeftOutMod? leftOut) && leftOut.Mod.Kind != ModLeftOut.Off;

    private bool IsSwitchedOnIn(Wish wish, string modId)
        => wish.Chosen.Contains(modId) && !_rootMods.Contains(modId) && !wish.CameAlong.Contains(modId);

    private void ReadLoaded()
    {
        _loadOrder.Clear();
        _active.Clear();
        _shared.Clear();
        _atFault.Clear();
        foreach (ActiveModInfo mod in _loaded.GetActiveMods())
        {
            _loadOrder.Add(mod.ModId);
            _active.Add(mod.ModId, mod.Manifest);
        }
        foreach (ActiveModInfo mod in _loaded.GetSharedMods())
            _shared.Add(mod.ModId, mod.Manifest);
        _atFault.UnionWith(_loaded.GetModsAtFault());
    }

    private void ReadDisk()
    {
        _onDisk.Clear();
        _held.Clear();
        foreach (DiscoveredModInfo mod in _discovery.Mods)
        {
            ModManifest? manifest = _loaded.ManifestAtLoad(mod);
            _onDisk.Add(mod.Manifest.Id, manifest is null ? mod : mod with { Manifest = manifest });
            if (manifest is null)
                _held.Add(mod.Manifest.Id);
        }
    }

    private EditableModInfo RowOf(
        string modId, ModManifest manifest, Func<string, ModFault?> faultOf, Func<string, bool> hasNewVersion)
    {
        bool shared = _shared.ContainsKey(modId);
        return new EditableModInfo(
            modId,
            manifest,
            IsCurrentlyActive: shared || _active.ContainsKey(modId),
            IsPendingActive: shared || IsChosen(modId),
            IsRoot: _rootMods.Contains(modId),
            ChangeOf(modId),
            JudgeSwitch(modId),
            JudgeReload(modId),
            faultOf(modId))
        {
            NewVersionOnDisk = hasNewVersion(modId),
            LoadObstacles = ObstaclesOfTheLoad(modId),
            OffAfterError = IsForTheNextStart && !IsChosen(modId) ? _offRecordOf?.Invoke(modId) : null,
        };
    }

    // The choice was sound when it was made, but the disk can have changed under it since.
    private IReadOnlyList<SwitchObstacle> ObstaclesOfTheLoad(string modId)
    {
        if (IsForTheNextStart)
            return IsWaiting(modId) ? _start.LeftOut[modId].Obstacles : Array.Empty<SwitchObstacle>();
        if (ChangeOf(modId) is not (ModChange.PutIn or ModChange.Reload))
            return Array.Empty<SwitchObstacle>();
        if (WhyItCannotLoad(modId) is { } reason)
            return [new SwitchObstacle(reason)];

        var obstacles = new List<SwitchObstacle>();
        JudgeWhole(modId, _wish, obstacles, others: new List<string>());
        return obstacles;
    }

    private void Take(Plan plan)
    {
        if (!plan.Switch.IsPossible)
            return;
        if (plan.Start is { } start)
            TakeOver(start);
        else
            _wish = plan.After;
    }

    private Plan PlanSwitch(string modId)
    {
        if (IsWaiting(modId))
            return PlanToTakeOutAWaitingOne(modId);

        _cannotCome.Clear();
        Wish after = _wish.Copy();
        var obstacles = new List<SwitchObstacle>();
        var others = new List<string>();
        if (_shared.ContainsKey(modId))
        {
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.SharedBase));
            foreach (string user in _loadOrder)
            {
                if (_wish.Chosen.Contains(user) && Needs(_active[user], modId, _wish))
                    obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, user));
            }
        }
        else if (_wish.Chosen.Contains(modId))
        {
            TakeOut(modId, after, obstacles, others);
        }
        else
        {
            PutIn(modId, after, obstacles, others);
            if (after.Chosen.Contains(modId))
                JudgeWhole(modId, after, obstacles, others);
        }
        Plan plan = PlanOf(modId, obstacles, others, after);
        return IsForTheNextStart && plan.Switch.IsPossible ? AsAStartDoesIt(modId, plan) : plan;
    }

    private Plan? PlanReload(string modId)
    {
        if (!_active.ContainsKey(modId) || !_wish.Chosen.Contains(modId) || _atFault.Contains(modId))
            return null;

        _cannotCome.Clear();
        Wish after = _wish.Copy();
        var obstacles = new List<SwitchObstacle>();
        var others = new List<string>();
        if (!_wish.Reload.Contains(modId))
        {
            if (WhyItCannotReload(modId) is { } reason)
                obstacles.Add(new SwitchObstacle(reason));
            after.Marked.Add(modId);
            after.Reload.Add(modId);
            TakeHoldersAlong(modId, after, obstacles, others);
            if (obstacles.Count > 0)
                return PlanOf(modId, obstacles, others, after);
            BringWhatItNeeds(modId, after, obstacles, others);
            LetGo(after);
        }
        else
        {
            Unmark(modId, after, obstacles, others);
        }
        JudgeWhole(modId, after, obstacles, others);
        return PlanOf(modId, obstacles, others, after);
    }

    // What a mod brings in can take the mod itself along for a reload, and then it is among the others.
    private static Plan PlanOf(string modId, List<SwitchObstacle> obstacles, List<string> others, Wish after)
    {
        others.Remove(modId);
        return new Plan(new ModSwitch(obstacles, obstacles.Count > 0 ? Array.Empty<string>() : others), after);
    }

    // It must not go on beside a new version of a mod that it holds something of, so those are taken back with it.
    private void Unmark(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        wish.Marked.Remove(modId);
        foreach (string provider in LoadedAnewAndHeldBy(modId, wish))
        {
            AddOnce(provider, others);
            if (IsWell(provider))
                wish.Marked.Remove(provider);
            else
                LeaveWithThoseBoundTo(provider, wish, obstacles, others);
        }
        LetGo(wish);

        // The version that goes on can need what the other one did not.
        foreach (string unmarked in _wish.Reload)
        {
            if (wish.Chosen.Contains(unmarked) && !wish.Reload.Contains(unmarked))
                BringWhatItNeeds(unmarked, wish, obstacles, others);
        }
    }

    private void TakeOut(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        if (WhyItStays(modId) is { } reason)
        {
            obstacles.Add(new SwitchObstacle(reason));
            return;
        }

        HashSet<string> refusedBefore = RefusedIn(wish);
        var markedBefore = new List<string>(wish.Reload);
        LeaveWithThoseBoundTo(modId, wish, obstacles, others);

        // A mod that had only come along for a reload goes on as it runs, and another one can have counted on its new
        // version.
        while (obstacles.Count == 0
            && (FirstNewIn(RefusedIn(wish), refusedBefore) ?? FirstWithoutAProvider(markedBefore, wish)) is { } stranded)
        {
            if (WhyItStays(stranded) is not null)
            {
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, stranded));
                return;
            }
            AddOnce(stranded, others);
            LeaveWithThoseBoundTo(stranded, wish, obstacles, others);
        }
    }

    private void LeaveWithThoseBoundTo(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        List<string> dependents = Follow(modId, wish, HasToLeaveWith);
        foreach (string dependent in dependents)
        {
            if (WhyItStays(dependent) is not null)
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, dependent));
            else
                AddOnce(dependent, others);
        }

        wish.Leave(modId);
        foreach (string dependent in dependents)
            wish.Leave(dependent);
        LetGo(wish);
    }

    // The first that goes on as it runs without a mod that is well and that it needs.
    private string? FirstWithoutAProvider(List<string> modIds, Wish wish)
    {
        foreach (string modId in modIds)
        {
            if (wish.Chosen.Contains(modId) && !wish.Reload.Contains(modId) && LacksAProvider(modId, wish))
                return modId;
        }
        return null;
    }

    // Whether the version that runs would go on without a mod that is well and that it needs.
    private bool LacksAProvider(string modId, Wish wish)
    {
        ModManifest manifest = _active[modId];
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (IsWell(needed.ModId) && !IsIn(needed.ModId, wish) && IsNeeded(manifest, needed, wish))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Gives up a load that cannot be. A mod that runs well goes on as it is, and then not beside a new version of one
    /// that it holds something of; another one leaves the choice, and what would be loaded with its help is given up too.
    /// </summary>
    private void TakeBack(string modId, Wish wish)
    {
        if (!wish.Chosen.Contains(modId) || !IsLoadedAnew(modId, wish))
            return;

        List<string> withIt;
        if (IsWell(modId))
        {
            withIt = LoadedAnewAndHeldBy(modId, wish);
            wish.Marked.Remove(modId);
            wish.Reload.Remove(modId);
        }
        else
        {
            withIt = DependentsOf(modId, wish);
            wish.Leave(modId);
        }
        foreach (string other in withIt)
            TakeBack(other, wish);
    }

    // A mod that has left or is at fault stays in the choice when it can come back. One that is not on the disk any
    // more stays too: the commit warns of it.
    private void TakeBackWhatIsLost(HashSet<string> ranWell)
    {
        foreach (string modId in new List<string>(_wish.Chosen))
        {
            if (_spent.Contains(modId) || (_atFault.Contains(modId) && !CanComeBack(modId)))
                TakeBack(modId, _wish);
        }
        foreach (string modId in ranWell)
        {
            if (!IsWell(modId) && _wish.Chosen.Contains(modId) && _onDisk.ContainsKey(modId) && !Complete(modId))
                TakeBack(modId, _wish);
        }
    }

    // Takes in what has to come with a mod of the choice that is loaded. False, and nothing changed, when that cannot
    // be. It is no act of the player, so a running mod that he has taken out stays out.
    private bool Complete(string modId)
    {
        if (WhyItCannotLoad(modId) is not null)
            return false;

        _cannotCome.Clear();
        foreach (string running in _loadOrder)
        {
            if (IsWell(running) && !_wish.Chosen.Contains(running))
                _cannotCome.Add(running);
        }
        Wish after = _wish.Copy();
        var obstacles = new List<SwitchObstacle>();
        var others = new List<string>();
        TakeHoldersAlong(modId, after, obstacles, others);
        BringWhatItNeeds(modId, after, obstacles, others);
        JudgeWhole(modId, after, obstacles, others);
        if (obstacles.Count > 0)
            return false;
        _wish = after;
        return true;
    }

    private bool ComesWithOneThatIsPutIn(string modId)
    {
        foreach (string provider in LoadedAnewAndHeldBy(modId, _wish))
        {
            if (!IsWell(provider))
                return true;
        }
        return false;
    }

    // A mod at fault leaves anyway, so nothing holds it.
    private SwitchObstacleKind? WhyItStays(string modId)
    {
        if (IsForTheNextStart)
            return _rootMods.Contains(modId) ? SwitchObstacleKind.RootMod : null;
        if (!_active.TryGetValue(modId, out ModManifest? manifest) || _atFault.Contains(modId))
            return null;
        if (_rootMods.Contains(modId))
            return SwitchObstacleKind.RootMod;
        return manifest.HotReload ? null : SwitchObstacleKind.NeedsRestart;
    }

    private void PutIn(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        bool atFault = _atFault.Contains(modId);
        if (atFault && !_active[modId].HotReload)
        {
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.AtFault));
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
            return;
        }

        if (IsLoadedAnew(modId, wish) && WhyItCannotLoad(modId) is { } reason)
        {
            if (atFault)
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.AtFault));
            obstacles.Add(new SwitchObstacle(reason));
            return;
        }

        // First, so that a mod that needs this one in turn finds it.
        wish.Chosen.Add(modId);

        // A running mod that comes back into the choice must not go on beside a new version of one that it names.
        if (IsWell(modId) && LoadedAnewAndHeldBy(modId, wish).Count > 0)
        {
            if (WhyItCannotReload(modId) is { } why)
            {
                obstacles.Add(new SwitchObstacle(why));
                return;
            }
            wish.Reload.Add(modId);
        }
        if (IsLoadedAnew(modId, wish))
            TakeHoldersAlong(modId, wish, obstacles, others);
        BringWhatItNeeds(modId, wish, obstacles, others);
    }

    // The running mods that name a mod that is loaded are loaded anew with it, all or none.
    private void TakeHoldersAlong(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        var along = new List<string>();
        foreach (string holder in HoldersOf(modId, wish))
        {
            if (IsLoadedAnew(holder, wish))
                continue;
            if (WhyItCannotReload(holder) is not null)
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, holder));
            else
                along.Add(holder);
        }
        if (obstacles.Count > 0)
            return;

        wish.Reload.UnionWith(along);
        foreach (string holder in along)
            AddOnce(holder, others);

        // Another version can need other mods.
        foreach (string holder in along)
        {
            var ofTheHolder = new List<SwitchObstacle>();
            BringWhatItNeeds(holder, wish, ofTheHolder, others);
            if (ofTheHolder.Count > 0)
                obstacles.Add(ReasonIn(holder, modId, wish));
        }
    }

    private void BringWhatItNeeds(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        bool asksForAll = IsLoadedAnew(modId, wish);
        ModManifest manifest = ManifestOf(modId, wish)!;
        foreach (ModDependency needed in manifest.Dependencies)
        {
            string id = needed.ModId;
            if (IsIn(id, wish) || !IsNeeded(manifest, needed, wish))
                continue;
            if (!asksForAll && !IsWell(id))
                continue;
            if (_cannotCome.Contains(id))
            {
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsMod, id));
                continue;
            }

            Wish before = wish.Copy();
            int othersBefore = others.Count;
            var ofTheOther = new List<SwitchObstacle>();
            if (Knows(id) || IsRepeated(id))
                PutIn(id, wish, ofTheOther, others);
            if (ofTheOther.Count > 0 || !wish.Chosen.Contains(id))
            {
                wish.Become(before);
                _cannotCome.Add(id);
                others.RemoveRange(othersBefore, others.Count - othersBefore);
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsMod, id));
                continue;
            }
            wish.CameAlong.Add(id);
            AddOnce(id, others);
        }
    }

    // One can be brought in first and be taken along for a reload later.
    private static void AddOnce(string modId, List<string> modIds)
    {
        if (!modIds.Contains(modId))
            modIds.Add(modId);
    }

    private SwitchObstacleKind? WhyItCannotLoad(string modId)
    {
        if (IsRepeated(modId))
            return SwitchObstacleKind.RepeatedId;
        if (!_onDisk.ContainsKey(modId))
            return SwitchObstacleKind.NotOnDisk;
        return _spent.Contains(modId) || _held.Contains(modId) ? SwitchObstacleKind.NeedsRestart : null;
    }

    private SwitchObstacleKind? WhyItCannotReload(string modId)
        => _active[modId].HotReload ? WhyItCannotLoad(modId) : SwitchObstacleKind.NeedsRestart;

    // Those who came along leave when nobody is left who needs them, and the marks that came along go with what took
    // them along. A mod that is loaded anew stays until its mark is gone: the version of another one that runs can need
    // it when the new version of that one does not.
    private void LetGo(Wish wish)
    {
        bool again = true;
        while (again)
        {
            again = LetGoOfMarks(wish);
            foreach (string modId in new List<string>(wish.CameAlong))
            {
                if (wish.Reload.Contains(modId) || DependentsOf(modId, wish).Count > 0)
                    continue;
                wish.Leave(modId);
                again = true;
            }
        }
    }

    private bool LetGoOfMarks(Wish wish)
    {
        if (wish.Reload.Count == wish.Marked.Count)
            return false;

        var held = new HashSet<string>(wish.Marked, StringComparer.Ordinal);
        foreach (string modId in wish.Chosen)
        {
            if (wish.Marked.Contains(modId) || (!IsWell(modId) && _onDisk.ContainsKey(modId)))
                held.UnionWith(HoldersOf(modId, wish));
        }
        int before = wish.Reload.Count;
        wish.Reload.IntersectWith(held);
        return wish.Reload.Count != before;
    }

    /// <summary>The mods that a commit of the choice would load and their manifests refuse.</summary>
    private HashSet<string> RefusedIn(Wish wish)
    {
        Dictionary<string, ModManifest> arriving = ArrivingIn(wish);
        var refused = new HashSet<string>(StringComparer.Ordinal);
        foreach (ValidationError error in _loaded.JudgeManifests(arriving, StayingIn(wish)))
        {
            string? modId = arriving.ContainsKey(error.ModId) ? error.ModId : error.ConflictingModId;
            if (modId is not null && wish.Chosen.Contains(modId))
                refused.Add(modId);
        }
        return refused;
    }

    private static string? FirstNewIn(HashSet<string> modIds, HashSet<string> before)
    {
        foreach (string modId in modIds)
        {
            if (!before.Contains(modId))
                return modId;
        }
        return null;
    }

    /// <summary>
    /// Asks what the manifests say against the whole choice, and puts it as what stands in the way of
    /// <paramref name="modId"/>: every reason of it or of a mod that changes with it. What stood against the choice
    /// before is no reason here. A mod that is refused only now, and for another reason, counts on something that
    /// changes.
    /// </summary>
    private void JudgeWhole(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        IReadOnlyList<ValidationError> errors = _loaded.JudgeManifests(ArrivingIn(wish), StayingIn(wish));
        foreach (ValidationError error in errors)
        {
            if (ObstacleIn(error, modId, wish, others) is { } obstacle && !obstacles.Contains(obstacle))
                obstacles.Add(obstacle);
        }
        if (errors.Count > 0 && obstacles.Count == 0 && FirstNewIn(RefusedIn(wish), RefusedIn(_wish)) is { } other)
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, other));
    }

    private SwitchObstacle? ObstacleIn(ValidationError error, string modId, Wish wish, List<string> others)
    {
        string? partner = error.ConflictingModId;
        if (error.ModId != modId && partner != modId)
        {
            // An active mod in a circle has no error of its own.
            if (error.Kind == ValidationErrorKind.CyclicDependency
                && LeadsTo(error.ModId, modId, wish, ofOneKind: true) && LeadsTo(modId, error.ModId, wish, ofOneKind: true))
                return CircleOf(modId, wish, others);
            return others.Contains(error.ModId) ? ReasonIn(error.ModId, modId, wish)
                : partner is not null && others.Contains(partner) ? ReasonIn(partner, modId, wish)
                : null;
        }

        string? other = error.ModId == modId ? partner : error.ModId;
        switch (error.Kind)
        {
            case ValidationErrorKind.MissingDependency:
                return new SwitchObstacle(SwitchObstacleKind.NeedsMod, other);
            case ValidationErrorKind.IncompatibleVersion when other is not null:
                return ConstraintOf(modId, other, wish) is { } needed
                    ? new SwitchObstacle(SwitchObstacleKind.NeedsOtherVersion, other, needed)
                    : new SwitchObstacle(SwitchObstacleKind.NotTheVersionNeeded, other, ConstraintOf(other, modId, wish));
            case ValidationErrorKind.IncompatibleVersion:
            case ValidationErrorKind.IncompatibleContractsVersion:
                return new SwitchObstacle(SwitchObstacleKind.NeedsOtherEngine, Version: EngineOf(ManifestOf(modId, wish)!));
            case ValidationErrorKind.CyclicDependency:
                return CircleOf(modId, wish, others);
            case ValidationErrorKind.BridgeReplacementConflict:
                return new SwitchObstacle(SwitchObstacleKind.ReplacesTheSame, other);
            case ValidationErrorKind.MissingCapability:
                return AbsentGiverFor(ManifestOf(modId, wish)!, wish) is { } giver
                    ? new SwitchObstacle(SwitchObstacleKind.NeedsMod, giver)
                    : new SwitchObstacle(SwitchObstacleKind.NeedsCapability);
            default:
                return new SwitchObstacle(SwitchObstacleKind.LibraryWithCode);
        }
    }

    // The reason itself stands at the other mod, or on the way to it at the one that this mod needs.
    private SwitchObstacle ReasonIn(string other, string modId, Wish wish)
    {
        if (wish.Reload.Contains(other))
            return new SwitchObstacle(SwitchObstacleKind.NeededByMod, other);
        ModManifest manifest = ManifestOf(modId, wish)!;
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (IsNeeded(manifest, needed, wish) && LeadsTo(needed.ModId, other, wish, ofOneKind: false))
                return new SwitchObstacle(SwitchObstacleKind.NeedsMod, needed.ModId);
        }
        return new SwitchObstacle(SwitchObstacleKind.NeedsMod, other);
    }

    // The version of the other mod that this one asks for; null when it does not ask for one.
    private string? ConstraintOf(string modId, string provider, Wish wish)
    {
        foreach (ModDependency needed in ManifestOf(modId, wish)?.Dependencies ?? Array.Empty<ModDependency>())
        {
            if (needed.ModId == provider && needed.Version is { } version)
                return version.ToString();
        }
        return null;
    }

    private static string? EngineOf(ModManifest manifest)
    {
        try
        {
            return manifest.EffectiveApiVersion.ToString();
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private SwitchObstacle CircleOf(string modId, Wish wish, List<string> others)
    {
        foreach (ModDependency needed in ManifestOf(modId, wish)!.Dependencies)
        {
            if (needed.ModId != modId && LeadsTo(needed.ModId, modId, wish, ofOneKind: true))
                return new SwitchObstacle(SwitchObstacleKind.InACircle, needed.ModId);
        }

        // It only leads into a circle, which is closed by a mod that comes with it.
        foreach (string other in others)
        {
            if (IsInACircle(other, wish))
                return ReasonIn(other, modId, wish);
        }

        // Or by mods that were chosen before it.
        foreach (ModDependency needed in ManifestOf(modId, wish)!.Dependencies)
        {
            if (LeadsIntoACircle(needed.ModId, wish))
                return new SwitchObstacle(SwitchObstacleKind.NeedsMod, needed.ModId);
        }
        return new SwitchObstacle(SwitchObstacleKind.InACircle);
    }

    private bool LeadsIntoACircle(string modId, Wish wish)
    {
        foreach (string member in wish.Chosen)
        {
            if (IsInACircle(member, wish) && LeadsTo(modId, member, wish, ofOneKind: true))
                return true;
        }
        return false;
    }

    // A chosen mod that is gone from the disk has no manifest that could close one.
    private bool IsInACircle(string modId, Wish wish)
    {
        if (ManifestOf(modId, wish) is not { } manifest)
            return false;
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (needed.ModId != modId && LeadsTo(needed.ModId, modId, wish, ofOneKind: true))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Whether the dependencies lead from one mod to another, or both are the same. The loader orders only the mods
    /// of one kind among each other, and an optional dependency counts for it.
    /// </summary>
    private bool LeadsTo(string from, string to, Wish wish, bool ofOneKind)
    {
        var asked = new HashSet<string>(StringComparer.Ordinal);
        var ask = new Queue<string>();
        ask.Enqueue(from);
        while (ask.TryDequeue(out string? modId))
        {
            if (!IsIn(modId, wish) || !asked.Add(modId))
                continue;
            if (modId == to)
                return true;

            // A chosen mod can be gone from the disk, and then nothing is known of what it needs.
            if (ManifestOf(modId, wish) is not { } manifest)
                continue;
            foreach (ModDependency needed in manifest.Dependencies)
            {
                if (!ofOneKind || ManifestOf(needed.ModId, wish)?.Kind == manifest.Kind)
                    ask.Enqueue(needed.ModId);
            }
        }
        return false;
    }

    private bool IsIn(string modId, Wish wish) => _shared.ContainsKey(modId) || wish.Chosen.Contains(modId);

    // An active mod that runs without a fault: it leaves only when the player takes it out.
    private bool IsWell(string modId) => _active.ContainsKey(modId) && !_atFault.Contains(modId);

    private bool IsLoadedAnew(string modId, Wish wish) => !IsWell(modId) || wish.Reload.Contains(modId);

    // The manifest of the mod as it will run after the commit; null for one that is neither loaded nor on the disk.
    private ModManifest? ManifestOf(string modId, Wish wish)
    {
        if (_shared.TryGetValue(modId, out ModManifest? manifest))
            return manifest;
        _active.TryGetValue(modId, out manifest);
        return IsLoadedAnew(modId, wish) && _onDisk.TryGetValue(modId, out DiscoveredModInfo? found) ? found.Manifest : manifest;
    }

    private Dictionary<string, ModManifest> ArrivingIn(Wish wish)
    {
        var arriving = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        foreach (string modId in wish.Chosen)
        {
            if (IsLoadedAnew(modId, wish) && _onDisk.TryGetValue(modId, out DiscoveredModInfo? mod))
                arriving.Add(modId, mod.Manifest);
        }
        return arriving;
    }

    private Dictionary<string, ModManifest> StayingIn(Wish wish)
    {
        var staying = new Dictionary<string, ModManifest>(_shared, StringComparer.Ordinal);
        foreach (string modId in _loadOrder)
        {
            if (wish.Chosen.Contains(modId) && !IsLoadedAnew(modId, wish))
                staying.Add(modId, _active[modId]);
        }
        return staying;
    }

    /// <summary>The chosen mods that need this one, directly or through others, those that need them first.</summary>
    private List<string> DependentsOf(string modId, Wish wish) => Follow(modId, wish, IsBoundTo);

    /// <summary>
    /// The running mods that a load of this one takes along, directly or through others; one that names another of
    /// them comes before it. What counts is the version that runs and not the one on the disk.
    /// </summary>
    private List<string> HoldersOf(string modId, Wish wish) => Follow(modId, wish, CanHoldOf);

    // The mods that are loaded and take the running one along.
    private List<string> LoadedAnewAndHeldBy(string modId, Wish wish)
    {
        var found = new List<string>();
        foreach (string provider in _loadOrder)
            AddWhenHeld(provider);
        foreach (string provider in wish.Chosen)
        {
            if (!_active.ContainsKey(provider))
                AddWhenHeld(provider);
        }
        return found;

        void AddWhenHeld(string provider)
        {
            if (provider != modId && wish.Chosen.Contains(provider) && IsLoadedAnew(provider, wish)
                && HoldersOf(provider, wish).Contains(modId))
                found.Add(provider);
        }
    }

    private static List<string> Follow(string modId, Wish wish, Func<string, string, Wish, bool> isBound)
    {
        var found = new List<string>();
        var asked = new HashSet<string>(StringComparer.Ordinal) { modId };
        var ask = new Queue<string>();
        ask.Enqueue(modId);
        while (ask.TryDequeue(out string? provider))
        {
            foreach (string candidate in wish.Chosen)
            {
                if (asked.Contains(candidate) || !isBound(candidate, provider, wish))
                    continue;
                asked.Add(candidate);
                found.Add(candidate);
                ask.Enqueue(candidate);
            }
        }
        found.Reverse();
        return found;
    }

    // A mod that stays as it is has done without a provider that is at fault or gone.
    private bool IsBoundTo(string modId, string provider, Wish wish)
        => Needs(ManifestOf(modId, wish), provider, wish) && (IsLoadedAnew(modId, wish) || IsWell(provider));

    // The same when the provider is taken out: a running mod that only came along for a reload can go on as it is.
    private bool HasToLeaveWith(string modId, string provider, Wish wish)
        => IsBoundTo(modId, provider, wish)
            && (IsWell(provider) || !IsWell(modId) || wish.Marked.Contains(modId));

    // A running mod can hold what one that it names gave it, required or not. One that does not run holds nothing.
    private bool CanHoldOf(string modId, string provider, Wish wish)
    {
        if (!IsWell(modId))
            return false;
        foreach (ModDependency named in _active[modId].Dependencies)
        {
            if (string.Equals(named.ModId, provider, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private bool Needs(ModManifest? manifest, string modId, Wish wish)
    {
        if (manifest is null)
            return false;
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (string.Equals(needed.ModId, modId, StringComparison.Ordinal) && IsNeeded(manifest, needed, wish))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Whether the mod cannot come in without the dependency. That holds for an optional one too when it is the one
    /// that gives a capability the mod requires (<see cref="ManifestRules.CanGive"/>).
    /// </summary>
    private bool IsNeeded(ModManifest manifest, ModDependency dependency, Wish wish)
    {
        if (!dependency.IsOptional)
            return true;
        if (!ManifestRules.HasToBeGivenItsCapabilities(manifest))
            return false;
        foreach (string token in manifest.Capabilities.Required)
        {
            if (GiverOf(manifest, token, wish) == dependency.ModId)
                return true;
        }
        return false;
    }

    // The mod that would give a capability and is not in the choice; null when each one is in or has nobody to give it.
    private string? AbsentGiverFor(ModManifest manifest, Wish wish)
    {
        foreach (string token in manifest.Capabilities.Required)
        {
            if (GiverOf(manifest, token, wish) is { } giver && !IsIn(giver, wish))
                return giver;
        }
        return null;
    }

    /// <summary>
    /// The dependency that gives the mod a capability; null when none can. One id can begin another, so the longest
    /// that fits the token owns it. Among those that only declare it, one that is in anyway comes first. Before all of
    /// that, one that a start has to go without comes last.
    /// </summary>
    private string? GiverOf(ModManifest manifest, string token, Wish wish)
    {
        string? giver = null;
        var best = (CanStart: false, OwnedBy: -1, IsRequired: false, IsIn: false);
        foreach (ModDependency dependency in manifest.Dependencies)
        {
            string id = dependency.ModId;
            bool isOwner = ManifestRules.IsNamedAfter(token, id);
            if (!isOwner && !ManifestRules.CanGive(id, ManifestOf(id, wish), token))
                continue;
            var rank = (
                CanStart: !_start.Barred.ContainsKey(id),
                OwnedBy: isOwner ? id.Length : 0,
                IsRequired: !dependency.IsOptional,
                IsIn: IsIn(id, wish) || _foreseen.Contains(id));
            if (rank.CompareTo(best) <= 0)
                continue;
            best = rank;
            giver = id;
        }
        return giver;
    }

    private StartState StartWithWhatWasBefore()
    {
        StartState before = StartWith(_switchedOnBefore!, new HashSet<string>(StringComparer.Ordinal));
        _chosenBefore.Clear();
        _chosenBefore.UnionWith(before.Wish.Chosen);
        foreach (LeftOutMod mod in before.LeftOut.Values)
        {
            if (mod.Mod.Kind != ModLeftOut.Off)
                _chosenBefore.Add(mod.Mod.ModId);
        }
        return before;
    }

    private void TakeOver(StartState start)
    {
        _start = start;
        _wish = start.Wish;
    }

    /// <summary>
    /// Works out which mods a start brings in for those that are switched on. The answer depends on these and on the disk
    /// alone, and not on the order in which the player has made his choice. Each turn bars at least one more mod, so it
    /// ends.
    /// </summary>
    /// <param name="switchedOn">What the player has switched on.</param>
    /// <param name="again">The mods whose record of an error counts no more.</param>
    private StartState StartWith(IEnumerable<string> switchedOn, HashSet<string> again)
    {
        var wanted = new SortedSet<string>(switchedOn, StringComparer.Ordinal);
        wanted.ExceptWith(_rootMods);
        StartState current = _start;
        var start = new StartState { Again = again };

        // The rules ask it who is barred.
        _start = start;
        BarThoseThatAreOff(start);
        foreach (string modId in wanted)
        {
            if (!_onDisk.ContainsKey(modId))
                LeaveOut(modId, ModLeftOut.NotOnDisk, WhyItIsNotOnDisk(modId), new SwitchObstacle(
                    IsRepeated(modId) ? SwitchObstacleKind.RepeatedId : SwitchObstacleKind.NotOnDisk));
            else if (OffRecordOf(modId) is { } record)
                start.LeftOut.Add(modId, new LeftOutMod(
                    new ModLeftOut(modId, ModLeftOut.Off, record.Reason, record.Version), Array.Empty<SwitchObstacle>()));
        }

        do
        {
            wanted.ExceptWith(start.LeftOut.Keys);
            start.Wish = new Wish();
            start.Wish.Chosen.UnionWith(_rootMods);
            start.Wish.Chosen.UnionWith(wanted);
            Foresee(wanted);
        }
        while (LeaveOutThoseInNeed(wanted, start.Wish) || BarTheRefused(wanted, start.Wish));

        _foreseen.Clear();
        _start = current;
        return start;
    }

    private void BarThoseThatAreOff(StartState start)
    {
        foreach (string modId in _onDisk.Keys)
        {
            if (OffRecordOf(modId) is { } record)
                start.Barred.Add(modId, $"it is off after an error: {record.Reason}");
        }
    }

    // A root mod never gets a record; the scene does not start without it.
    private ModOffRecord? OffRecordOf(string modId)
        => _rootMods.Contains(modId) || _start.Again.Contains(modId) ? null : _offRecordOf?.Invoke(modId);

    // With them known, a capability is not asked of a mod that nobody else needs while another one gives it anyway.
    private void Foresee(IEnumerable<string> wanted)
    {
        _foreseen.Clear();
        var ask = new Queue<string>(wanted);
        while (ask.TryDequeue(out string? modId))
        {
            if (!_onDisk.TryGetValue(modId, out DiscoveredModInfo? mod))
                continue;
            foreach (ModDependency needed in mod.Manifest.Dependencies)
            {
                if (!needed.IsOptional && !_start.Barred.ContainsKey(needed.ModId) && _foreseen.Add(needed.ModId))
                    ask.Enqueue(needed.ModId);
            }
        }
    }

    // Brings in what the switched-on mods need. True when one of them needs a mod that cannot be had.
    private bool LeaveOutThoseInNeed(IEnumerable<string> wanted, Wish wish)
    {
        bool any = false;
        foreach (string modId in wanted)
        {
            _cannotCome.Clear();
            _cannotCome.UnionWith(_start.Barred.Keys);
            var obstacles = new List<SwitchObstacle>();
            BringWhatItNeeds(modId, wish, obstacles, others: new List<string>());
            if (obstacles.Count == 0)
                continue;
            LeaveOut(modId, ModLeftOut.NeedsAnother, WhyItIsInNeed(modId, obstacles[0].OtherModId!), [.. obstacles]);
            any = true;
        }
        return any;
    }

    /// <summary>
    /// Asks what the manifests say against the start, and bars those that are to blame. Reasons that lie in one mod come
    /// first: two mods that do not go together can do so when one of them does not start anyway. True when a mod was barred.
    /// </summary>
    private bool BarTheRefused(SortedSet<string> wanted, Wish wish)
    {
        var refused = new List<(string ModId, ValidationError Error)>();
        int first = int.MaxValue;
        foreach (ValidationError error in _loaded.JudgeManifests(ArrivingIn(wish), StayingIn(wish)))
        {
            if (ToBlameFor(error, wish) is not { } modId)
                continue;
            int order = OrderOf(error, modId, wish);
            if (order < first)
            {
                first = order;
                refused.Clear();
            }
            if (order == first)
                refused.Add((modId, error));
        }

        // One mod can have several errors, and the first is enough.
        int barredBefore = _start.Barred.Count;
        foreach ((string modId, ValidationError error) in refused)
        {
            if (_start.Barred.ContainsKey(modId))
                continue;
            string kind = error.Kind == ValidationErrorKind.MissingDependency ? ModLeftOut.NeedsAnother : ModLeftOut.Refused;
            if (wanted.Contains(modId))
                LeaveOut(modId, kind, error.Message, ObstacleIn(error, modId, wish, others: new List<string>())!);
            else
                _start.Barred.Add(modId, error.Message);
        }
        return _start.Barred.Count > barredBefore;
    }

    // The mod that goes for an error. A root mod does not go, so there it is the other one; null when both are root mods.
    // Of two that replace the same system one that the player has switched on stays when the other only came along, and
    // one stays when both did. One that came along to give a capability goes when it is of the wrong version, because
    // another mod can give it too.
    private string? ToBlameFor(ValidationError error, Wish wish)
    {
        string? partner = error.ConflictingModId;
        if (!CanGo(error.ModId))
            return partner is not null && CanGo(partner) ? partner : null;
        if (partner is null || !CanGo(partner))
            return error.ModId;
        if (error.Kind == ValidationErrorKind.IncompatibleVersion
            && wish.CameAlong.Contains(partner) && IsOptionalFor(error.ModId, partner))
            return partner;
        if (error.Kind != ValidationErrorKind.BridgeReplacementConflict)
            return error.ModId;

        // Each of the two has an error of its own.
        bool cameAlong = wish.CameAlong.Contains(error.ModId);
        bool goes = cameAlong == wish.CameAlong.Contains(partner)
            ? !cameAlong || string.CompareOrdinal(error.ModId, partner) > 0
            : cameAlong;
        return goes ? error.ModId : null;

        bool IsOptionalFor(string modId, string provider)
        {
            foreach (ModDependency needed in ManifestOf(modId, wish)!.Dependencies)
            {
                if (needed.ModId == provider)
                    return needed.IsOptional;
            }
            return false;
        }

        bool CanGo(string modId) => wish.Chosen.Contains(modId) && !_rootMods.Contains(modId);
    }

    // Which errors count first. A circle is opened at a mod that only came along, if it has one. A mod that only leads into
    // a circle has an error too, and it is not to blame.
    private int OrderOf(ValidationError error, string modId, Wish wish) => error.Kind switch
    {
        ValidationErrorKind.CyclicDependency when !IsInACircle(modId, wish) => 4,
        ValidationErrorKind.CyclicDependency => wish.CameAlong.Contains(modId) ? 1 : 3,
        ValidationErrorKind.BridgeReplacementConflict => 3,
        ValidationErrorKind.IncompatibleVersion when error.ConflictingModId is not null => 2,
        _ => 0,
    };

    private void LeaveOut(string modId, string kind, string reason, params SwitchObstacle[] obstacles)
    {
        string version = _onDisk.TryGetValue(modId, out DiscoveredModInfo? mod) ? mod.Manifest.Version : "";
        _start.LeftOut.Add(modId, new LeftOutMod(new ModLeftOut(modId, kind, reason, version), obstacles));
        _start.Barred.TryAdd(modId, kind == ModLeftOut.NeedsAnother ? "it needs a mod that does not start" : reason);
    }

    private string WhyItIsNotOnDisk(string modId)
        => _discovery.RepetitionOf(modId)?.Message ?? $"The mod '{modId}' is not on the disk.";

    private string WhyItIsInNeed(string modId, string needed)
    {
        string reason = _start.Barred.GetValueOrDefault(needed)
            ?? (_onDisk.ContainsKey(needed) ? "it needs a mod that does not start" : WhyItIsNotOnDisk(needed));
        return $"Mod '{modId}' needs '{needed}', which does not start: {reason}";
    }

    private Plan PlanToTakeOutAWaitingOne(string modId)
    {
        var switchedOn = new List<string>(SwitchedOnByThePlayer());
        switchedOn.Remove(modId);
        return PlanOfAStart(modId, named: Array.Empty<string>(), StartWith(switchedOn, _start.Again));
    }

    private Plan AsAStartDoesIt(string modId, Plan plan)
    {
        var switchedOn = new HashSet<string>(_start.LeftOut.Keys, StringComparer.Ordinal);
        var again = new HashSet<string>(_start.Again, StringComparer.Ordinal);
        again.IntersectWith(switchedOn);
        foreach (string chosen in plan.After.Chosen)
        {
            if (IsSwitchedOnIn(plan.After, chosen))
                switchedOn.Add(chosen);
            if (_offRecordOf?.Invoke(chosen) is not null)
                again.Add(chosen);
        }
        return PlanOfAStart(modId, plan.Switch.Others, StartWith(switchedOn, again));
    }

    /// <summary>
    /// The change that leads to another start. Which mod comes along for a capability can depend on what is switched on
    /// besides, so more mods can come and go than the change alone names. A mod that could not start before and now can
    /// is not named: it was chosen already.
    /// </summary>
    /// <param name="modId">The mod that is switched.</param>
    /// <param name="named">The others that the change names. They come first, in this order.</param>
    /// <param name="start">What a start does after it.</param>
    private Plan PlanOfAStart(string modId, IReadOnlyList<string> named, StartState start)
    {
        if (start.LeftOut.TryGetValue(modId, out LeftOutMod? refused))
            return new Plan(new ModSwitch(refused.Obstacles, Array.Empty<string>()), start.Wish, start);

        var changed = new List<string>();
        foreach (string other in start.Wish.Chosen)
        {
            if (other != modId && !IsChosen(other))
                changed.Add(other);
        }
        foreach (string other in _wish.Chosen)
        {
            if (other != modId && !start.Wish.Chosen.Contains(other)
                && (IsSwitchedOnIn(_wish, other) || Contains(named, other)))
                changed.Add(other);
        }
        changed.Sort(StringComparer.Ordinal);

        var others = new List<string>();
        foreach (string other in named)
        {
            if (changed.Remove(other))
                others.Add(other);
        }
        others.AddRange(changed);
        return new Plan(new ModSwitch(Array.Empty<SwitchObstacle>(), others), start.Wish, start);
    }

    private static bool Contains(IReadOnlyList<string> modIds, string modId)
    {
        foreach (string one in modIds)
        {
            if (one == modId)
                return true;
        }
        return false;
    }

    private void AddWithWhatItNeeds(string modId, List<string> group, HashSet<string> asked)
    {
        if (!asked.Add(modId))
            return;
        ModManifest manifest = _onDisk[modId].Manifest;
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (_wish.Chosen.Contains(needed.ModId) && IsNeeded(manifest, needed, _wish))
                AddWithWhatItNeeds(needed.ModId, group, asked);
        }
        group.Add(modId);
    }

    /// <summary>The choice itself, apart from what is loaded, so that a change can be tried on a copy.</summary>
    private sealed class Wish
    {
        /// <summary>The regular and shared mods that shall be active after the commit, without the shared ones that are.</summary>
        public HashSet<string> Chosen { get; private set; } = new(StringComparer.Ordinal);

        /// <summary>Those of them that run and shall be loaded anew.</summary>
        public HashSet<string> Reload { get; private set; } = new(StringComparer.Ordinal);

        /// <summary>Those to be loaded anew for their own sake; the rest of them came with one of these.</summary>
        public HashSet<string> Marked { get; private set; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Those of the marked ones that the player has not marked: the version that runs lacks what it needs.
        /// </summary>
        public HashSet<string> Stranded { get; private set; } = new(StringComparer.Ordinal);

        /// <summary>Those that are chosen only because another one needs them.</summary>
        public HashSet<string> CameAlong { get; private set; } = new(StringComparer.Ordinal);

        public Wish Copy()
        {
            var copy = new Wish();
            copy.Become(this);
            return copy;
        }

        public void Become(Wish other)
        {
            Chosen = new HashSet<string>(other.Chosen, StringComparer.Ordinal);
            Reload = new HashSet<string>(other.Reload, StringComparer.Ordinal);
            Marked = new HashSet<string>(other.Marked, StringComparer.Ordinal);
            Stranded = new HashSet<string>(other.Stranded, StringComparer.Ordinal);
            CameAlong = new HashSet<string>(other.CameAlong, StringComparer.Ordinal);
        }

        public void Leave(string modId)
        {
            Chosen.Remove(modId);
            Reload.Remove(modId);
            Marked.Remove(modId);
            Stranded.Remove(modId);
            CameAlong.Remove(modId);
        }
    }

    /// <summary>
    /// A change of the choice that was tried: what stands against it, and the choice after it. <c>Start</c> is what a
    /// start makes of that choice; null in a choice over what runs.
    /// </summary>
    private sealed record Plan(ModSwitch Switch, Wish After, StartState? Start = null);

    /// <summary>What a start makes of the mods that are switched on.</summary>
    private sealed class StartState
    {
        /// <summary>The mods that it brings in, the root mods among them.</summary>
        public Wish Wish { get; set; } = new();

        /// <summary>The switched-on mods that it goes without.</summary>
        public Dictionary<string, LeftOutMod> LeftOut { get; } = new(StringComparer.Ordinal);

        /// <summary>All mods on the disk that it has to go without, switched on or not, each with the reason.</summary>
        public Dictionary<string, string> Barred { get; } = new(StringComparer.Ordinal);

        /// <summary>The mods whose record of an error counts no more.</summary>
        public HashSet<string> Again { get; init; } = new(StringComparer.Ordinal);
    }

    /// <summary>A switched-on mod that a start goes without, with the reason in words for the log and for a row.</summary>
    private sealed record LeftOutMod(ModLeftOut Mod, IReadOnlyList<SwitchObstacle> Obstacles);
}
