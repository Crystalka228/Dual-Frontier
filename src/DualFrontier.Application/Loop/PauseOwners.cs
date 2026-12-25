using System;

namespace DualFrontier.Application.Loop;

/// <summary>
/// Who holds the pause. The simulation runs only while nobody does, and each owner releases its own
/// hold alone. The bridge, the engine and the screen have the values of <c>DF_DEVBRIDGE_PAUSED_BY_</c> in
/// <c>df_devbridge.h</c>.
/// </summary>
[Flags]
internal enum PauseOwners
{
    None = 0,

    /// <summary>The development bridge.</summary>
    Bridge = 1,

    /// <summary>The engine itself: the mod menu while mods are edited.</summary>
    Engine = 2,

    /// <summary>
    /// The window that has lost the focus. It hinders nobody: a step of the bridge and an edit of the mods
    /// go on under it. The contract of the bridge does not name it, because a game with an open bridge does not
    /// follow the focus.
    /// </summary>
    Focus = 4,

    /// <summary>
    /// A screen over the scene that is no mod menu, such as the pause menu. Like the focus it hinders nobody. It is an
    /// owner of its own because the mod menu can be opened from such a screen, and takes only its own hold along when
    /// it closes.
    /// </summary>
    Screen = 8,
}
