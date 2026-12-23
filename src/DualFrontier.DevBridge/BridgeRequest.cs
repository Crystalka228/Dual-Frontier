using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge;

/// <summary>
/// One request on its way through the host. A class and no record: two requests with equal contents are
/// still two.
/// </summary>
internal sealed class BridgeRequest
{
    public BridgeRequest(BridgeClient client, DevBridgeMessage header, byte[] payload, long deadline)
    {
        Client = client;
        Op = header.Op;
        Id = header.RequestId;
        Payload = payload;
        Deadline = deadline;
    }

    /// <summary>Who asked, and gets the reply.</summary>
    public BridgeClient Client { get; }

    public DevBridgeOp Op { get; }

    /// <summary>The number the tool gave it.</summary>
    public uint Id { get; }

    public byte[] Payload { get; }

    /// <summary>The timestamp at which it is dropped unless its thread has begun with it.</summary>
    public long Deadline { get; }
}

/// <summary>The reply of a request. Only the first <paramref name="Length"/> bytes count.</summary>
internal sealed record BridgeReply(BridgeRequest Request, DevBridgeStatus Status, byte[] Payload, int Length);
