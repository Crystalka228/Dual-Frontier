using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_message</c>.
/// The header of every message on the socket, in both directions.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeMessage
{
    public uint PayloadLength;
    public DevBridgeOp Op;
    public uint RequestId;
    public DevBridgeStatus Status;
}
