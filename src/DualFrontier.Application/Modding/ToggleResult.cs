namespace DualFrontier.Application.Modding;

/// <summary>
/// Outcome of <see cref="ModMenuController.Toggle"/>. Only <see cref="Toggled"/> changed the choice.
/// </summary>
public enum ToggleResult
{
    /// <summary>The mod was put into the choice or taken out of it.</summary>
    Toggled,

    /// <summary>
    /// The mod is active and its manifest says <c>hotReload: false</c>, so it stays until the game is
    /// restarted (MOD_OS_ARCHITECTURE section 9.7, hot-reload-disabled mods).
    /// </summary>
    RejectedHotReloadDisabled,

    /// <summary>
    /// The mods directory holds the id more than once and none of them is active, so there is no one mod
    /// to put in. <see cref="ModMenuController.DiscoveryProblems"/> names the directories.
    /// </summary>
    RejectedRepeatedId,

    /// <summary>There is no editing session.</summary>
    NoSession,

    /// <summary>The mod is neither active nor found.</summary>
    UnknownMod,
}
