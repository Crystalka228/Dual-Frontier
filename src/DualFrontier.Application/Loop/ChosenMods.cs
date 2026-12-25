using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Loop;

/// <summary>
/// The mods that the player has switched on, over all tries of one start. It remembers what was found against one
/// of them, and asks <see cref="StartChoice"/> anew each time: so a mod that needs a refused one is left out by the
/// same rules by which the menu would leave it out.
///
/// <para>
/// The mods come in one batch behind the root mods, so a root mod that names one of them as an optional dependency
/// starts without it.
/// </para>
/// </summary>
internal sealed class ChosenMods
{
    private const string RefusedRecord = "refused";

    private readonly HashSet<string> _rootMods;
    private readonly IReadOnlyList<string> _switchedOn;
    private readonly Func<string, ModOffRecord?>? _offRecordOf;

    // What this start has refused, by id. It only grows.
    private readonly Dictionary<string, ModLeftOut> _refused = new(StringComparer.Ordinal);

    // Of what was tried and given up: what may have stayed.
    private readonly List<ValidationWarning> _leftBehind = new();
    private readonly List<ValidationWarning> _warnings = new();

    // Set for good by an error that names no mod. Then each switched-on mod comes in a batch of its own, with what
    // it needs, so that such an error costs one of them and not all.
    private bool _oneByOne;
    private StartChoice? _choice;
    private string? _sceneAtFault;

    public ChosenMods(
        IReadOnlyList<string> rootMods, IReadOnlyList<string> switchedOn, Func<string, ModOffRecord?>? offRecordOf)
    {
        _rootMods = new HashSet<string>(rootMods, StringComparer.Ordinal);
        _switchedOn = switchedOn;
        _offRecordOf = offRecordOf;
    }

    public bool AreNone => _switchedOn.Count == 0;

    /// <summary>
    /// Loads the mods into a session that has the root mods and nothing else. False when the session cannot be
    /// used and another one has to be made; then this one knows more than before.
    /// </summary>
    public bool TryLoad(ModIntegrationPipeline pipeline, ModDiscovery discovery)
    {
        if (AreNone) return true;

        _warnings.Clear();
        string? before = null;
        while (true)
        {
            _choice = StartChoice.Resolve(discovery, _rootMods, _switchedOn, OffRecordOf);
            HashSet<string> running = RunningBesideTheRootMods(pipeline);
            if (!running.IsSubsetOf(IdsOf(_choice.Groups)))
                return false;
            if (NextBatch(_choice.Groups, running) is not { } batch)
                return true;
            if (HasAFault(pipeline, discovery, before))
                return false;
            if (_sceneAtFault is not null)
                return true;

            PipelineResult result = pipeline.Apply(PathsOf(batch, discovery));
            if (RefuseThoseOfAnotherId(batch, result, discovery))
            {
                KeepWhatMayHaveStayed(result.Warnings);
                return false;
            }
            if (result.Success)
            {
                _warnings.AddRange(result.Warnings);
                before = batch[^1];
                continue;
            }

            KeepWhatMayHaveStayed(result.Warnings);
            RefuseThoseAtFault(result, batch, discovery, isOneGroup: _oneByOne || _choice.Groups.Count == 1);

            // Nothing of a player is in the world yet, so a new one is the clean way to be rid of what was written.
            // No mod was at fault before the batch, so one that is now broke on it, and would stay broken in this
            // session.
            if (result.WorldMayHaveChanged || pipeline.GetModsAtFault().Count > 0)
                return false;
        }
    }

    /// <summary>What the start has to tell, once <see cref="TryLoad"/> has succeeded.</summary>
    public StartReport Report(IReadOnlyList<ValidationWarning> ofTheRootMods, ModDiscovery discovery)
    {
        var warnings = new List<ValidationWarning>(ofTheRootMods);
        warnings.AddRange(_warnings);
        warnings.AddRange(_leftBehind);
        if (_choice is null)
            return new StartReport(warnings, discovery.Problems);

        var leftOut = new SortedDictionary<string, ModLeftOut>(StringComparer.Ordinal);
        foreach (ModLeftOut mod in _choice.LeftOut)
            leftOut[mod.ModId] = mod;
        foreach (ModLeftOut mod in _refused.Values)
            leftOut[mod.ModId] = mod;
        if (_sceneAtFault is null)
        {
            return new StartReport(warnings, discovery.Problems)
            {
                LeftOut = new List<ModLeftOut>(leftOut.Values),
                CameAlong = _choice.CameAlong,
            };
        }

        foreach (IReadOnlyList<string> group in _choice.Groups)
            leftOut[group[^1]] = new ModLeftOut(
                group[^1], ModLeftOut.NeedsAnother, _sceneAtFault, Find(group[^1], discovery).Manifest.Version);
        return new StartReport(warnings, discovery.Problems) { LeftOut = new List<ModLeftOut>(leftOut.Values) };
    }

