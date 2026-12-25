using System;
using System.Collections.Generic;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Works out one start: which mods come in for those that are switched on, and which of these the start has to go
/// without. The answer depends on what is switched on and on the disk alone, and not on the order in which the player has
/// made his choice. What a mod needs and what stands in its way say the rules of the choice (<see cref="IStartRules"/>);
/// here it is decided which mod goes.
/// </summary>
internal sealed class StartCalculation
{
    private readonly IStartRules _rules;
    private readonly ModDiscovery _discovery;
    private readonly IReadOnlyDictionary<string, DiscoveredModInfo> _onDisk;
    private readonly IReadOnlySet<string> _rootMods;
    private readonly Func<string, ModOffRecord?>? _offRecordOf;

    // The mods that the required dependencies bring in whatever gives a capability.
    private readonly HashSet<string> _foreseen = new(StringComparer.Ordinal);

    private StartState _start = new();

    /// <param name="rules">The choice that the start is worked out for.</param>
    /// <param name="discovery">What lies on the disk.</param>
    /// <param name="onDisk">The mods of it that can be loaded, by their ids.</param>
    /// <param name="rootMods">The mods the distribution names; a start never goes without them.</param>
    /// <param name="offRecordOf">Why a mod is off after an error; null when it is not.</param>
    public StartCalculation(
        IStartRules rules,
        ModDiscovery discovery,
        IReadOnlyDictionary<string, DiscoveredModInfo> onDisk,
        IReadOnlySet<string> rootMods,
        Func<string, ModOffRecord?>? offRecordOf)
    {
        _rules = rules;
        _discovery = discovery;
        _onDisk = onDisk;
        _rootMods = rootMods;
        _offRecordOf = offRecordOf;
    }

    /// <summary>The start for what is switched on. Each turn bars at least one more mod, so it ends.</summary>
    /// <param name="switchedOn">What the player has switched on.</param>
    /// <param name="again">The mods whose record of an error counts no more.</param>
    public StartState WorkOut(IEnumerable<string> switchedOn, HashSet<string> again)
    {
        _start = new StartState { Again = again };
        var wanted = new SortedSet<string>(switchedOn, StringComparer.Ordinal);
        wanted.ExceptWith(_rootMods);

        BarThoseThatAreOff();
        foreach (string modId in wanted)
        {
            if (!_onDisk.ContainsKey(modId))
                LeaveOut(modId, ModLeftOut.NotOnDisk, WhyItIsNotOnDisk(modId), new SwitchObstacle(
                    IsRepeated(modId) ? SwitchObstacleKind.RepeatedId : SwitchObstacleKind.NotOnDisk));
            else if (OffRecordOf(modId) is { } record)
                _start.LeftOut.Add(modId, new LeftOutMod(
                    new ModLeftOut(modId, ModLeftOut.Off, record.Reason, record.Version), Array.Empty<SwitchObstacle>()));
        }

        do
        {
            wanted.ExceptWith(_start.LeftOut.Keys);
            _start.Wish = new ModWish(_start.Barred, _foreseen);
            _start.Wish.Chosen.UnionWith(_rootMods);
            _start.Wish.Chosen.UnionWith(wanted);
            Foresee(wanted);
        }
        while (LeaveOutThoseInNeed(wanted, _start.Wish) || BarTheRefused(wanted, _start.Wish));

        // The choice that comes out of it is asked for further switches, and then nothing is foreseen any more.
        _foreseen.Clear();
        return _start;
    }

    private void BarThoseThatAreOff()
    {
        foreach (string modId in _onDisk.Keys)
        {
            if (OffRecordOf(modId) is { } record)
                _start.Barred.Add(modId, $"it is off after an error: {record.Reason}");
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
    private bool LeaveOutThoseInNeed(IEnumerable<string> wanted, ModWish wish)
    {
        bool any = false;
        foreach (string modId in wanted)
        {
            IReadOnlyList<SwitchObstacle> obstacles = _rules.BringWhatItNeeds(modId, wish);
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
    private bool BarTheRefused(SortedSet<string> wanted, ModWish wish)
    {
        var refused = new List<(string ModId, ValidationError Error)>();
        int first = int.MaxValue;
        foreach (ValidationError error in _rules.Judge(wish))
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
                LeaveOut(modId, kind, error.Message, _rules.ObstacleOf(error, modId, wish));
            else
                _start.Barred.Add(modId, error.Message);
        }
        return _start.Barred.Count > barredBefore;
    }

    // The mod that goes for an error. A root mod does not go, so there it is the other one; null when both are root mods.
    // Of two that replace the same system one that the player has switched on stays when the other only came along, and
    // one stays when both did. One that came along to give a capability goes when it is of the wrong version, because
    // another mod can give it too.
    private string? ToBlameFor(ValidationError error, ModWish wish)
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
            foreach (ModDependency needed in _onDisk[modId].Manifest.Dependencies)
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
    private int OrderOf(ValidationError error, string modId, ModWish wish) => error.Kind switch
    {
        ValidationErrorKind.CyclicDependency when !_rules.IsInACircle(modId, wish) => 4,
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

    private bool IsRepeated(string modId) => _discovery.RepetitionOf(modId) is not null;

    private string WhyItIsNotOnDisk(string modId)
        => _discovery.RepetitionOf(modId)?.Message ?? $"The mod '{modId}' is not on the disk.";

    private string WhyItIsInNeed(string modId, string needed)
    {
        string reason = _start.Barred.GetValueOrDefault(needed)
            ?? (_onDisk.ContainsKey(needed) ? "it needs a mod that does not start" : WhyItIsNotOnDisk(needed));
        return $"Mod '{modId}' needs '{needed}', which does not start: {reason}";
    }
}
