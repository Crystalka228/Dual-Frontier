using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_entities_with_request</c>.
/// Request of <see cref="DevBridgeOp.WorldEntitiesWith"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeEntitiesWithRequest
{
    public uint TypeId;
    public uint Offset;
    public uint Limit;
}