    /// <summary>
    /// Keeps for the report what a refused batch or a session that was given up may have left in the process, each
    /// warning once.
    /// </summary>
    public void KeepWhatMayHaveStayed(IReadOnlyList<ValidationWarning> warnings)
    {
        foreach (ValidationWarning warning in warnings)
        {
            if (warning.Kind is ValidationWarningKind.UnloadIncomplete or ValidationWarningKind.MemoryNotReleased
                && !_leftBehind.Contains(warning))
            {
                _leftBehind.Add(warning);
            }
        }
    }

    private ModOffRecord? OffRecordOf(string modId)
        => _refused.TryGetValue(modId, out ModLeftOut? mod)
            ? new ModOffRecord(RefusedRecord, mod.Reason, mod.Version, Tick: 0, At: "")
            : _offRecordOf?.Invoke(modId);

    private HashSet<string> RunningBesideTheRootMods(ModIntegrationPipeline pipeline)
    {
        var running = new HashSet<string>(StringComparer.Ordinal);
        foreach (ActiveModInfo mod in pipeline.GetActiveMods())
            running.Add(mod.ModId);
        foreach (ActiveModInfo mod in pipeline.GetSharedMods())
            running.Add(mod.ModId);
        running.ExceptWith(_rootMods);
        return running;
    }

    // The groups overlap where two mods need a third one, and what runs is not loaded again. The last id of a batch
    // is a switched-on mod.
    private List<string>? NextBatch(IReadOnlyList<IReadOnlyList<string>> groups, HashSet<string> running)
    {
        var batch = new List<string>();
        var isIn = new HashSet<string>(running, StringComparer.Ordinal);
        foreach (IReadOnlyList<string> group in groups)
        {
            foreach (string modId in group)
            {
                if (isIn.Add(modId))
                    batch.Add(modId);
            }
            if (_oneByOne && batch.Count > 0)
                break;
        }
        return batch.Count == 0 ? null : batch;
    }

    /// <summary>
    /// Whether a mod is at fault already, before any tick. An apply would unload it, and nobody would hear of it. A
    /// chosen one is refused for that. For a root mod, the one that came in before it broke is refused; if none
    /// did, no chosen mod can be loaded, and the scene is what it would be without them.
    /// </summary>
    private bool HasAFault(ModIntegrationPipeline pipeline, ModDiscovery discovery, string? before)
    {
        bool isChosen = false;
        string? ofTheScene = null;
        foreach (string modId in pipeline.GetModsAtFault())
        {
            string text = pipeline.GetLastFault(modId)?.FirstMessage ?? "it is at fault";
            if (_rootMods.Contains(modId))
            {
                ofTheScene = $"'{modId}', a part of the scene, is at fault: {text}";
                continue;
            }
            Refuse(modId, text, discovery);
            isChosen = true;
        }
        if (isChosen || ofTheScene is null)
            return isChosen;
        if (before is null)
        {
            _sceneAtFault = ofTheScene;
            return false;
        }
        Refuse(before, $"since it was loaded, {ofTheScene}", discovery);
        return true;
    }

    /// <summary>
    /// Refuses each mod of a batch in whose folder the pipeline, which reads it anew, has found another mod. True when
    /// there is one. Then the errors of the batch count against nobody, because others may only lack that mod or share
    /// the id that came to lie there; and what came in instead is nobody's choice, so the session cannot be used.
    /// </summary>
    private bool RefuseThoseOfAnotherId(List<string> batch, PipelineResult result, ModDiscovery discovery)
    {
        bool isAny = false;
        foreach (string modId in batch)
        {
            string path = Find(modId, discovery).Path;
            if (!result.IdsByPath.TryGetValue(path, out string? found)
                || string.Equals(found, modId, StringComparison.Ordinal))
            {
                continue;
            }
            Refuse(modId, $"while the scene started, another mod came to lie in '{path}'", discovery);
            isAny = true;
        }
        return isAny;
    }

