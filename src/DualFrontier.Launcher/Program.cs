using System;
using System.IO;
using System.Runtime.ExceptionServices;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.Interop;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Ui;
using DualFrontier.Runtime.Window;

namespace DualFrontier.Launcher;

/// <summary>
/// The composition root of the game: reads the distribution manifest, builds the Vulkan runtime and
/// the engine session, and draws on the main thread what the simulation thread sends over the
/// <see cref="DualFrontier.Application.Bridge.PresentationBridge"/>.
/// </summary>
/// <remarks>
/// Exit codes: 0 after the window was closed, 1 when this computer or this folder cannot run the game, 2 when
/// the development bridge refuses the command line. A defect ends the process with an exception.
/// </remarks>
internal static class Program
{
    private const int CannotStart = 1;

    public static int Main(string[] args)
    {
#if DF_DEVBRIDGE
        if (!LauncherDevBridge.TryStart(args, out LauncherDevBridge? devBridge))
            return 2;
        bool captureFrames = devBridge is not null;
#else
        const bool captureFrames = false;
#endif

        var game = new Game();
        if (!TryStart(game, captureFrames))
        {
#if DF_DEVBRIDGE
            devBridge?.Close();
#endif
            return CannotStart;
        }

        // A start that went well has set all of them.
        Runtime.Runtime runtime = game.Runtime!;
        EngineSession session = game.Session!;
        LauncherRenderer renderer = game.Renderer!;
#if DF_DEVBRIDGE
        RunThenRelease(
            () => RunMainLoop(runtime, session, renderer, devBridge),
            () =>
            {
                devBridge?.Close();
                session.Dispose();
            },
            renderer.Shutdown);
#else
        RunThenRelease(
            () => RunMainLoop(runtime, session, renderer),
            session.Dispose,
            renderer.Shutdown);
#endif
        game.ReleaseDevice();
        return 0;
    }

    /// <summary>Builds the game; false when it was refused, with everything it had built released.</summary>
    internal static bool TryStart(Game game, bool captureFrames) => TryStart(
        () => game.Build(captureFrames),
        () => game.Session?.Dispose(),
        () => game.Renderer?.Shutdown(),
        game.ReleaseDevice);

    /// <summary>
    /// Runs <paramref name="start"/>. When it finds that this computer or this folder cannot run the game,
    /// says so in one line on standard error, releases what exists and returns false. The order is that of
    /// <see cref="RunThenRelease"/>, and the line is written first for the reason given there.
    ///
    /// <para>
    /// The line is written in the filter of the catch. .NET runs a filter before any <c>finally</c> between the
    /// throw and here, so the reason is out before the parts of <paramref name="start"/> release what they
    /// had begun, and none of them has to know who writes it.
    /// </para>
    ///
    /// <para>
    /// No other exception is caught. It is a defect, and a catch here would release what the exception left
    /// in an unknown state and hide the crash from whoever reports it.
    /// </para>
    /// </summary>
    internal static bool TryStart(
        Action start, Action releaseSession, Action releaseRenderer, Action releaseDevice)
    {
        try
        {
            start();
            return true;
        }
        catch (CannotStartException refusal) when (WriteRefusal(refusal))
        {
        }

        releaseSession();
        releaseRenderer();
        releaseDevice();
        return false;
    }

    /// <summary>
    /// Writes the line that says what is missing, and below it the hint for a developer when the program
    /// lies in a source tree: a player cannot do what it asks. Always true, as the filter it serves takes
    /// every refusal.
    /// </summary>
    /// <param name="refusal">What to write.</param>
    /// <param name="from">Where to look for the source tree instead of the directory of the program.</param>
    internal static bool WriteRefusal(CannotStartException refusal, string? from = null)
    {
        EngineLog.Shared.Write(
            EngineLogLevel.Error, "start", refusal.Message, mark: CannotStartException.Marker);
        if (refusal.DeveloperHint is not null
            && ProgramDirectory.FindUpwards("DualFrontier.sln", File.Exists, out _, from) is not null)
        {
            EngineLog.Shared.Write(
                EngineLogLevel.Error, "start", refusal.DeveloperHint, mark: "For a developer:");
        }

        // The release that follows can hang or end the process.
        EngineLog.Shared.Flush();
        return true;
    }

