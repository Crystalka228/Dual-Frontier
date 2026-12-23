using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_sim_step_request</c>.
/// Request of <see cref="DevBridgeOp.SimStep"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeSimStepRequest
{
    public uint Ticks;
}
