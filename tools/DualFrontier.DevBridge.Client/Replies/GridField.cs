namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>A named two-dimensional grid beside the components.</summary>
public sealed record GridField(string Name, uint Width, uint Height, uint CellSize);
