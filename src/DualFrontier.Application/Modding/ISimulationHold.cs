namespace DualFrontier.Application.Modding;

/// <summary>
/// Keeps the simulation still while the mod set changes (MOD_OS_ARCHITECTURE section 9.3, no live-tick
/// reload). For the thread that owns the mod set, and no member waits.
/// </summary>
internal interface ISimulationHold
{
    /// <summary>Asks for the hold. A tick in progress still runs to its end.</summary>
    void Take();

    /// <summary>
    /// Whether the simulation stands still under the hold: no tick runs, and none begins before
    /// <see cref="Release"/>.
    /// </summary>
    bool IsStill { get; }

    /// <summary>Lets the simulation go on, as far as nobody else holds it.</summary>
    void Release();
}
