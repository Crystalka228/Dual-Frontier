namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>
/// Time and the pause, read when no tick is running; <c>TicksRun</c> is what this operation ran, 0 for all
/// but a step.
/// </summary>
public sealed record SimState(long Tick, uint PauseOwners, uint TicksRun)
{
    public bool Paused => PauseOwners != 0;
}
