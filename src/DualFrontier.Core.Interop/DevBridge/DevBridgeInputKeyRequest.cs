using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_input_key_request</c>.
/// Request of <see cref="DevBridgeOp.InputKey"/>; the name of the key follows it.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeInputKeyRequest
{
    public uint Action;
    public uint Modifiers;
    public uint Count;
    public uint NameLength;
}
