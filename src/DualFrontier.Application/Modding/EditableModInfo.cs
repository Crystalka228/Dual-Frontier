using System;
using System.Collections.Generic;
using DualFrontier.Application.Settings;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>What the next commit does with a mod.</summary>
internal enum ModChange
{
    None,
    PutIn,
    TakeOut,

    /// <summary>It is loaded anew from the disk, in place of the version that runs.</summary>
    Reload,
}

/// <summary>
/// One mod in the editing session, as <see cref="IModMenu.GetEditableState"/> shows it: what it is
/// now, what the commit will do with it, and what can still be chosen.
/// </summary>
/// <param name="ModId">The id of the manifest.</param>
/// <param name="Manifest">
/// The manifest: of an active mod the one it was loaded with, of another one that on the disk.
/// </param>
/// <param name="IsCurrentlyActive">
/// Whether the mod is loaded: a regular one runs, a shared one lends its types.
/// </param>
/// <param name="IsPendingActive">
/// Whether the mod will be active after a commit that succeeds. Where no scene runs, whether it is chosen for the next
/// start; it starts then when <see cref="LoadObstacles"/> is empty.
/// </param>
/// <param name="IsRoot">Whether the distribution names it as a root mod.</param>
/// <param name="Change">
/// What the commit will do; where no scene runs, in what the choice differs from the one that is kept.
/// </param>
/// <param name="Switch">What stands between the mod and its other state.</param>
/// <param name="Reload">
/// The same for a reload; null for a mod that is not running or is about to leave.
/// </param>
/// <param name="Fault">
/// The fault of the mod, or that with which it was unloaded in this run of the game; null when it has none.
/// </param>
internal sealed record EditableModInfo(
    string ModId,
    ModManifest Manifest,
    bool IsCurrentlyActive,
    bool IsPendingActive,
    bool IsRoot,
    ModChange Change,
    ModSwitch Switch,
    ModSwitch? Reload,
    ModFault? Fault)
{
    /// <summary>
    /// Whether <see cref="IModMenu.Toggle"/> would accept the mod, alone or with the others that
    /// <see cref="Switch"/> names.
    /// </summary>
    public bool CanToggle => Switch.IsPossible;

    /// <summary>
    /// Whether the files of a loaded mod hold other bytes now than those it was loaded from
    /// (<see cref="DiskVersions"/>). It can turn true while a session is open.
    /// </summary>
    public bool NewVersionOnDisk { get; init; }

    /// <summary>
    /// What stands in the way of the load that is chosen: the commit is to put the mod in or to load it anew, and what
    /// lies on the disk now forbids it. Empty as a rule, because nothing is offered that cannot be; the disk can change
    /// behind the choice. Where no scene runs, it is why the next start goes without a mod that is chosen.
    /// </summary>
    public IReadOnlyList<SwitchObstacle> LoadObstacles { get; init; } = Array.Empty<SwitchObstacle>();

    /// <summary>
    /// Why the next start goes without the mod although nothing on the disk is against it: it was refused or broke, and
    /// the player has not switched it on again. Null for another one, and always over a scene that runs.
    /// </summary>
    public ModOffRecord? OffAfterError { get; init; }
}
