using System.Collections.Generic;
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
            const uint Known =
                DevBridgeContract.PausedByBridge | DevBridgeContract.PausedByEngine | DevBridgeContract.PausedByScreen;
            List<string> owners = new();
            if (PausedByBridge)
            {
                owners.Add("the bridge");
            }

            if ((PauseOwners & DevBridgeContract.PausedByEngine) != 0)
            {
                owners.Add("the engine itself");
            }

            if ((PauseOwners & DevBridgeContract.PausedByScreen) != 0)
            {
                owners.Add("a screen over the scene");
            }

            if ((PauseOwners & ~Known) != 0)
            {
                owners.Add($"an unknown owner ({PauseOwners & ~Known})");
            }

            return owners.Count == 0 ? "running" : "paused by " + string.Join(" and ", owners);
        }
    }
}
