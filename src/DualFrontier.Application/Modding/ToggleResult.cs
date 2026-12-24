namespace DualFrontier.Application.Modding;

/// <summary>
/// Outcome of <see cref="ModMenuController.Toggle"/> and <see cref="ModMenuController.Reload"/>. Only
/// <see cref="Toggled"/> changed the choice. The row of the mod says more about a refusal
/// (<see cref="EditableModInfo.Switch"/>).
/// </summary>
public enum ToggleResult
{
    /// <summary>The mod was put into the choice or taken out of it.</summary>
    Toggled,

    /// <summary>
    /// The mod is active and its manifest says <c>hotReload: false</c>, or it was and faulted, so nothing
    /// changes it until the game is restarted (MOD_OS_ARCHITECTURE section 9.7, hot-reload-disabled mods).
    /// </summary>
    RejectedHotReloadDisabled,

    /// <summary>
    /// The mods directory holds the id more than once and none of them is active, so there is no one mod
    /// to put in. <see cref="ModMenuController.DiscoveryProblems"/> names the directories.
    /// </summary>
    RejectedRepeatedId,

    /// <summary>The mod is a root mod of the distribution and stays.</summary>
    RejectedRootMod,

    /// <summary>The mod is a loaded shared mod and stays until the game ends.</summary>
    RejectedSharedBase,

    /// <summary>The mod needs another one that is not there, not in this version, or cannot be switched on.</summary>
    RejectedNeedsMod,

    /// <summary>The mod does not go together with this engine or with the mods that are chosen.</summary>
    RejectedDoesNotFit,

    /// <summary>
    /// Another mod needs this one and cannot be taken out, or runs, names this one and cannot be loaded anew with it.
    /// </summary>
    RejectedNeededByMod,

    /// <summary>The mod is no longer on the disk, so it cannot be loaded again.</summary>
    RejectedNotOnDisk,

    /// <summary>
    /// It can be done together with other mods only. The row names them, and the same call with
    /// <c>withOthers</c> does it.
    /// </summary>
    NeedsOthers,

    /// <summary>There is no editing session.</summary>
    NoSession,

    /// <summary>The session does not take a choice now: it waits for the simulation, or a commit runs.</summary>
    Busy,

    /// <summary>The mod is neither active nor found.</summary>
    UnknownMod,
}
