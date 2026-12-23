using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_field</c>.
/// The head of one record in the reply of <see cref="DevBridgeOp.WorldFields"/>;
/// the name follows it.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeField
{
    public uint RecordSize;
    public uint Width;
    public uint Height;
    public uint CellSize;
    public uint NameLength;
}
