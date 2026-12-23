using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What the player has chosen in one editing session, and which further choices the rules leave open. It decides
/// from manifests alone and changes no mod; <see cref="ModIntegrationPipeline"/> judges the batch again when it
/// is loaded.
///
/// <para>
/// A mod at fault leaves with the next commit (MOD_OS_ARCHITECTURE section 9.5, the fault path), so it is not in
/// the choice from the start. Chosen again, it is loaded anew.
/// </para>
/// </summary>
internal sealed class ModChoice
{
    private readonly ModDiscovery _discovery;
    private readonly IReadOnlySet<string> _rootMods;
    private readonly IReadOnlySet<string> _spent;
    private readonly Dictionary<string, DiscoveredModInfo> _onDisk = new(StringComparer.Ordinal);
    private readonly HashSet<string> _chosen = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reload = new(StringComparer.Ordinal);

    // In load order, so a mod stands behind what it needs.
    private readonly List<string> _loadOrder = new();
    private readonly Dictionary<string, ModManifest> _active = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModManifest> _shared = new(StringComparer.Ordinal);
    private readonly HashSet<string> _atFault = new(StringComparer.Ordinal);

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
        _discovery = discovery;
        _rootMods = rootMods;
        _spent = spent;
        foreach (DiscoveredModInfo mod in discovery.Mods)
            _onDisk.Add(mod.Manifest.Id, mod);

