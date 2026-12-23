namespace DualFrontier.Application.Loop;

/// <summary>The time and the pause, read on the simulation thread between two ticks.</summary>
/// <param name="Tick">Ticks finished since the start.</param>
/// <param name="PauseOwners">Who holds the pause; none means that the simulation runs.</param>
internal readonly record struct SimulationState(long Tick, PauseOwners PauseOwners);

/// <summary>Whether <see cref="GameLoop.Step"/> was allowed to run.</summary>
internal enum StepStatus
{
    /// <summary>It ran, and stands still again.</summary>
    Stepped,

    /// <summary>The bridge does not hold the pause. No tick ran.</summary>
    NotPaused,

    /// <summary>The engine holds the pause as well and needs the simulation to stand still. No tick ran.</summary>
    HeldByEngine,
}

/// <summary>The answer of <see cref="GameLoop.Step"/>.</summary>
/// <param name="Status">Whether the step was allowed.</param>
/// <param name="TicksRun">
/// Ticks this step ran. Fewer than asked when the engine shut down or took the pause in the middle.
/// </param>
/// <param name="State">The state after the step.</param>
internal readonly record struct StepResult(StepStatus Status, int TicksRun, SimulationState State);
