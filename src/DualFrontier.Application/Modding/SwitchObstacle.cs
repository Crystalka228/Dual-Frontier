using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>Why a mod cannot be switched.</summary>
internal enum SwitchObstacleKind
{
    /// <summary>The game consists of it: the distribution names it as a root mod.</summary>
    RootMod,

    /// <summary>It is a loaded shared mod. Its types stay until the game ends.</summary>
    SharedBase,

    /// <summary>
    /// Its manifest says <c>hotReload: false</c> and it has run in this session, so only a restart changes it
    /// (MOD_OS_ARCHITECTURE section 9.7, hot-reload-disabled mods).
    /// </summary>
    NeedsRestart,

    /// <summary>It is at fault, so the next commit takes it out whatever the player chooses.</summary>
    AtFault,

    /// <summary>It needs the other mod, which is not there or cannot be switched on.</summary>
    NeedsMod,

    /// <summary>It needs the other mod in another version than the one that is there.</summary>
    NeedsOtherVersion,

    /// <summary>The other mod needs it and cannot be taken out.</summary>
    NeededByMod,

    /// <summary>Its id occurs more than once on the disk, so there is no one mod to load.</summary>
    RepeatedId,

    /// <summary>It is active and no longer on the disk, so it cannot be loaded again.</summary>
    NotOnDisk,
}

/// <summary>One reason why a mod cannot be switched, for a screen to put into words.</summary>
/// <param name="Kind">The reason.</param>
/// <param name="OtherModId">The other mod in the reason; null when there is none.</param>
/// <param name="Version">The version that is needed; null when the reason is none of versions.</param>
internal sealed record SwitchObstacle(SwitchObstacleKind Kind, string? OtherModId = null, string? Version = null);

/// <summary>What stands between a mod and its other state.</summary>
/// <param name="Obstacles">What forbids it, the weightiest first. Empty when it is possible.</param>
/// <param name="Others">
/// The mods that have to change with it, in the order in which they are needed. Empty when it goes alone.
/// </param>
internal sealed record ModSwitch(IReadOnlyList<SwitchObstacle> Obstacles, IReadOnlyList<string> Others)
{
    /// <summary>Whether the switch can be made, alone or with <see cref="Others"/>.</summary>
    public bool IsPossible => Obstacles.Count == 0;
}
