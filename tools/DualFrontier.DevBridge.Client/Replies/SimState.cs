using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>
/// Time and the pause, read when no tick is running; <c>TicksRun</c> is what this operation ran, 0 for all
/// but a step.
/// </summary>
public sealed record SimState(long Tick, uint PauseOwners, uint TicksRun)
{
    public bool Paused => PauseOwners != 0;

    public bool PausedByBridge => (PauseOwners & DevBridgeContract.PausedByBridge) != 0;

    /// <summary>Whether the simulation runs, and who holds the pause when it does not.</summary>
    public string Pause
    {
        get
        {
            bool byEngine = (PauseOwners & DevBridgeContract.PausedByEngine) != 0;
            return (PausedByBridge, byEngine) switch
            {
                (true, true) => "paused by the bridge and the engine itself",
                (true, false) => "paused by the bridge",
                (false, true) => "paused by the engine itself",
                _ => Paused ? $"paused by an unknown owner ({PauseOwners})" : "running",
            };
        }
    }
}
