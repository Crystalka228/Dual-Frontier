using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_component_bytes_request</c>.
/// Request of <see cref="DevBridgeOp.WorldComponentBytes"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeComponentBytesRequest
{
    public ulong Entity;
    public uint TypeId;
    public uint Reserved;
}
