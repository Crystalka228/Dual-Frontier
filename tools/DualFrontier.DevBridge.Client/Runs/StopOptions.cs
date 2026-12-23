using System;

namespace DualFrontier.DevBridge.Client.Runs;

/// <summary>How a stop goes about it.</summary>
public sealed record StopOptions
{
    /// <summary>How long the engine has to end after it was asked to.</summary>
    public TimeSpan QuitTimeout { get; init; } = Limits.DefaultQuitTimeout;

    /// <summary>How long each call of the stop waits.</summary>
    public DevBridgeClientOptions Client { get; init; } = new();

    /// <summary>Kill the engine also when only another tool at the bridge keeps it from being asked.</summary>
    public bool Force { get; init; }
}
