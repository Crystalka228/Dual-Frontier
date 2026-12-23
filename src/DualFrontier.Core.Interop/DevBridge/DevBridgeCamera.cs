using System.Runtime.InteropServices;

namespace DualFrontier.Core.Interop.DevBridge;

/// <summary>
/// <c>df_devbridge_camera</c>.
/// Reply of the two camera operations.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DevBridgeCamera
{
    public float X;
    public float Y;
    public float Zoom;
    public float ViewportWidth;
    public float ViewportHeight;
}