    private void RefuseThoseAtFault(
        PipelineResult result, List<string> batch, ModDiscovery discovery, bool isOneGroup)
    {
        var reasons = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var all = new List<string>();
        bool isAnyAtFaultAlone = HasMoreThanConflicts(result, batch, discovery);
        foreach (ValidationError error in result.Errors)
        {
            all.Add(error.Message);
            if (NamedBy(error, batch, discovery) is not { } modId || IsTheFaultOfTheOther(error, modId))
                continue;
            if (!reasons.TryGetValue(modId, out List<string>? ofTheMod))
                reasons[modId] = ofTheMod = new List<string>();
            ofTheMod.Add(error.Message);
        }

        // What a mod lacks may follow from the refusal of one that it needs, and that keeps it out in any case.
        // Mods that need each other would hide each other so.
        int refusedBefore = _refused.Count;
        foreach (KeyValuePair<string, List<string>> mod in reasons)
        {
            if (!NeedsOneOf(reasons.Keys, mod.Key, discovery))
                Refuse(mod.Key, string.Join("; ", mod.Value), discovery);
        }
        if (_refused.Count > refusedBefore)
            return;
        foreach (KeyValuePair<string, List<string>> mod in reasons)
            Refuse(mod.Key, string.Join("; ", mod.Value), discovery);
        if (reasons.Count > 0)
            return;

        if (isOneGroup)
            Refuse(batch[^1], string.Join("; ", all), discovery);
        else
            _oneByOne = true;

        // A conflict names both sides alike, and it is no reason against a mod whose rival does not come in. A fault of
        // another kind can keep the rival out, its own or one of a mod that it needs. So while the batch has such a
        // fault, no conflict inside it counts; one that is left shows again in the next round. Nor does it count
        // against a mod that the rival builds on: the rival knew of it, and not the other way round. An active rival
        // stays, so there it counts.
        bool IsTheFaultOfTheOther(ValidationError error, string modId)
        {
            if (!IsConflict(error) || error.ConflictingModId is not { } rival || !batch.Contains(rival))
                return false;
            return isAnyAtFaultAlone || NeedsOneOf([modId], rival, discovery);
        }
    }

    private static bool IsConflict(ValidationError error)
        => error.Kind is ValidationErrorKind.WriteWriteConflict or ValidationErrorKind.BridgeReplacementConflict;

    // Only a mod of the batch, because one of them has to be refused for it.
    private static bool HasMoreThanConflicts(PipelineResult result, List<string> batch, ModDiscovery discovery)
    {
        foreach (ValidationError error in result.Errors)
        {
            if (!IsConflict(error) && NamedBy(error, batch, discovery) is not null)
                return true;
        }
        return false;
    }

    // A mod that could not be read or loaded is named by its path.
    private static string? NamedBy(ValidationError error, List<string> batch, ModDiscovery discovery)
    {
        foreach (string modId in batch)
        {
            if (string.Equals(error.ModId, modId, StringComparison.Ordinal)
                || string.Equals(error.ModId, Find(modId, discovery).Path, StringComparison.Ordinal))
            {
                return modId;
            }
        }
        return null;
    }

    // Directly or through others. An optional one counts: types can be built on it, and then its fault shows as theirs.
    private static bool NeedsOneOf(IReadOnlyCollection<string> others, string modId, ModDiscovery discovery)
    {
        // A mod that is seen is not asked again, so the walk ends whatever the manifests say.
        var seen = new HashSet<string>(StringComparer.Ordinal) { modId };
        var ask = new Queue<string>();
        ask.Enqueue(modId);
        while (ask.TryDequeue(out string? next))
        {
            foreach (ModDependency needed in Find(next, discovery).Manifest.Dependencies)
            {
                if (!seen.Add(needed.ModId))
                    continue;
                foreach (string other in others)
                {
                    if (string.Equals(other, needed.ModId, StringComparison.Ordinal))
                        return true;
                }
                if (TryFind(needed.ModId, discovery) is not null)
                    ask.Enqueue(needed.ModId);
            }
        }
        return false;
    }

    private void Refuse(string modId, string reason, ModDiscovery discovery)
        => _refused[modId] = new ModLeftOut(
            modId, ModLeftOut.Refused, reason, Find(modId, discovery).Manifest.Version);

    private static HashSet<string> IdsOf(IReadOnlyList<IReadOnlyList<string>> groups)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (IReadOnlyList<string> group in groups)
            ids.UnionWith(group);
        return ids;
    }

    private static List<string> PathsOf(List<string> modIds, ModDiscovery discovery)
    {
        var paths = new List<string>(modIds.Count);
        foreach (string modId in modIds)
            paths.Add(Find(modId, discovery).Path);
        return paths;
    }

    private static DiscoveredModInfo Find(string modId, ModDiscovery discovery)
        => TryFind(modId, discovery)
            ?? throw new InvalidOperationException($"The start wants the mod '{modId}', which was not found.");

    private static DiscoveredModInfo? TryFind(string modId, ModDiscovery discovery)
    {
        foreach (DiscoveredModInfo mod in discovery.Mods)
        {
            if (string.Equals(mod.Manifest.Id, modId, StringComparison.Ordinal))
                return mod;
        }
        return null;
    }
}
