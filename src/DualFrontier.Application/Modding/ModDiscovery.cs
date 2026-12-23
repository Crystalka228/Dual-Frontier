using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What a discoverer found. The start of the game and the mod menu both decide from it, so that a mods
/// directory with a fault in it means the same to both.
/// </summary>
/// <param name="Mods">The mods that can be named by their id. Each id occurs once.</param>
/// <param name="Problems">What is not among them, and why.</param>
public sealed record ModDiscovery(
    IReadOnlyList<DiscoveredModInfo> Mods,
    IReadOnlyList<ModDiscoveryProblem> Problems)
{
    /// <summary>
    /// Sorts out the ids that occur more than once. None of the mods under such an id is offered
    /// (MOD_OS_ARCHITECTURE section 1.5, one mod per id): discovery has no order that means anything, so
    /// taking one of them would let the file system choose.
    /// </summary>
    /// <param name="found">Every mod with a readable manifest.</param>
    /// <param name="unreadable">The directories whose manifest could not be read.</param>
    public static ModDiscovery Of(
        IReadOnlyList<DiscoveredModInfo> found, IReadOnlyList<ModDiscoveryProblem>? unreadable = null)
    {
        if (found is null) throw new ArgumentNullException(nameof(found));

        var pathsById = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (DiscoveredModInfo mod in found)
        {
            if (!pathsById.TryGetValue(mod.Manifest.Id, out List<string>? paths))
                pathsById[mod.Manifest.Id] = paths = new List<string>();
            paths.Add(mod.Path);
        }

        var mods = new List<DiscoveredModInfo>(found.Count);
        foreach (DiscoveredModInfo mod in found)
        {
            if (pathsById[mod.Manifest.Id].Count == 1)
                mods.Add(mod);
        }

        var problems = new List<ModDiscoveryProblem>();
        foreach (KeyValuePair<string, List<string>> entry in pathsById)
        {
            if (entry.Value.Count > 1)
                problems.Add(ModDiscoveryProblem.OfRepeatedId(entry.Key, entry.Value));
        }
        if (unreadable is not null)
            problems.AddRange(unreadable);

        return new ModDiscovery(mods, problems);
    }

    /// <summary>The problem of an id that occurs more than once, or null when this id does not.</summary>
    public ModDiscoveryProblem? RepetitionOf(string modId)
    {
        foreach (ModDiscoveryProblem problem in Problems)
        {
            if (string.Equals(problem.RepeatedId, modId, StringComparison.Ordinal))
                return problem;
        }
        return null;
    }
}
