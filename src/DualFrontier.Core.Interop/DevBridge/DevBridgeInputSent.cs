using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_input_sent</c>.
/// Reply of the two operations of input.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeInputSent
{
    public uint Events;
    public uint Taken;
}
