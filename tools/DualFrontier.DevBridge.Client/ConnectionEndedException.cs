using System;
namespace DualFrontier.DevBridge.Client;

/// <summary>The socket ended before a reply. The client turns it into an answer; it does not leave.</summary>
internal sealed class ConnectionEndedException : Exception
{
    public ConnectionEndedException(string message, bool protocolViolation = false)
        : base(message)
        => ProtocolViolation = protocolViolation;

    /// <summary>The engine sent what the contract does not allow, and the client closed.</summary>
    public bool ProtocolViolation { get; }
}