    /// <summary>
    /// Runs the main loop, then stops and releases the session, then the renderer
    /// (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1, the eight steps): the world gives its compute
    /// pipelines back through the device, so the device must still be there.
    ///
    /// <para>
    /// The order is the same when the loop throws, and the exception goes on from here afterwards.
    /// A <c>finally</c> of <see cref="Main"/> cannot do this: .NET does not promise to run one for an
    /// exception that nothing catches.
    /// </para>
    /// </summary>
    internal static void RunThenRelease(Action mainLoop, Action releaseSession, Action releaseRenderer)
    {
        ExceptionDispatchInfo? failure = null;
        try
        {
            mainLoop();
        }
        catch (Exception ex)
        {
            failure = ExceptionDispatchInfo.Capture(ex);

            // Before the release and not after it: a missed fence ends the process in there, and a
            // release that throws takes the place of this exception.
            WriteFailure(ex);
        }

        releaseSession();
        releaseRenderer();
        failure?.Throw();
    }

    private static void WriteFailure(Exception failure)
    {
        EngineLog.Shared.WriteWithStack(
            EngineLogLevel.Error, "launcher", "the main loop failed; the session is released first", failure, "[FATAL]");
        EngineLog.Shared.Flush();
    }

    /// <summary>
    /// Starts the simulation and draws until the window closes. A lost device ends the process
    /// inside <see cref="DeviceLossBoundary"/>.
    /// </summary>
#if DF_DEVBRIDGE
    private static void RunMainLoop(
        Runtime.Runtime runtime, EngineSession session, LauncherRenderer renderer, LauncherDevBridge? devBridge)
    {
        // A tool drives a game with an open bridge, also while the player looks at something else.
        Action<bool>? focusChanged = devBridge is null ? FollowFocus(session.Loop) : null;
#else
    private static void RunMainLoop(Runtime.Runtime runtime, EngineSession session, LauncherRenderer renderer)
    {
        Action<bool> focusChanged = FollowFocus(session.Loop);
#endif
        IWindow window = runtime.Window;
        var menu = new ModMenuScreen(
            MenuEngine.Of(session), MenuTexts.In(Languages.OfThisComputer()), () => ViewportOf(window));
        var input = new InputRouter(runtime.InputQueue, menu, focusChanged);
#if DF_DEVBRIDGE
        devBridge?.Open(runtime, session, input);
#endif
        session.Loop.Start();

        var deviceLoss = new DeviceLossBoundary(beforeTheEnd: () => EngineLog.Shared.FlushBeforeTheEnd());
        long frameIndex = 0;
        var clock = new FrameClock();
        while (runtime.Window.IsOpen)
        {
            float deltaSeconds = clock.Update();

            runtime.Window.PumpMessages();
            BetweenFrames(input, session.Controller);
            menu.Update(deltaSeconds);

#if DF_DEVBRIDGE
            if (devBridge is not null && !devBridge.Serve())
                break;
#endif

            // Behind the bridge, whose input can open the menu too.
            renderer.Screen = menu.View;
            deviceLoss.RunGuarded(frameIndex++, () => renderer.RenderFrame(deltaSeconds));
        }
    }

    /// <summary>
    /// What a frame does before it is drawn. The input goes where it belongs, and then the mod menu goes on, so
    /// that what a key has asked for begins in the same frame. The menu changes the mods here because nothing
    /// else uses them now: this thread owns them, and it is not in the middle of a picture
    /// (CONCURRENCY_AND_MEMORY_MODEL section 1.1, the menu path). Without the call a menu that is opened
    /// during a tick never opens, and a commit never ends.
    /// </summary>
    internal static void BetweenFrames(InputRouter input, ModMenuController mods)
    {
        input.Route();
        mods.Update();
    }

    // A window that is put away can be empty for a while.
    private static UiViewport ViewportOf(IWindow window)
        => UiViewport.Fit((uint)Math.Max(1, window.Width), (uint)Math.Max(1, window.Height));

    /// <summary>
    /// The simulation stands still while the window has lost the focus. Only a loss pauses: a window that
    /// never had the focus, as on a display without a window manager, tells of none, and its game runs.
    /// </summary>
    internal static Action<bool> FollowFocus(GameLoop loop) => focused => loop.SetPausedByFocus(!focused);
}
