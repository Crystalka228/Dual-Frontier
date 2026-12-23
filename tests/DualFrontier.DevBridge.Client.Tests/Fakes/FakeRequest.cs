using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Client.Tests.Fakes;

internal sealed record FakeRequest(DevBridgeOp Op, uint Id, byte[] Payload);
