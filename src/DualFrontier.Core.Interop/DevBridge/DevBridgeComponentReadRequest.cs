using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_component_read_request</c>.
/// Request of <see cref="DevBridgeOp.ComponentRead"/>; the name follows it.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeComponentReadRequest
{
    public ulong Entity;
    public uint NameLength;
    public uint Reserved;
}
