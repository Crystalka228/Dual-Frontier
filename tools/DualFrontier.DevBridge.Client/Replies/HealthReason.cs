namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>One reason why the engine runs degraded.</summary>
public sealed record HealthReason(string Source, string? Mod, string Fault, long Tick, string Advice);
