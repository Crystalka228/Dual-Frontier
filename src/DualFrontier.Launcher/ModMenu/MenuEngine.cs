using System;
using System.Collections.Generic;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Diagnostics;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>What the menu asks of the engine. It is a session in the game, and a controller alone in a test.</summary>
/// <param name="Mods">Holds the editing session and changes the mods.</param>
/// <param name="Tick">The number of ticks so far.</param>
/// <param name="FaultRevision">Another number when <paramref name="ReadFaults"/> has something new.</param>
/// <param name="ReadFaults">The faults of the mods.</param>
/// <param name="StartWarnings">What the start warned about.</param>
/// <param name="Log">Where the menu writes down what it did.</param>
internal sealed record MenuEngine(
    ModMenuController Mods,
    Func<long> Tick,
    Func<long> FaultRevision,
    Func<IReadOnlyList<ModFault>> ReadFaults,
    IReadOnlyList<ValidationWarning> StartWarnings,
    EngineLog Log)
{
    public static MenuEngine Of(EngineSession session) => new(
        session.Controller,
        () => session.Loop.Tick,
        () => session.FaultRevision,
        session.ReadFaults,
        session.Start.Warnings,
        EngineLog.Shared);
}
