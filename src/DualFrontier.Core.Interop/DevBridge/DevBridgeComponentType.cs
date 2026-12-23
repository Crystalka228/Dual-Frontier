using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_component_type</c>.
/// One item of the reply of <see cref="DevBridgeOp.WorldComponentTypes"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeComponentType
{
    public uint TypeId;
    public uint ComponentSize;
    public uint RowCount;
}
