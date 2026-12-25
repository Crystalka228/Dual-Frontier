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
///
/// <para>
/// A switched-on mod is left out only when it cannot start beside those that start. Which one is to blame for an error is
/// a first guess, kept simple, and what it leaves out is tried once more. Exempt are the mods of which only the player can
/// say which one goes (<see cref="StartState.Undecided"/>): all of them stay out.
/// </para>
/// </summary>
internal sealed class StartCalculation
{
    private const string InNeed = "it needs a mod that does not start";

    private readonly IStartRules _rules;
    private readonly ModDiscovery _discovery;
    private readonly IReadOnlyDictionary<string, DiscoveredModInfo> _onDisk;
    private readonly IReadOnlySet<string> _rootMods;
    private readonly Func<string, ModOffRecord?>? _offRecordOf;

    // The mods that a guess does not leave out: the root mods, and those that a start was found for.
    private IReadOnlySet<string> _staying;

    // The mods that the required dependencies bring in whatever gives a capability.
    private readonly HashSet<string> _foreseen = new(StringComparer.Ordinal);

    // The switched-on mods that cannot start beside those that start. At first these are the root mods alone.
    private readonly HashSet<string> _cannotStart = new(StringComparer.Ordinal);

    // Those of them for which the disk lacks something. It lacks it beside more mods too, but an error can be another one
    // there.
    private readonly HashSet<string> _inNeed = new(StringComparer.Ordinal);

