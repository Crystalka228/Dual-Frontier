using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_sim_state</c>.
/// Reply of <see cref="DevBridgeOp.SimState"/> and of the pause, resume and step
/// operations.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeSimState
{
    public long Tick;
    public uint PauseOwners;
    public uint TicksRun;
}
