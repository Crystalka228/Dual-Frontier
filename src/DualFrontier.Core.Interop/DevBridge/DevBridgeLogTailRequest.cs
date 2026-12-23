using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_log_tail_request</c>.
/// Request of <see cref="DevBridgeOp.LogTail"/>; the filter follows it.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeLogTailRequest
{
    public uint MaxLines;
    public uint FilterLength;
}
