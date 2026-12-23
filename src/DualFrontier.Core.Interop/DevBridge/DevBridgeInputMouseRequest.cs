using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_input_mouse_request</c>.
/// Request of <see cref="DevBridgeOp.InputMouse"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeInputMouseRequest
{
    public int X;
    public int Y;
    public uint Action;
    public uint Button;
    public int Count;
}
