namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>A component type with its name.</summary>
public sealed record ComponentInfo(uint Id, string Name, string Owner, uint Size, uint Rows);
