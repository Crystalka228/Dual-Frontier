using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_hello</c>.
/// Reply of <see cref="DevBridgeOp.Hello"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeHello
{
    public uint ContractVersion;
    public uint AbiVersion;
    public uint ProcessId;
    public uint HasNativeProvider;
}
