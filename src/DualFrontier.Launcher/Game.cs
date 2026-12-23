using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Runtime;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Window;

namespace DualFrontier.Launcher;

/// <summary>
/// The parts of a running game, each set as soon as it exists, so that a start that stops halfway can
/// be released.
/// </summary>
internal sealed class Game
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
            // The loader accepts exactly one root. A distribution has it beside the manifest; a development
            // build has no assets there, and the search goes on upwards to those of the repository.
            AssetsDirectory = manifest.AssetRoots[0],
            AssetSearchStart = distributionRoot,
            EnableFrameCapture = captureFrames,
            Log = line =>
            {
                EngineLog.Shared.Write(EngineLogLevel.Warning, "runtime", line);

                // It speaks during the release of the device, and a driver can end the process there.
                EngineLog.Shared.Flush();
            },
        });
        Runtime.Ui.BeginLoading();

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
        MapView mapView = MapView.Of(manifest.Scenario);
        Renderer = new LauncherRenderer(Runtime, bridge, dispatcher, sceneState, _atlas, mapView);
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
