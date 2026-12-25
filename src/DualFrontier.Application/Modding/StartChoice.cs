using System;
using System.Collections.Generic;
using DualFrontier.Application.Settings;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The mods that a scene starts with besides its root mods, made from those that the player has switched on and from the
/// manifests on the disk. The rules are those of <see cref="ModChoice"/>, so the menu without a scene shows what a start
/// does. What only the code of a mod shows, the start itself finds out.
/// </summary>
/// <param name="Groups">
/// The ids to start, by the mods that the player switched on: each with what it needs, and that comes before it. A group
/// can be started without the others, so a mod that several of them need is in each of theirs. Root mods are in none.
/// </param>
/// <param name="CameAlong">The ids that are in only because another mod needs them.</param>
/// <param name="LeftOut">The switched-on mods that the scene starts without.</param>
internal sealed record StartChoice(
    IReadOnlyList<IReadOnlyList<string>> Groups,
    IReadOnlyList<string> CameAlong,
    IReadOnlyList<ModLeftOut> LeftOut)
{
    /// <summary>
    /// How many of the mods on the disk run in the scene when nothing refuses them: the root mods, the switched-on ones
    /// and those that come along.
    /// </summary>
    public int WillStart { get; private init; }

    /// <param name="discovery">What lies on the disk.</param>
    /// <param name="rootMods">The mods the distribution names; the scene starts with them in any case.</param>
    /// <param name="switchedOn">What the player switched on. The order does not count.</param>
    /// <param name="offRecordOf">Why a mod is off after an error; null when it is not.</param>
    public static StartChoice Resolve(
        ModDiscovery discovery,
        IReadOnlyCollection<string> rootMods,
        IReadOnlyCollection<string> switchedOn,
        Func<string, ModOffRecord?> offRecordOf)
    {
        var choice = new ModChoice(
            new NothingLoaded(),
            discovery,
            new HashSet<string>(rootMods, StringComparer.Ordinal),
            spent: new HashSet<string>(),
            switchedOn,
            offRecordOf);
        return new StartChoice(choice.GroupsOfTheStart(), choice.CameAlong(), choice.LeftOut())
        {
            WillStart = choice.CountOfTheStart(),
        };
    }
}
