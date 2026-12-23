using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_frame</c>.
/// The head of the reply of <see cref="DevBridgeOp.FrameCapture"/>; the pixels
/// follow it.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeFrame
{
    public uint Width;
    public uint Height;
    public uint RowBytes;
    public uint Format;
    public long Tick;
    public long FrameIndex;
}
