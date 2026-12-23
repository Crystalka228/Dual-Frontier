using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_entity_query_request</c>.
/// Request of <see cref="DevBridgeOp.EntityQuery"/>; the name follows it.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeEntityQueryRequest
{
    public uint Offset;
    public uint Limit;
    public uint NameLength;
    public uint Reserved;
}
