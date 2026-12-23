using System.Diagnostics.CodeAnalysis;
using System.Threading;
using DualFrontier.Core.Interop.DevBridge;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// A window of 2 by 1 pixels whose picture shows the number of its frame in every byte, and which can
/// lose frames.
/// </summary>
internal sealed class FakeScreen : IBridgeScreen
{
    private ScreenPicture? _picture;
    private volatile bool _requested;
    private int _framesDrawn;

    public bool CanCapture { get; set; } = true;

    /// <summary>Frames that are drawn and never shown, as when the window changes its size.</summary>
    public int FramesToLose { get; set; }

    public int FramesDrawn => Volatile.Read(ref _framesDrawn);

    public bool PictureIsRequested => _requested;

    public DevBridgeCamera Camera { get; private set; } =
        new() { X = 1, Y = 2, Zoom = 3, ViewportWidth = 2, ViewportHeight = 1 };

    public void DrawFrame()
    {
        int index = _framesDrawn;
        Volatile.Write(ref _framesDrawn, index + 1);
        if (!_requested)
            return;
        if (FramesToLose > 0)
        {
            FramesToLose--;
            return;
        }
        var pixels = new byte[8];
        System.Array.Fill(pixels, (byte)index);
        _picture = new ScreenPicture(2, 1, pixels, index);
        _requested = false;
    }

    public void RequestPicture() => _requested = true;

    public bool TryTakePicture([NotNullWhen(true)] out ScreenPicture? picture)
    {
        picture = _picture;
        _picture = null;
        return picture is not null;
    }

    public DevBridgeCamera ReadCamera() => Camera;

    public void MoveCamera(float x, float y, float zoom) => Camera = Camera with { X = x, Y = y, Zoom = zoom };
}
