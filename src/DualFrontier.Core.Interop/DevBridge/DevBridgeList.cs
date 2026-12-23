using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_list</c>.
/// The head of every reply that is a list.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeList
{
    public uint Count;
    public uint Total;
}
