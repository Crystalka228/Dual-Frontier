using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop.DevBridge;
using DualFrontier.DevBridge;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Launcher;

/// <summary>
/// The development bridge as <see cref="Program"/> uses it, and the window as the bridge uses it. This
/// file and every call to it are compiled in a build with the MSBuild property <c>DevBridge</c> only.
/// </summary>
internal sealed class LauncherDevBridge : IBridgeScreen
{
    private readonly DevBridgeOptions _options;
    private readonly LogLines _log = new();
    private readonly LogTee _tee;

    private Runtime.Runtime? _runtime;
    private BridgeInput? _input;
    private DevBridgeHost? _host;

    private LauncherDevBridge(DevBridgeOptions options)
    {
        _options = options;
        _tee = LogTee.Install(_log);
    }

    bool IBridgeScreen.CanCapture => _runtime!.FrameCapture is not null;

    (int Width, int Height) IBridgeScreen.PictureSize
        => ((int)_runtime!.Swapchain.Width, (int)_runtime.Swapchain.Height);

    (int Width, int Height) IBridgeScreen.WindowSize => (_runtime!.Window.Width, _runtime.Window.Height);

    /// <summary>
    /// Reads the command line and starts to keep the log. False when the arguments or the place of the
    /// socket are refused; the reason is on standard error then and the engine must not start.
    /// Without a flag of the bridge <paramref name="bridge"/> is null.
    /// </summary>
    public static bool TryStart(string[] args, out LauncherDevBridge? bridge)
    {
        bridge = null;
        if (!DevBridgeOptions.TryParse(args, out DevBridgeOptions? options, out string? refusal)
            || (options is not null && (refusal = Refusal(options)) is not null))
        {
            EngineLog.Shared.Write(
                EngineLogLevel.Error, "devbridge", $"the engine does not start: {refusal}", mark: "[DEVBRIDGE]");
            EngineLog.Shared.Flush();
            return false;
        }
        if (options is not null)
            bridge = new LauncherDevBridge(options);
        return true;
    }

    /// <summary>Opens the socket. Call it with the renderer ready and the loop not started.</summary>
    public void Open(Runtime.Runtime runtime, EngineSession session, InputRouter input)
    {
        _runtime = runtime;
        _input = new BridgeInput(runtime.InputQueue, input);
        _host = DevBridgeHost.Open(_options, session, this, _log);
    }

    /// <summary>
    /// Answers what waits for the main thread. Call it before every frame; false means that a tool ended
    /// the engine.
    /// </summary>
    public bool Serve()
    {
        _host!.ServeMainThread();
        return !_host.QuitAsked;
    }

    /// <summary>Closes the socket. Call it after the last frame and before the session is released.</summary>
    public void Close()
    {
        _host?.Close();
        _tee.Dispose();
    }

    // The Launcher goes straight into a scene, so a flag that it took without a word would do nothing.
    private static string? Refusal(DevBridgeOptions options)
        => options.StartInMenu
            ? $"'{DevBridgeOptions.MenuFlag}' needs a main menu, and this engine has none."
            : BridgeSocket.Refusal(options.SocketPath);

    void IBridgeScreen.RequestPicture() => _runtime!.FrameCapture!.Request();

    bool IBridgeScreen.TryTakePicture([NotNullWhen(true)] out ScreenPicture? picture)
    {
        // The capture counts frames from 1.
        picture = _runtime!.FrameCapture!.TryTake(out CapturedFrame? frame)
            ? new ScreenPicture(frame.Width, frame.Height, frame.PixelsRgba8, frame.FrameNumber - 1)
            : null;
        return picture is not null;
    }

    DevBridgeCamera IBridgeScreen.ReadCamera()
    {
        Camera2D camera = _runtime!.Camera;
        return new DevBridgeCamera
        {
            X = camera.Position.X,
            Y = camera.Position.Y,
            Zoom = camera.Zoom,
            ViewportWidth = camera.ViewportSize.X,
            ViewportHeight = camera.ViewportSize.Y,
        };
    }

    void IBridgeScreen.MoveCamera(float x, float y, float zoom)
    {
        _runtime!.Camera.Position = new Vector2(x, y);
        _runtime.Camera.Zoom = zoom;
    }

    string? IBridgeScreen.FindKey(string name) => BridgeInput.FindKey(name);

    DevBridgeInputSent IBridgeScreen.SendKey(string key, DevBridgeInputKeyRequest ask) => _input!.SendKey(key, ask);

    DevBridgeInputSent IBridgeScreen.SendMouse(DevBridgeInputMouseRequest ask) => _input!.SendMouse(ask);
}
