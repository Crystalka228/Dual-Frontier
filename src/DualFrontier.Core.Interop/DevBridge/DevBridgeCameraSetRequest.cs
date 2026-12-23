using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_camera_set_request</c>.
/// Request of <see cref="DevBridgeOp.CameraSet"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeCameraSetRequest
{
    public float X;
    public float Y;
    public float Zoom;
}
