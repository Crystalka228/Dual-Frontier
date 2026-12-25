using System.Collections.Generic;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What is loaded, as a choice of mods needs to know it. The pipeline of a scene answers for the mods that run; where
/// no scene runs nothing is loaded, and the manifests on the disk are judged all the same.
/// </summary>
internal interface ILoadedMods
{
    /// <summary>The active regular mods in load order.</summary>
    IReadOnlyList<ActiveModInfo> GetActiveMods();

    /// <summary>The shared mods in use.</summary>
    IReadOnlyList<ActiveModInfo> GetSharedMods();

    /// <summary>The active mods at fault, which leave with the next change.</summary>
    IReadOnlyList<string> GetModsAtFault();

    /// <summary>The fault of a mod; null when it has none.</summary>
    ModFault? GetLastFault(string modId);

    /// <summary>
    /// The manifest that a mod on the disk would run with; null when its id belongs to one that is loaded from another
    /// place and does not leave.
    /// </summary>
    ModManifest? ManifestAtLoad(DiscoveredModInfo mod);

    /// <summary>What the manifests alone hold against a change: the mods that come in, beside those that stay.</summary>
    IReadOnlyList<ValidationError> JudgeManifests(
        IReadOnlyDictionary<string, ModManifest> arriving, IReadOnlyDictionary<string, ModManifest> staying);

    /// <summary>The mods that leave, each before what it depends on.</summary>
    IReadOnlyList<string> InOrderOfLeaving(IReadOnlyCollection<string> modIds);
}
