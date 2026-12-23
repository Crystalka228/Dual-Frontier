using DualFrontier.Core.Interop.DevBridge;
namespace DualFrontier.DevBridge.Client;

/// <summary>One reply message: its status and its payload.</summary>
internal readonly record struct BridgeReply(DevBridgeStatus Status, byte[] Payload);
