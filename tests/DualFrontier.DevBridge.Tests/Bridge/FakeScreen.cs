using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.Launcher;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>
/// A window of 2 by 1 pixels whose picture shows the number of its frame in every byte, and which can
/// lose frames. Its input takes the way it has in the game, to a menu that opens with F10.
/// </summary>
internal sealed class FakeScreen : IBridgeScreen
{
    private ScreenPicture? _picture;
    private volatile bool _requested;
    private int _framesDrawn;

    public bool CanCapture { get; set; } = true;

    /// <summary>What the window says of its size; the pictures stay as small as they are.</summary>
    public (int Width, int Height) PictureSize { get; set; } = (2, 1);

    public (int Width, int Height) WindowSize => (1280, 720);

    public FakeMenu Input { get; } = new();

    public int PicturesAskedFor { get; private set; }

    /// <summary>Runs on the main thread inside every request that reads the camera.</summary>
    public Action WhenTheCameraIsRead { get; set; } = () => { };

    public bool CameraWasRead { get; private set; }

    /// <summary>Runs on the main thread inside every look for a picture that was asked for.</summary>
    public Action WhenAPictureIsLookedFor { get; set; } = () => { };

    /// <summary>The camera as the last picture shows it.</summary>
    public DevBridgeCamera CameraInThePicture { get; private set; }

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
        Array.Fill(pixels, (byte)index);
        _picture = new ScreenPicture(2, 1, pixels, index);
        CameraInThePicture = Camera;
        _requested = false;
    }

    public void RequestPicture()
    {
        PicturesAskedFor++;
        _picture = null;
        _requested = true;
    }

    public bool TryTakePicture([NotNullWhen(true)] out ScreenPicture? picture)
    {
        WhenAPictureIsLookedFor();
        picture = _picture;
        _picture = null;
        return picture is not null;
    }

    public DevBridgeCamera ReadCamera()
    {
        CameraWasRead = true;
        WhenTheCameraIsRead();
        return Camera;
    }

    public void MoveCamera(float x, float y, float zoom) => Camera = Camera with { X = x, Y = y, Zoom = zoom };

    public string? FindKey(string name) => BridgeInput.FindKey(name);

    public DevBridgeInputSent SendKey(string key, DevBridgeInputKeyRequest ask) => Input.FromTheBridge.SendKey(key, ask);

    public DevBridgeInputSent SendMouse(DevBridgeInputMouseRequest ask) => Input.FromTheBridge.SendMouse(ask);
}
