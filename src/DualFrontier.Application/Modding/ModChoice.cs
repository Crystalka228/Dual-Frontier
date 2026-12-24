using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What the player has chosen in one editing session, and which further choices the rules leave open. It decides
/// from manifests alone and changes no mod. A change is tried on a copy of the choice, and the pipeline judges the
/// manifests of the whole copy (<see cref="ManifestRules"/>), so what is offered here is not refused there for a
/// reason that manifests show.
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
/// </summary>
internal sealed class ModChoice
{
    private readonly ModIntegrationPipeline _pipeline;
    private readonly ModDiscovery _discovery;
    private readonly IReadOnlySet<string> _rootMods;
    private readonly IReadOnlySet<string> _spent;

    // The mods on the disk with the manifests they would run with, and those whose id only a restart frees.
    private readonly Dictionary<string, DiscoveredModInfo> _onDisk = new(StringComparer.Ordinal);
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);

    private readonly List<string> _loadOrder = new();
    private readonly Dictionary<string, ModManifest> _active = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModManifest> _shared = new(StringComparer.Ordinal);
    private readonly HashSet<string> _atFault = new(StringComparer.Ordinal);
    private Wish _wish = new();

    /// <param name="pipeline">What is loaded, and what is at fault.</param>
    /// <param name="discovery">What lies on the disk.</param>
    /// <param name="rootMods">The mods the distribution names.</param>
    /// <param name="spent">
    /// The mods that only a restart brings back: they faulted, and their manifest says <c>hotReload: false</c>.
    /// </param>
    public ModChoice(
        ModIntegrationPipeline pipeline,
        ModDiscovery discovery,
        IReadOnlySet<string> rootMods,
        IReadOnlySet<string> spent)
    {
        _pipeline = pipeline;
        _discovery = discovery;
        _rootMods = rootMods;
        _spent = spent;

        ReadPipeline();
        foreach (string modId in _loadOrder)
        {
            if (!_atFault.Contains(modId))
                _wish.Chosen.Add(modId);
        }
    }

    /// <summary>What was found and cannot be loaded.</summary>
    public IReadOnlyList<ModDiscoveryProblem> Problems => _discovery.Problems;

    /// <summary>
    /// Takes over what a refused commit has changed. The choice of the player stays, but for a mod that cannot
    /// come back, and for what can no longer come in without it.
    /// </summary>
    public void Refresh()
    {
        ReadPipeline();
        _wish.Reload.IntersectWith(_loadOrder);
        _wish.Marked.IntersectWith(_loadOrder);
        _wish.Chosen.ExceptWith(_spent);
        foreach (string modId in _atFault)
        {
            if (!CanComeBack(modId))
                _wish.Leave(modId);
        }

        while (LeaveTheRefused())
        {
        }
        LetGo(_wish);
    }

    /// <summary>Whether there is a row for the mod.</summary>
    public bool Knows(string modId)
        => _active.ContainsKey(modId) || _shared.ContainsKey(modId) || _onDisk.ContainsKey(modId);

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
    /// Puts the mod into the choice with those it needs, or takes it out with those that need it and those that
    /// had only come with it. A switch that has an obstacle changes nothing.
    /// </summary>
    public void Switch(string modId) => Take(PlanSwitch(modId));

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
    }

    /// <summary>What the commit does with the mod.</summary>
    public ModChange ChangeOf(string modId)
    {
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
        return _pipeline.InOrderOfLeaving(leaving);
    }

    /// <summary>
    /// The directories that the commit loads. A mod that is chosen and cannot be found any more becomes a
    /// warning: it was active when the session began and left without the player.
    /// </summary>
    public IReadOnlyList<string> Arriving(List<ValidationWarning> warnings)
    {
        var paths = new List<string>();
        foreach (string modId in _wish.Chosen)
        {
            if (ChangeOf(modId) is not (ModChange.PutIn or ModChange.Reload))
                continue;
            if (_onDisk.TryGetValue(modId, out DiscoveredModInfo? mod))
                paths.Add(mod.Path);
            else if (_discovery.RepetitionOf(modId) is { } repetition)
                warnings.Add(new ValidationWarning(modId, repetition.Message) { Kind = ValidationWarningKind.RepeatedId });
            else
                warnings.Add(new ValidationWarning(modId, $"The mod '{modId}' is not loaded again: it is no longer on the disk."));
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

    private void ReadPipeline()
    {
        _loadOrder.Clear();
        _active.Clear();
        _shared.Clear();
        _atFault.Clear();
        _onDisk.Clear();
        _held.Clear();
        foreach (ActiveModInfo mod in _pipeline.GetActiveMods())
        {
            _loadOrder.Add(mod.ModId);
            _active.Add(mod.ModId, mod.Manifest);
        }
        foreach (ActiveModInfo mod in _pipeline.GetSharedMods())
            _shared.Add(mod.ModId, mod.Manifest);
        _atFault.UnionWith(_pipeline.GetModsAtFault());
        foreach (DiscoveredModInfo mod in _discovery.Mods)
        {
            ModManifest? manifest = _pipeline.ManifestAtLoad(mod);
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
            IsPendingActive: shared || _wish.Chosen.Contains(modId),
            IsRoot: _rootMods.Contains(modId),
            ChangeOf(modId),
            JudgeSwitch(modId),
            JudgeReload(modId),
            faultOf(modId))
        {
            NewVersionOnDisk = hasNewVersion(modId),
        };
    }

    private void Take(Plan plan)
    {
        if (plan.Switch.IsPossible)
            _wish = plan.After;
    }

    private Plan PlanSwitch(string modId)
    {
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
        return PlanOf(obstacles, others, after);
    }

    private Plan? PlanReload(string modId)
    {
        if (!_active.ContainsKey(modId) || !_wish.Chosen.Contains(modId) || _atFault.Contains(modId))
            return null;

        Wish after = _wish.Copy();
        var obstacles = new List<SwitchObstacle>();
        var others = new List<string>();
        bool mark = !_wish.Reload.Contains(modId);

        // Who holds what of whom is a matter of the versions that run and not of those on the disk.
        Wish asItRuns = _wish.Copy();
        asItRuns.Reload.Clear();
        if (mark)
        {
            if (WhyItCannotReload(modId) is { } reason)
                obstacles.Add(new SwitchObstacle(reason));
            foreach (string dependent in HoldersOf(modId, asItRuns))
            {
                if (IsLoadedAnew(dependent, _wish))
                    continue;
                if (WhyItCannotReload(dependent) is not null)
                    obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, dependent));
                else
                    others.Add(dependent);
            }
            after.Marked.Add(modId);
            after.Reload.Add(modId);
            after.Reload.UnionWith(others);
        }
        else
        {
            foreach (string provider in _loadOrder)
            {
                if (provider != modId && _wish.Reload.Contains(provider)
                    && HoldersOf(provider, asItRuns).Contains(modId))
                    others.Add(provider);
            }
            Unmark(modId, others, after, asItRuns);
        }
        if (obstacles.Count > 0)
            return PlanOf(obstacles, others, after);

        // Another version can need other mods.
        foreach (string other in others.ToArray())
        {
            var ofTheOther = new List<SwitchObstacle>();
            BringWhatItNeeds(other, after, ofTheOther, others);
            if (ofTheOther.Count > 0)
                obstacles.Add(ReasonIn(other, modId, after));
        }
        BringWhatItNeeds(modId, after, obstacles, others);
        LetGo(after);
        JudgeWhole(modId, after, obstacles, others);
        return PlanOf(obstacles, others, after);
    }

    private static Plan PlanOf(List<SwitchObstacle> obstacles, List<string> others, Wish after)
        => new(new ModSwitch(obstacles, obstacles.Count > 0 ? Array.Empty<string>() : others), after);

    // With the mod go the marks of those it must not stay beside, and then those that came only with one of them. A
    // mark of the player stays, and so does one that a mod takes along which keeps its own.
    private void Unmark(string modId, List<string> providers, Wish wish, Wish asItRuns)
    {
        var gone = new List<string>(providers) { modId };
        wish.Marked.ExceptWith(gone);
        wish.Reload.ExceptWith(gone);

        var cameWithThem = new HashSet<string>(StringComparer.Ordinal);
        foreach (string one in gone)
            cameWithThem.UnionWith(HoldersOf(one, asItRuns));
        cameWithThem.ExceptWith(wish.Marked);

        var heldByTheRest = new HashSet<string>(StringComparer.Ordinal);
        foreach (string marked in wish.Reload)
        {
            if (!cameWithThem.Contains(marked))
                heldByTheRest.UnionWith(HoldersOf(marked, asItRuns));
        }
        cameWithThem.ExceptWith(heldByTheRest);
        wish.Reload.ExceptWith(cameWithThem);
    }

    private void TakeOut(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        if (WhyItStays(modId) is { } reason)
        {
            obstacles.Add(new SwitchObstacle(reason));
            return;
        }

        foreach (string dependent in DependentsOf(modId, wish))
        {
            if (WhyItStays(dependent) is not null)
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, dependent));
            else
                others.Add(dependent);
        }

        wish.Leave(modId);
        foreach (string other in others)
            wish.Leave(other);
        LetGo(wish);
    }

    // A mod at fault leaves anyway, so nothing holds it.
    private SwitchObstacleKind? WhyItStays(string modId)
    {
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
        BringWhatItNeeds(modId, wish, obstacles, others);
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

            Wish before = wish.Copy();
            int othersBefore = others.Count;
            var ofTheOther = new List<SwitchObstacle>();
            if (Knows(id) || IsRepeated(id))
                PutIn(id, wish, ofTheOther, others);
            if (ofTheOther.Count > 0 || !wish.Chosen.Contains(id))
            {
                wish.Become(before);
                others.RemoveRange(othersBefore, others.Count - othersBefore);
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsMod, id));
                continue;
            }
            wish.CameAlong.Add(id);
            others.Add(id);
        }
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

    // Those who came along leave when nobody is left who needs them.
    private void LetGo(Wish wish)
    {
        bool again = true;
        while (again)
        {
            again = false;
            foreach (string modId in new List<string>(wish.CameAlong))
            {
                if (DependentsOf(modId, wish).Count > 0)
                    continue;
                wish.Leave(modId);
                again = true;
            }
        }
    }

    private bool LeaveTheRefused()
    {
        Dictionary<string, ModManifest> arriving = ArrivingIn(_wish);
        bool anyLeft = false;
        foreach (ValidationError error in _pipeline.JudgeManifests(arriving, StayingIn(_wish)))
        {
            string? refused = arriving.ContainsKey(error.ModId) ? error.ModId : error.ConflictingModId;
            if (refused is not null && _wish.Chosen.Contains(refused))
            {
                _wish.Leave(refused);
                anyLeft = true;
            }
        }
        return anyLeft;
    }

    /// <summary>
    /// Asks what the manifests say against the whole choice, and puts it as what stands in the way of
    /// <paramref name="modId"/>. Without that mod nothing stood against the choice, so every reason is one of it or of
    /// a mod that changes with it.
    /// </summary>
    private void JudgeWhole(string modId, Wish wish, List<SwitchObstacle> obstacles, List<string> others)
    {
        foreach (ValidationError error in _pipeline.JudgeManifests(ArrivingIn(wish), StayingIn(wish)))
        {
            if (ObstacleIn(error, modId, wish, others) is { } obstacle && !obstacles.Contains(obstacle))
                obstacles.Add(obstacle);
        }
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
        return new SwitchObstacle(SwitchObstacleKind.InACircle);
    }

    private bool IsInACircle(string modId, Wish wish)
    {
        foreach (ModDependency needed in ManifestOf(modId, wish)!.Dependencies)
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
            foreach (ModDependency needed in ManifestOf(modId, wish)!.Dependencies)
            {
                if (!ofOneKind || ManifestOf(needed.ModId, wish)?.Kind == ManifestOf(modId, wish)!.Kind)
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
    /// The running mods that a reload of this one takes along, directly or through others; one that names another of
    /// them comes before it.
    /// </summary>
    private List<string> HoldersOf(string modId, Wish wish) => Follow(modId, wish, CanHoldOf);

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
    /// that fits the token owns it. Among those that only declare it, one that is in anyway comes first.
    /// </summary>
    private string? GiverOf(ModManifest manifest, string token, Wish wish)
    {
        string? giver = null;
        var best = (OwnedBy: -1, IsRequired: false, IsIn: false);
        foreach (ModDependency dependency in manifest.Dependencies)
        {
            string id = dependency.ModId;
            bool isOwner = ManifestRules.IsNamedAfter(token, id);
            if (!isOwner && !ManifestRules.CanGive(id, ManifestOf(id, wish), token))
                continue;
            var rank = (OwnedBy: isOwner ? id.Length : 0, IsRequired: !dependency.IsOptional, IsIn: IsIn(id, wish));
            if (rank.CompareTo(best) <= 0)
                continue;
            best = rank;
            giver = id;
        }
        return giver;
    }

    /// <summary>The choice itself, apart from what is loaded, so that a change can be tried on a copy.</summary>
    private sealed class Wish
    {
        /// <summary>The regular and shared mods that shall be active after the commit, without the shared ones that are.</summary>
        public HashSet<string> Chosen { get; private set; } = new(StringComparer.Ordinal);

        /// <summary>Those of them that run and shall be loaded anew.</summary>
        public HashSet<string> Reload { get; private set; } = new(StringComparer.Ordinal);

        /// <summary>Those to be loaded anew that the player marked; the rest of them came with one of these.</summary>
        public HashSet<string> Marked { get; private set; } = new(StringComparer.Ordinal);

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
            CameAlong = new HashSet<string>(other.CameAlong, StringComparer.Ordinal);
        }

        public void Leave(string modId)
        {
            Chosen.Remove(modId);
            Reload.Remove(modId);
            Marked.Remove(modId);
            CameAlong.Remove(modId);
        }
    }

    /// <summary>A change of the choice that was tried: what stands against it, and the choice after it.</summary>
    private sealed record Plan(ModSwitch Switch, Wish After);
}
