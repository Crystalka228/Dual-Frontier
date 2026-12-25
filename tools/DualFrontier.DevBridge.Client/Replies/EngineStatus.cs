using System.Collections.Generic;
namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>The state of the engine as a whole, at one moment.</summary>
public sealed record EngineStatus(
    long Tick,
    bool Paused,
    string Health,
    IReadOnlyList<HealthReason> Reasons,
    IReadOnlyList<ModState> Mods,
    IReadOnlyList<SystemState> Systems,
    SceneState Scene)
{
    public bool Degraded => Health != "normal";
}
