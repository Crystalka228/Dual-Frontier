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
    private const string InNeed = "it needs a mod that does not start";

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

    // Brings in what the switched-on mods need. True when one of them needs a mod that cannot be had. Of the mods that
    // could not come along one is barred at a time: another mod can give a capability in its place, and a switched-on mod
    // goes only when nobody is left who could.
    private bool LeaveOutThoseInNeed(IEnumerable<string> wanted, ModWish wish)
    {
        bool any = false;
        foreach (string modId in wanted)
        {
            IReadOnlyList<SwitchObstacle> obstacles = _rules.BringWhatItNeeds(modId, wish, out string? lost);
            if (obstacles.Count == 0)
                continue;
            any = true;
            if (lost is not null)
                _start.Barred.Add(lost, InNeed);
            else
                LeaveOut(modId, ModLeftOut.NeedsAnother, WhyItIsInNeed(modId, obstacles[0].OtherModId!), [.. obstacles]);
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
        Blame first = Blame.LeadsIntoACircle;
        foreach (ValidationError error in _rules.Judge(wish))
        {
            if (ToBlameFor(error, wish) is not { } modId)
                continue;
            Blame order = OrderOf(error, modId, wish);
            if (order < first)
            {
                first = order;
                refused.Clear();
            }
            if (order == first)
                refused.Add((modId, error));
        }
        refused = ThoseThatHangOnNoOther(refused);

        // One mod can have several errors, and the first is enough.
        int barredBefore = _start.Barred.Count;
        foreach ((string modId, ValidationError error) in refused)
        {
            if (_start.Barred.ContainsKey(modId))
                continue;
            string kind = IsForWantOfAnother(modId, error, wish) ? ModLeftOut.NeedsAnother : ModLeftOut.Refused;
            if (wanted.Contains(modId))
                LeaveOut(modId, kind, error.Message, _rules.ObstacleOf(error, modId, wish));
            else
                _start.Barred.Add(modId, error.Message);
        }
        return _start.Barred.Count > barredBefore;
    }

    // Those first where the other mod of the error is not to blame for one itself: when that one is gone, nothing may be
    // left to say against this one. All of them when each hangs on another.
    private static List<(string ModId, ValidationError Error)> ThoseThatHangOnNoOther(
        List<(string ModId, ValidationError Error)> refused)
    {
        var blamed = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string modId, ValidationError _) in refused)
            blamed.Add(modId);

        var first = new List<(string ModId, ValidationError Error)>();
        foreach ((string modId, ValidationError error) in refused)
        {
            string? other = error.ModId == modId ? error.ConflictingModId : error.ModId;
            if (other is null || other == modId || !blamed.Contains(other))
                first.Add((modId, error));
        }
        return first.Count > 0 ? first : refused;
    }

    // Whether another mod can take the error away. What a mod would give that is named and is not in the start is not known,
    // so a capability can be missing for want of it.
    private bool IsForWantOfAnother(string modId, ValidationError error, ModWish wish)
    {
        if (error.Kind == ValidationErrorKind.MissingDependency)
            return true;
        if (error.Kind != ValidationErrorKind.MissingCapability)
            return false;
        foreach (ModDependency named in _onDisk[modId].Manifest.Dependencies)
        {
            if (!wish.Chosen.Contains(named.ModId))
                return true;
        }
        return false;
    }

    // The mod that goes for an error. A root mod does not go, so there it is the other one; null when both are root mods.
    // Of two that replace the same system one that the player has switched on stays when the other only came along, and
    // one stays when both did. One that came along only to give a capability goes when it is of the wrong version, because
    // another mod can give it too. Else the mod that asks for the version goes, also when the other one needs it in turn
    // and goes with it, although it could start alone: which of the two he wants only the player can say.
    private string? ToBlameFor(ValidationError error, ModWish wish)
    {
        string? partner = error.ConflictingModId;
        if (!CanGo(error.ModId))
            return partner is not null && CanGo(partner) ? partner : null;
        if (partner is null || partner == error.ModId || !CanGo(partner))
            return error.ModId;
        if (error.Kind == ValidationErrorKind.IncompatibleVersion
            && wish.CameAlong.Contains(partner) && !_foreseen.Contains(partner) && IsOptionalFor(error.ModId, partner))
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

    private Blame OrderOf(ValidationError error, string modId, ModWish wish) => error.Kind switch
    {
        _ when IsAgainstItAlone(error.Kind, modId) => Blame.LiesInTheMod,
        ValidationErrorKind.CyclicDependency => OrderOfACircle(modId, wish),
        ValidationErrorKind.BridgeReplacementConflict => Blame.OnlyThePlayerCanSay,
        ValidationErrorKind.IncompatibleVersion => Blame.WrongVersion,
        _ => Blame.LiesInTheMod,
    };

    // Whether the root mods are enough for such an error. They never go, so it stays whichever other mod goes.
    private bool IsAgainstItAlone(ValidationErrorKind kind, string modId)
    {
        var alone = new ModWish();
        alone.Chosen.UnionWith(_rootMods);
        alone.Chosen.Add(modId);
        foreach (ValidationError error in _rules.Judge(alone))
        {
            if (error.Kind == kind && (error.ModId == modId || error.ConflictingModId == modId))
                return true;
        }
        return false;
    }

    private Blame OrderOfACircle(string modId, ModWish wish)
    {
        if (!_rules.IsInACircle(modId, wish))
            return Blame.LeadsIntoACircle;
        if (!wish.CameAlong.Contains(modId))
            return Blame.OnlyThePlayerCanSay;
        return _rules.IsNeededFromOutside(modId, wish) ? Blame.ClosesACircleAndIsNeeded : Blame.ClosesACircle;
    }

    private void LeaveOut(string modId, string kind, string reason, params SwitchObstacle[] obstacles)
    {
        string version = _onDisk.TryGetValue(modId, out DiscoveredModInfo? mod) ? mod.Manifest.Version : "";
        _start.LeftOut.Add(modId, new LeftOutMod(new ModLeftOut(modId, kind, reason, version), obstacles));
        _start.Barred.TryAdd(modId, kind == ModLeftOut.NeedsAnother ? InNeed : reason);
    }

    private bool IsRepeated(string modId) => _discovery.RepetitionOf(modId) is not null;

    private string WhyItIsNotOnDisk(string modId)
        => _discovery.RepetitionOf(modId)?.Message ?? $"The mod '{modId}' is not on the disk.";

    private string WhyItIsInNeed(string modId, string needed)
    {
        string reason = _start.Barred.GetValueOrDefault(needed)
            ?? (_onDisk.ContainsKey(needed) ? InNeed : WhyItIsNotOnDisk(needed));
        return $"Mod '{modId}' needs '{needed}', which does not start: {reason}";
    }

    /// <summary>
    /// The order in which errors count. Those of the first kind that is found bar their mods, and then the start is
    /// worked out anew, because the others may be gone with them.
    /// </summary>
    private enum Blame
    {
        /// <summary>No other mod has a part in it but a root mod, and that never goes.</summary>
        LiesInTheMod,

        /// <summary>It only came along, and nobody outside the circle needs it, so a circle is opened there.</summary>
        ClosesACircle,

        /// <summary>One of two mods has not the version that the other asks for.</summary>
        WrongVersion,

        /// <summary>
        /// It replaces the same system as another one, or it is a switched-on mod in a circle. All of them go, also one that
        /// could start without the others.
        /// </summary>
        OnlyThePlayerCanSay,

        /// <summary>It closes a circle too, but a mod outside needs it, so the others in the circle go before.</summary>
        ClosesACircleAndIsNeeded,

        /// <summary>It has an error for a circle that it is not in, so it is not to blame.</summary>
        LeadsIntoACircle,
    }
}