        ReadActive(pipeline);
        foreach (string modId in _loadOrder)
        {
            if (!_atFault.Contains(modId))
                _chosen.Add(modId);
        }
    }

    /// <summary>What was found and cannot be loaded.</summary>
    public IReadOnlyList<ModDiscoveryProblem> Problems => _discovery.Problems;

    /// <summary>
    /// Takes over what a refused commit has changed. The choice of the player stays, but for a mod that cannot
    /// come back.
    /// </summary>
    public void Refresh(ModIntegrationPipeline pipeline)
    {
        ReadActive(pipeline);
        _reload.Clear();
        _chosen.ExceptWith(_spent);
    }

    /// <summary>Whether there is a row for the mod.</summary>
    public bool Knows(string modId)
        => _active.ContainsKey(modId) || _shared.ContainsKey(modId) || _onDisk.ContainsKey(modId);

    /// <summary>Whether the disk holds the id more than once.</summary>
    public bool IsRepeated(string modId) => _discovery.RepetitionOf(modId) is not null;

    /// <summary>
    /// One row for each mod: the active ones in load order, the shared ones in use, then the others on the disk.
    /// </summary>
    public IReadOnlyList<EditableModInfo> Rows(Func<string, ModFault?> faultOf)
    {
        var rows = new List<EditableModInfo>(_active.Count + _shared.Count + _onDisk.Count);
        foreach (string modId in _loadOrder)
            rows.Add(RowOf(modId, _active[modId], faultOf));
        foreach (KeyValuePair<string, ModManifest> mod in _shared)
            rows.Add(RowOf(mod.Key, mod.Value, faultOf));
        foreach (KeyValuePair<string, DiscoveredModInfo> mod in _onDisk)
        {
            if (!_active.ContainsKey(mod.Key) && !_shared.ContainsKey(mod.Key))
                rows.Add(RowOf(mod.Key, mod.Value.Manifest, faultOf));
        }
        return rows;
    }

    /// <summary>What stands between the mod and its other state.</summary>
    public ModSwitch JudgeSwitch(string modId)
    {
        var obstacles = new List<SwitchObstacle>();
        var others = new List<string>();
        if (_shared.ContainsKey(modId))
        {
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.SharedBase));
            foreach (string user in _loadOrder)
            {
                if (_chosen.Contains(user) && Needs(_active[user], modId))
                    obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, user));
            }
        }
        else if (_chosen.Contains(modId))
        {
            JudgeTakingOut(modId, obstacles, others);
        }
        else
        {
            JudgePuttingIn(modId, obstacles, others, new HashSet<string>(StringComparer.Ordinal));
        }
        return Judged(obstacles, others);
    }

    /// <summary>Puts the mod and the others into the choice, or takes them out.</summary>
    public void Switch(string modId, IReadOnlyList<string> others)
    {
        bool takeOut = _chosen.Contains(modId);
        Set(modId);
        foreach (string other in others)
            Set(other);

        void Set(string id)
        {
            _reload.Remove(id);
            if (takeOut)
                _chosen.Remove(id);
            else
                _chosen.Add(id);
        }
    }

    /// <summary>
    /// What stands between the mod and a reload, or between a chosen reload and none; null when it is not
    /// running or is about to leave. The mods that need it hold what it gave them, so they are loaded anew too.
    /// </summary>
    public ModSwitch? JudgeReload(string modId)
    {
        if (!_active.ContainsKey(modId) || !_chosen.Contains(modId) || _atFault.Contains(modId))
            return null;

        var obstacles = new List<SwitchObstacle>();
        var others = new List<string>();
        if (_reload.Contains(modId))
        {
            foreach (string other in _loadOrder)
            {
                if (other != modId && _reload.Contains(other) && DependentsOf(other).Contains(modId))
                    others.Add(other);
            }
            return Judged(obstacles, others);
        }

        JudgeReloadAlone(modId, obstacles);
        foreach (string dependent in DependentsOf(modId))
        {
            if (!_active.ContainsKey(dependent) || _reload.Contains(dependent))
                continue;
            var ofTheOther = new List<SwitchObstacle>();
            JudgeReloadAlone(dependent, ofTheOther);
            if (ofTheOther.Count > 0)
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, dependent));
            else
                others.Add(dependent);
        }
        return Judged(obstacles, others);
    }

    /// <summary>Marks the mod and the others for a reload, or takes the mark away.</summary>
    public void Reload(string modId, IReadOnlyList<string> others)
    {
        bool mark = !_reload.Contains(modId);
        Set(modId);
        foreach (string other in others)
            Set(other);

        void Set(string id)
        {
            if (mark)
                _reload.Add(id);
            else
                _reload.Remove(id);
        }
    }

    /// <summary>What the commit does with the mod.</summary>
    public ModChange ChangeOf(string modId)
    {
        if (_shared.ContainsKey(modId))
            return ModChange.None;
        bool chosen = _chosen.Contains(modId);
        if (!_active.ContainsKey(modId))
            return chosen ? ModChange.PutIn : ModChange.None;
        if (!chosen)
            return ModChange.TakeOut;
        return _reload.Contains(modId) || _atFault.Contains(modId) ? ModChange.Reload : ModChange.None;
    }

    /// <summary>
    /// The mods that the commit unloads, the last loaded first, so that a mod leaves before what it needs.
    /// </summary>
    public IReadOnlyList<string> Leaving()
    {
        var leaving = new List<string>();
        for (int i = _loadOrder.Count - 1; i >= 0; i--)
        {
            if (ChangeOf(_loadOrder[i]) != ModChange.None)
                leaving.Add(_loadOrder[i]);
        }
        return leaving;
    }

    /// <summary>
    /// The directories that the commit loads. A mod that is chosen and cannot be found any more becomes a
    /// warning: it was active when the session began and left without the player.
    /// </summary>
    public IReadOnlyList<string> Arriving(List<ValidationWarning> warnings)
    {
        var paths = new List<string>();
        foreach (string modId in _chosen)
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

    private void ReadActive(ModIntegrationPipeline pipeline)
    {
        _loadOrder.Clear();
        _active.Clear();
        _shared.Clear();
        _atFault.Clear();
        foreach (ActiveModInfo mod in pipeline.GetActiveMods())
        {
            _loadOrder.Add(mod.ModId);
            _active.Add(mod.ModId, mod.Manifest);
        }
        foreach (ActiveModInfo mod in pipeline.GetSharedMods())
            _shared.Add(mod.ModId, mod.Manifest);
        _atFault.UnionWith(pipeline.GetModsAtFault());
    }

    private EditableModInfo RowOf(string modId, ModManifest manifest, Func<string, ModFault?> faultOf)
    {
        bool shared = _shared.ContainsKey(modId);
        return new EditableModInfo(
            modId,
            manifest,
            IsCurrentlyActive: shared || _active.ContainsKey(modId),
            IsPendingActive: shared || _chosen.Contains(modId),
            IsRoot: _rootMods.Contains(modId),
            ChangeOf(modId),
            JudgeSwitch(modId),
            JudgeReload(modId),
            faultOf(modId));
    }

    private static ModSwitch Judged(List<SwitchObstacle> obstacles, List<string> others)
        => new(obstacles, obstacles.Count > 0 ? Array.Empty<string>() : others);

    private void JudgeTakingOut(string modId, List<SwitchObstacle> obstacles, List<string> others)
    {
        if (WhyItStays(modId) is { } reason)
        {
            obstacles.Add(new SwitchObstacle(reason));
            return;
        }

        foreach (string dependent in DependentsOf(modId))
        {
            if (WhyItStays(dependent) is not null)
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeededByMod, dependent));
            else
                others.Add(dependent);
        }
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

    private void JudgePuttingIn(
        string modId, List<SwitchObstacle> obstacles, List<string> others, HashSet<string> underWay)
    {
        underWay.Add(modId);
        bool atFault = _atFault.Contains(modId);
        if (atFault && !_active[modId].HotReload)
        {
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.AtFault));
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
            return;
        }

        // One that was taken out in this session and is not at fault simply stays as it is.
        bool isLoadedAnew = atFault || !_active.ContainsKey(modId);
        if (isLoadedAnew && WhyItCannotLoad(modId) is { } reason)
        {
            if (atFault)
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.AtFault));
            obstacles.Add(new SwitchObstacle(reason));
            return;
        }

        foreach (ModDependency needed in ManifestInUse(modId)!.Dependencies)
        {
            string id = needed.ModId;
            bool isThere = _shared.ContainsKey(id) || _chosen.Contains(id) || underWay.Contains(id);
            if (!isThere)
            {
                if (needed.IsOptional)
                    continue;
                var ofTheOther = new List<SwitchObstacle>();
                if (Knows(id) || IsRepeated(id))
                    JudgePuttingIn(id, ofTheOther, others, underWay);
                if (ofTheOther.Count > 0 || !Knows(id))
                {
                    obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsMod, id));
                    continue;
                }
                others.Add(id);
            }
            if (needed.Version is { } version && ManifestInUse(id) is { } provider && !Satisfies(provider.Version, version))
                obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsOtherVersion, id, version.ToString()));
        }
    }

    private SwitchObstacleKind? WhyItCannotLoad(string modId)
    {
        if (IsRepeated(modId))
            return SwitchObstacleKind.RepeatedId;
        if (!_onDisk.ContainsKey(modId))
            return SwitchObstacleKind.NotOnDisk;
        return _spent.Contains(modId) ? SwitchObstacleKind.NeedsRestart : null;
    }

    private void JudgeReloadAlone(string modId, List<SwitchObstacle> obstacles)
    {
        if (!_active[modId].HotReload)
            obstacles.Add(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
        else if (WhyItCannotLoad(modId) is { } reason)
            obstacles.Add(new SwitchObstacle(reason));
    }

    // The manifest of the mod as it will run after the commit; null for one that is neither loaded nor on the disk.
    private ModManifest? ManifestInUse(string modId)
    {
        if (_shared.TryGetValue(modId, out ModManifest? manifest))
            return manifest;
        bool stays = _active.TryGetValue(modId, out manifest) && !_reload.Contains(modId) && !_atFault.Contains(modId);
        return stays || !_onDisk.TryGetValue(modId, out DiscoveredModInfo? found) ? manifest : found.Manifest;
    }

    /// <summary>The chosen mods that need this one, directly or through others, those that need them first.</summary>
    private List<string> DependentsOf(string modId)
    {
        var found = new List<string>();
        var asked = new HashSet<string>(StringComparer.Ordinal) { modId };
        var ask = new Queue<string>();
        ask.Enqueue(modId);
        while (ask.TryDequeue(out string? provider))
        {
            foreach (string candidate in _chosen)
            {
                if (asked.Contains(candidate) || !Needs(ManifestInUse(candidate), provider))
                    continue;
                asked.Add(candidate);
                found.Add(candidate);
                ask.Enqueue(candidate);
            }
        }
        found.Reverse();
        return found;
    }

    private static bool Needs(ModManifest? manifest, string modId)
    {
        if (manifest is null)
            return false;
        foreach (ModDependency needed in manifest.Dependencies)
        {
            if (!needed.IsOptional && string.Equals(needed.ModId, modId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // A version that cannot be read is an error of the other mod, and the pipeline names it.
    private static bool Satisfies(string version, VersionConstraint needed)
    {
        try
        {
            return needed.IsSatisfiedBy(ContractsVersion.Parse(version));
        }
        catch (FormatException)
        {
            return true;
        }
    }
}
