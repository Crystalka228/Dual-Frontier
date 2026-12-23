using System;
using System.Runtime.ExceptionServices;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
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
internal static class Program
{
    public static int Main(string[] args)
    {
#if DF_DEVBRIDGE
        if (!LauncherDevBridge.TryStart(args, out LauncherDevBridge? devBridge))
            return 2;
#endif

        // First, so that a broken manifest fails before a window or a device exists.
        string manifestPath = DistributionManifestLoader.Locate();
        DistributionManifest manifest = DistributionManifestLoader.Load(manifestPath);
        string distributionRoot = DistributionManifestLoader.RootFor(manifestPath);

        // The content assemblies lie beside the executable but not in its dependency file, because
        // the engine does not reference them. The probe must be there before the first mod loads.
        DistributionAssemblyProbe.Install(distributionRoot, System.Runtime.Loader.AssemblyLoadContext.Default);

        var runtimeOptions = new RuntimeOptions
        {
            Window = new WindowOptions
            {
                Title = manifest.Product.Name,
                Width = 1280,
                Height = 720,
            },
            // The loader accepts exactly one root. It is passed on as written and not combined with
            // the distribution root: no build step puts an assets tree beside the executable, and
            // the asset manager looks for a relative path itself but throws on an absolute one that
            // does not exist.
            AssetsDirectory = manifest.AssetRoots[0],
#if DF_DEVBRIDGE
            EnableFrameCapture = devBridge is not null,
#endif
        };
        using var runtime = Runtime.Runtime.Create(runtimeOptions);

        PngImage atlasImage = LauncherProceduralAtlas.GenerateAtlas();
        VulkanImage atlasVkImage = VulkanImage.CreateFromPngImage(
            runtime.VulkanDevice, runtime.MemoryAllocator, runtime.TextureUploader, atlasImage);
        var atlasSampler = new VulkanSampler(runtime.VulkanDevice);
        using var atlasTexture = new SpriteTexture(atlasVkImage, atlasSampler);

        // It throws when a root mod does not load: a distribution without one is a broken product.
        var bridge = new PresentationBridge();
        using EngineSession session =
            EngineComposer.CreateSession(bridge, manifest, distributionRoot);

        var sceneState = new SceneState();
        var dispatcher = new RenderCommandDispatcher(sceneState);
        using var renderer = new LauncherRenderer(runtime, bridge, dispatcher, sceneState, atlasTexture);

        renderer.Initialize();
        runtime.Window.Show();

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
        return 0;
    }

    /// <summary>
    /// Runs the main loop, then stops and releases the session, then the renderer
    /// (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1, the eight steps): the world gives its compute
    /// pipelines back through the device, so the device must still be there.
    ///
    /// <para>
    /// The order is the same when the loop throws, and the exception goes on from here afterwards.
    /// The <c>using</c> declarations of <see cref="Main"/> cannot do this. They release the renderer
    /// first, and .NET does not promise to run them for an exception that nothing catches.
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
}
