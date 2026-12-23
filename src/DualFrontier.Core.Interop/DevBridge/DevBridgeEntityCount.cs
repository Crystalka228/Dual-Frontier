using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_entity_count</c>.
/// Reply of <see cref="DevBridgeOp.WorldEntityCount"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeEntityCount
{
    public uint Alive;
}
