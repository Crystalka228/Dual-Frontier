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
    /// Only a restart changes it: its manifest says <c>hotReload: false</c> and it has run in this session
    /// (MOD_OS_ARCHITECTURE section 9.7, hot-reload-disabled mods), or a shared mod from another folder is loaded
    /// under its id.
    /// </summary>
    NeedsRestart,

    /// <summary>It is at fault, so the next commit takes it out whatever the player chooses.</summary>
    AtFault,

    /// <summary>It needs the other mod, which is not there or cannot be switched on.</summary>
    NeedsMod,

    /// <summary>It needs the other mod in another version than the one that is there.</summary>
    NeedsOtherVersion,

    /// <summary>
    /// The other mod needs it and cannot be taken out, or runs, names it and cannot be loaded anew with it.
    /// </summary>
    NeededByMod,

    /// <summary>Its id occurs more than once on the disk, so there is no one mod to load.</summary>
    RepeatedId,

    /// <summary>It is active and no longer on the disk, so it cannot be loaded again.</summary>
    NotOnDisk,

    /// <summary>It is made for another version of the engine.</summary>
    NeedsOtherEngine,

    /// <summary>The other mod works together with this one only in another version of this one.</summary>
    NotTheVersionNeeded,

    /// <summary>It and the other mod depend on each other, directly or through more mods, so none can be first.</summary>
    InACircle,

    /// <summary>It replaces a system of the game that the other mod replaces too.</summary>
    ReplacesTheSame,

    /// <summary>It asks for a capability that neither the engine nor a mod it depends on provides.</summary>
    NeedsCapability,

    /// <summary>It is a shared mod, and its manifest asks for code of its own to be run.</summary>
    LibraryWithCode,
}

/// <summary>One reason why a mod cannot be switched, for a screen to put into words.</summary>
/// <param name="Kind">The reason.</param>
/// <param name="OtherModId">The other mod in the reason; null when there is none.</param>
/// <param name="Version">
/// The version that is needed, of the engine or of a mod; null when the reason is none of versions, or when the
/// manifest states one that cannot be read.
/// </param>
internal sealed record SwitchObstacle(SwitchObstacleKind Kind, string? OtherModId = null, string? Version = null);

/// <summary>What stands between a mod and its other state.</summary>
/// <param name="Obstacles">What forbids it, the weightiest first. Empty when it is possible.</param>
/// <param name="Others">
/// The mods that have to change with it, in the order in which they are needed. Empty when it goes alone. A mod
/// that only came in with it leaves with it and is not named here: that is no choice of its own.
/// </param>
internal sealed record ModSwitch(IReadOnlyList<SwitchObstacle> Obstacles, IReadOnlyList<string> Others)
{
    /// <summary>Whether the switch can be made, alone or with <see cref="Others"/>.</summary>
    public bool IsPossible => Obstacles.Count == 0;
}
