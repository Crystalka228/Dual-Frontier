using System.Diagnostics.CodeAnalysis;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge;

/// <summary>
/// What the bridge asks of the window. The Launcher answers, so that this assembly needs no reference
/// to the graphics runtime. All members are called on the main thread, between two frames.
/// </summary>
internal interface IBridgeScreen
{
    /// <summary>Whether the window can be read back.</summary>
    bool CanCapture { get; }

    /// <summary>Pixels of a picture of the window as it is now.</summary>
    (int Width, int Height) PictureSize { get; }

    /// <summary>
    /// Asks for a picture of a frame that is drawn after this call. A picture asked for before and not taken
    /// is given up.
    /// </summary>
    void RequestPicture();

    /// <summary>Hands over the picture asked for, once; false until its frame has been shown.</summary>
    bool TryTakePicture([NotNullWhen(true)] out ScreenPicture? picture);

    DevBridgeCamera ReadCamera();

    void MoveCamera(float x, float y, float zoom);
}

/// <summary>One picture of the window.</summary>
/// <param name="Width">Pixels in a row.</param>
/// <param name="Height">Rows, the top one first.</param>
/// <param name="PixelsRgba8">Four bytes for every pixel, sRGB, with no gap between rows.</param>
/// <param name="FrameIndex">Frames drawn before this one since the start.</param>
internal sealed record ScreenPicture(int Width, int Height, byte[] PixelsRgba8, long FrameIndex);
