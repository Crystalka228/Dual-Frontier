using System;

namespace DualFrontier.Application.Loop;

/// <summary>
/// Who holds the pause. The simulation runs only while nobody does, and each owner releases its own
/// hold alone. The values are those of <c>DF_DEVBRIDGE_PAUSED_BY_</c> in <c>df_devbridge.h</c>.
/// </summary>
[Flags]
internal enum PauseOwners
{
    None = 0,

    /// <summary>The development bridge.</summary>
    Bridge = 1,

    /// <summary>The engine itself: the mod menu while mods are edited.</summary>
    Engine = 2,
}