    // What becomes of a mod beside the root mods alone, for all that were asked for, by the id and the mods whose records do
    // not count. Each row of the menu asks for all that are switched on. The disk stays the same meanwhile.
    private readonly Dictionary<string, StartState> _aloneBefore = new(StringComparer.Ordinal);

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
        _staying = rootMods;
        _offRecordOf = offRecordOf;
    }

    /// <summary>The start for what is switched on.</summary>
    /// <param name="switchedOn">What the player has switched on.</param>
    /// <param name="again">The mods whose record of an error counts no more.</param>
    public StartState WorkOut(IReadOnlyCollection<string> switchedOn, HashSet<string> again)
    {
        _cannotStart.Clear();
        _inNeed.Clear();
        foreach (string modId in switchedOn)
        {
            string key = $"{modId} {string.Join(' ', again)}";
            if (!_aloneBefore.TryGetValue(key, out StartState? alone))
                _aloneBefore[key] = alone = Guess([modId], again, _rootMods, isAllOrNothing: true);
            Remember(modId, alone);
        }

        // Each round brings in one more of the switched-on mods at least, or finds one more that cannot start beside them. The
        // last guess gives the reasons: they name what starts, and not what was in the way before.
        StartState start = Guess(switchedOn, again, _rootMods);
        for (int round = 0; round < 2 * switchedOn.Count && StartWithMore(start) is { } larger; round++)
            start = Guess(switchedOn, again, larger.Wish.Chosen);
        return start;
    }

    // A start of the switched-on mods that start and of those left out that can start beside them. A mod that only the player
    // can decide about does not come in, and not as what another one needs either. When no more can start, the same start
    // comes back if one of these mods cannot start beside it, because its rivals are free then and the next guess is another.
    // Else null.
    private StartState? StartWithMore(StartState start)
    {
        StartState larger = start;
        var starting = new SortedSet<string>(start.Wish.Chosen, StringComparer.Ordinal);
        starting.ExceptWith(start.Wish.CameAlong);
        foreach (string modId in new SortedSet<string>(start.LeftOut.Keys, StringComparer.Ordinal))
        {
            if (start.Undecided.Contains(modId) || _inNeed.Contains(modId))
                continue;
            if (IsAgainstOneOf(starting, start.LeftOut[modId]))
            {
                _cannotStart.Add(modId);
                continue;
            }
            StartState tried = TryBeside(starting, modId, start.Again);
            if (tried.LeftOut.Count > 0 || tried.Wish.Chosen.Overlaps(start.Undecided))
                continue;
            larger = tried;
            starting.Add(modId);
        }
        if (larger != start)
            return larger;

        bool isARivalGone = false;
        foreach (string modId in start.Undecided)
            isARivalGone |= TryBeside(starting, modId, start.Again).LeftOut.Count > 0;
        return isARivalGone ? start : null;
    }

    // Two mods that do not suit each other never do, whoever else is there, so it need not be tried.
    private static bool IsAgainstOneOf(SortedSet<string> starting, LeftOutMod leftOut)
    {
        foreach (SwitchObstacle obstacle in leftOut.Obstacles)
        {
            bool lastsWithBoth = obstacle.Kind is SwitchObstacleKind.NeedsOtherVersion
                or SwitchObstacleKind.NotTheVersionNeeded or SwitchObstacleKind.ReplacesTheSame;
            if (lastsWithBoth && obstacle.OtherModId is { } other && starting.Contains(other))
            {
                return true;
            }
        }
        return false;
    }

    private StartState TryBeside(SortedSet<string> starting, string modId, HashSet<string> again)
    {
        var together = new SortedSet<string>(starting, StringComparer.Ordinal) { modId };
        StartState tried = Guess(together, again, _rootMods, isAllOrNothing: true);
        Remember(modId, tried);
        return tried;
    }

    private void Remember(string modId, StartState tried)
    {
        if (tried.LeftOut.Count == 0)
            _cannotStart.Remove(modId);
        else
            _cannotStart.Add(modId);
        if (tried.LeftOut.Count > 0 && !tried.HadAnError)
            _inNeed.Add(modId);
    }

    // Each turn bars at least one more mod, so it ends. When only a start with all of them is wanted, it ends with the first
    // that is left out.
    private StartState Guess(
        IEnumerable<string> switchedOn, HashSet<string> again, IReadOnlySet<string> staying, bool isAllOrNothing = false)
    {
        _staying = staying;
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
        while ((LeaveOutThoseInNeed(wanted, _start.Wish) || BarTheRefused(wanted, _start.Wish))
            && !(isAllOrNothing && _start.LeftOut.Count > 0));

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
        IReadOnlyList<ValidationError> errors = _rules.Judge(wish);
        Blame first = FirstWithoutACircle(errors, wish);
        foreach (ValidationError error in errors)
        {
            if (ToBlameFor(error, wish) is not { } modId)
                continue;
            Blame order = OrderOf(error, modId, wish);
            if (order > first)
                continue;
            if (error.Kind == ValidationErrorKind.CyclicDependency && !_rules.IsInACircle(modId, wish))
                order = Blame.LeadsIntoACircle;
            if (order > first)
                continue;
            if (order < first)
                refused.Clear();
            first = order;
            refused.Add((modId, error));
        }

        // One mod can have several errors, and the first is enough.
        foreach ((string modId, ValidationError error) in refused)
        {
            if (_start.Barred.ContainsKey(modId))
                continue;
            string kind = IsForWantOfAnother(modId, error, wish) ? ModLeftOut.NeedsAnother : ModLeftOut.Refused;
            if (wanted.Contains(modId))
                LeaveOut(modId, kind, error.Message, _rules.ObstacleOf(error, modId, wish));
            else
                _start.Barred.Add(modId, error.Message);
            if (first == Blame.OnlyThePlayerCanSay)
                _start.Undecided.Add(modId);
        }
        _start.HadAnError |= refused.Count > 0;
        return refused.Count > 0;
    }

    // The first kind among the errors that are none of a circle. What comes behind it need not be asked whether it is in a
    // circle, and that is a walk for each.
    private Blame FirstWithoutACircle(IReadOnlyList<ValidationError> errors, ModWish wish)
    {
        Blame first = Blame.LeadsIntoACircle;
        foreach (ValidationError error in errors)
        {
            if (error.Kind == ValidationErrorKind.CyclicDependency || ToBlameFor(error, wish) is not { } modId)
                continue;
            Blame order = OrderOf(error, modId, wish);
            if (order < first)
                first = order;
        }
        return first;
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

    // The mod that goes for an error. One that stays does not go, so there it is the other one; null when both stay.
    // Of two that replace the same system one that the player has switched on stays when the other only came along, and
    // one stays when both did. One that came along only to give a capability goes when it is of the wrong version, because
    // another mod can give it too. Else the mod that asks for the version goes.
    private string? ToBlameFor(ValidationError error, ModWish wish)
    {
        string? partner = error.ConflictingModId;
        if (!CanGo(error.ModId))
            return partner is not null && CanGo(partner) ? partner : null;
        if (partner is null || partner == error.ModId || !CanGo(partner))
            return error.ModId;
        if (error.Kind == ValidationErrorKind.IncompatibleVersion
            && wish.CameAlong.Contains(partner) && !_foreseen.Contains(partner))
            return partner;
        if (error.Kind != ValidationErrorKind.BridgeReplacementConflict)
            return error.ModId;

        // Each of the two has an error of its own.
        bool cameAlong = wish.CameAlong.Contains(error.ModId);
        bool goes = cameAlong == wish.CameAlong.Contains(partner)
            ? !cameAlong || string.CompareOrdinal(error.ModId, partner) > 0
            : cameAlong;
        return goes ? error.ModId : null;

        bool CanGo(string modId) => wish.Chosen.Contains(modId) && !_staying.Contains(modId);
    }

    // One with an error of a circle is taken to be in it.
    private Blame OrderOf(ValidationError error, string modId, ModWish wish)
    {
        string? other = error.ModId == modId ? error.ConflictingModId : error.ModId;
        bool canOtherGo = other is not null && other != modId && !_staying.Contains(other);
        return error.Kind switch
        {
            ValidationErrorKind.IncompatibleVersion when error.ConflictingModId is not null => Blame.LiesInTwo,
            ValidationErrorKind.BridgeReplacementConflict when !canOtherGo => Blame.LiesInTheMod,
            ValidationErrorKind.CyclicDependency or ValidationErrorKind.BridgeReplacementConflict when !wish.CameAlong.Contains(modId)
                => _cannotStart.Contains(modId) ? Blame.LiesInTwo : Blame.OnlyThePlayerCanSay,
            _ => Blame.LiesInTheMod,
        };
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
        /// <summary>
        /// No other mod can take the error away by going, or this one only came along and closes a circle or is a rival.
        /// </summary>
        LiesInTheMod,

        /// <summary>Another mod has a part in it. That this one goes is a guess.</summary>
        LiesInTwo,

        /// <summary>
        /// It replaces the same system as another switched-on mod, or it is one of the switched-on mods in a circle, and it
        /// could start beside those that start. One that could not goes before, so the others lose a rival with it. All that
        /// are left go.
        /// </summary>
        OnlyThePlayerCanSay,

        /// <summary>It has an error for a circle that it is not in, so it is not to blame.</summary>
        LeadsIntoACircle,
    }
}
