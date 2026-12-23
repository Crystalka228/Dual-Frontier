namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>One mod and whether it faulted.</summary>
public sealed record ModState(string Id, string Version, string State, string? Fault);
