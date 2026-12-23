using DualFrontier.DevBridge.Client.Verdicts;
namespace DualFrontier.DevBridge.Client.Engine;

/// <summary>
/// The outcome of a start: an engine with a client attached, or the failure that stopped it, or a
/// refusal that nothing was tried at all.
/// </summary>
public sealed record EngineStart(EngineRun? Run, DevBridgeClient? Client, RunFailure? Failure, string? Refusal)
{
    public bool Started => Client is not null;
}
