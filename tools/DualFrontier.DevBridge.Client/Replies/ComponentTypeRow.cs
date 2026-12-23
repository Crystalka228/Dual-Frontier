namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>A component type as the storage knows it, without a name.</summary>
public sealed record ComponentTypeRow(uint TypeId, uint ComponentSize, uint RowCount);
