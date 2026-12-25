using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What is known about the faults of one load of a mod until it leaves, or about the first one of its code after
/// that. Text and numbers only.
/// </summary>
/// <param name="First">The first fault: the ones after it often follow from it.</param>
/// <param name="FirstTick">The tick of the first fault.</param>
/// <param name="LastTick">
/// The tick of the last one. The systems of a mod at fault are skipped and its event handlers are not, so the
/// count can go on rising.
/// </param>
/// <param name="Count">All faults, the first one included.</param>
/// <param name="IsCounted">
/// Whether another fault would still be counted here: true while the load is there, false once it has left, and false
/// from the start for a fault that comes after that.
/// </param>
internal sealed record ModFault(
    ModFaultReport First, long FirstTick, long LastTick, long Count, bool IsCounted = true)
{
    /// <summary>
    /// Which load of the mod is at fault: while a mod is exchanged, two loads of it share the id. 0 when the report
    /// did not say.
    /// </summary>
    public int ModLoad { get; init; }

    /// <summary>The first fault on one line of bounded length.</summary>
    public string FirstMessage => EngineLog.OneLine(First.Describe(), ModFaultHandler.MaxMessageLength);
}
