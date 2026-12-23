using System;
using System.IO;
using System.Runtime.ExceptionServices;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Window;

namespace DualFrontier.Launcher;

/// <summary>
/// The composition root of the game: reads the distribution manifest, builds the Vulkan runtime and
/// the engine session, and draws on the main thread what the simulation thread sends over the
/// <see cref="PresentationBridge"/>.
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
        bool started = TryStart(
            () => game.Build(captureFrames),
            () => game.Session?.Dispose(),
            () => game.Renderer?.Shutdown(),
            () =>
            {
                game.ReleaseDevice();
#if DF_DEVBRIDGE
                devBridge?.Close();
#endif
            });
        if (!started)
            return CannotStart;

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

    /// <summary>
    /// Runs <paramref name="start"/>. When it finds that this computer or this folder cannot run the game,
    /// says so in one line on standard error, releases what exists and returns false. The order is that of
    /// <see cref="RunThenRelease"/>, and the line is written first for the reason given there.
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
        catch (CannotStartException refusal)
        {
            WriteRefusal(refusal);
        }

        releaseSession();
        releaseRenderer();
        releaseDevice();
        return false;
    }

    /// <summary>
    /// Writes the line that says what is missing, and below it the hint for a developer when the program
    /// lies in a source tree: a player cannot do what it asks.
    /// </summary>
    /// <param name="refusal">What to write.</param>
    /// <param name="from">Where to look for the source tree instead of the directory of the program.</param>
    internal static void WriteRefusal(CannotStartException refusal, string? from = null)
    {
        try
        {
            Console.Error.WriteLine($"{CannotStartException.Marker} {refusal.Message}");
            if (refusal.DeveloperHint is not null
                && ProgramDirectory.FindUpwards("DualFrontier.sln", File.Exists, out _, from) is not null)
            {
                Console.Error.WriteLine($"For a developer: {refusal.DeveloperHint}");
            }
        }
        catch (Exception)
        {
            // The exit code still says it, and a broken standard error must not keep the rest from being
            // released.
        }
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
        try
        {
            Console.Error.WriteLine($"[FATAL] the main loop failed; the session is released first: {failure}");
        }
        catch (Exception)
        {
            // A broken standard error must not keep the session from being released.
        }
    }

    /// <summary>
    /// Starts the simulation and draws until the window closes. A lost device ends the process
    /// inside <see cref="DeviceLossBoundary"/>.
    /// </summary>
#if DF_DEVBRIDGE
    private static void RunMainLoop(
        Runtime.Runtime runtime, EngineSession session, LauncherRenderer renderer, LauncherDevBridge? devBridge)
    {
        devBridge?.Open(runtime, session);
#else
    private static void RunMainLoop(Runtime.Runtime runtime, EngineSession session, LauncherRenderer renderer)
    {
#endif
        session.Loop.Start();

        var deviceLoss = new DeviceLossBoundary();
        long frameIndex = 0;
        var lastFrameTime = DateTime.UtcNow;
        while (runtime.Window.IsOpen)
        {
            var now = DateTime.UtcNow;
            var deltaSeconds = (now - lastFrameTime).TotalSeconds;
            lastFrameTime = now;

            runtime.Window.PumpMessages();

            // Nothing consumes input yet, and the queue must not grow.
            while (runtime.InputQueue.TryDequeue(out IInputEvent? _))
            {
            }

#if DF_DEVBRIDGE
            if (devBridge is not null && !devBridge.Serve())
                break;
#endif

            deviceLoss.RunGuarded(frameIndex++, () => renderer.RenderFrame(deltaSeconds));
        }
    }

    /// <summary>
    /// The parts of a running game, each set as soon as it exists, so that a start that stops halfway can
    /// be released.
    /// </summary>
    private sealed class Game
    {
        private SpriteTexture? _atlas;

        public Runtime.Runtime? Runtime { get; private set; }

        public EngineSession? Session { get; private set; }

        public LauncherRenderer? Renderer { get; private set; }

        public void Build(bool captureFrames)
        {
            // First, so that a broken manifest fails before a window or a device exists.
            string manifestPath = DistributionManifestLoader.Locate();
            DistributionManifest manifest = DistributionManifestLoader.Load(manifestPath);
            string distributionRoot = DistributionManifestLoader.RootFor(manifestPath);

            // The content assemblies lie beside the executable but not in its dependency file, because
            // the engine does not reference them. The probe must be there before the first mod loads.
            DistributionAssemblyProbe.Install(
                distributionRoot, System.Runtime.Loader.AssemblyLoadContext.Default);

            Runtime = DualFrontier.Runtime.Runtime.Create(new RuntimeOptions
            {
                Window = new WindowOptions
                {
                    Title = manifest.Product.Name,
                    Width = 1280,
                    Height = 720,
                },
                // The loader accepts exactly one root. It is passed on as written and not combined with the
                // distribution root: a development build has no assets beside the program, and the asset
                // manager looks for a relative path upwards from there.
                AssetsDirectory = manifest.AssetRoots[0],
                EnableFrameCapture = captureFrames,
            });

            PngImage atlasImage = LauncherProceduralAtlas.GenerateAtlas();
            VulkanImage atlasVkImage = VulkanImage.CreateFromPngImage(
                Runtime.VulkanDevice, Runtime.MemoryAllocator, Runtime.TextureUploader, atlasImage);
            var atlasSampler = new VulkanSampler(Runtime.VulkanDevice);
            _atlas = new SpriteTexture(atlasVkImage, atlasSampler);

            // It throws when a root mod does not load: a distribution without one is a broken product.
            var bridge = new PresentationBridge();
            Session = EngineComposer.CreateSession(bridge, manifest, distributionRoot);

            var sceneState = new SceneState();
            var dispatcher = new RenderCommandDispatcher(sceneState);
            Renderer = new LauncherRenderer(Runtime, bridge, dispatcher, sceneState, _atlas);
            Renderer.Initialize();
            Runtime.Window.Show();
        }

        /// <summary>Releases the atlas and the runtime, after the renderer has let go of them.</summary>
        public void ReleaseDevice()
        {
            _atlas?.Dispose();
            Runtime?.Dispose();
        }
    }
}
