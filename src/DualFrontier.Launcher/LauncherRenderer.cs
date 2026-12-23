using System;
using System.Collections.Generic;
using System.Numerics;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Rendering;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Launcher;

/// <summary>
/// The product's <see cref="IRenderer"/>. Each frame drains <see cref="PresentationBridge"/> into
/// <see cref="SceneState"/> through <see cref="RenderCommandDispatcher"/>, then draws the scene and
/// presents it.
///
/// One frame is in flight: <see cref="RenderFrame"/> waits for the GPU before it returns, and that
/// wait is what lets the next frame overwrite the sprite vertices and reuse the one command buffer
/// and acquire semaphore (VULKAN_SUBSTRATE section 5.3, graphics-side frame synchronization).
/// </summary>
internal sealed class LauncherRenderer : IRenderer, IDisposable
{
    /// <summary>
    /// The map size the camera is fitted to. Nothing tells the renderer the real one, so a map of
    /// another size is drawn off-centre.
    /// </summary>
    private const float AssumedMapWidthTiles = 200f;
    private const float AssumedMapHeightTiles = 200f;

    /// <summary>The clear colour before the ambient modulation of <see cref="RenderFrame"/>.</summary>
    private static readonly Vector4 BaseClearColor = new(0.05f, 0.10f, 0.20f, 1.0f);

    private static readonly Vector2 MapWorldSize =
        new Vector2(AssumedMapWidthTiles, AssumedMapHeightTiles) * RenderCommandDispatcher.WorldUnitsPerTile;

    private readonly Runtime.Runtime _runtime;
    private readonly PresentationBridge _bridge;
    private readonly RenderCommandDispatcher _dispatcher;
    private readonly SceneState _sceneState;
    private readonly SpriteTexture _atlasTexture;

    private VulkanCommandBuffer? _commandBuffer;
    private VulkanSemaphore? _imageAvailable;
    private PerImageSemaphores? _renderFinished;
    private VulkanFence? _frameFence;

    private bool _initialized;
    private bool _disposed;

    public LauncherRenderer(
        Runtime.Runtime runtime,
        PresentationBridge bridge,
        RenderCommandDispatcher dispatcher,
        SceneState sceneState,
        SpriteTexture atlasTexture)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _sceneState = sceneState ?? throw new ArgumentNullException(nameof(sceneState));
        _atlasTexture = atlasTexture ?? throw new ArgumentNullException(nameof(atlasTexture));
    }

    /// <summary>
    /// Centres the camera on the assumed map and creates the synchronization objects, which
    /// <see cref="Shutdown"/> releases. The atlas texture stays the caller's.
    /// </summary>
    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized)
        {
            throw new InvalidOperationException("LauncherRenderer.Initialize called twice.");
        }

        _runtime.Camera.Position = MapWorldSize * 0.5f;
        _runtime.Camera.Rotation = 0f;
        FitCameraToSwapchain();

        _commandBuffer = _runtime.GraphicsCommandPool.AllocateBuffer();
        _imageAvailable = new VulkanSemaphore(_runtime.VulkanDevice);
        _renderFinished = new PerImageSemaphores(_runtime.VulkanDevice, _runtime.Swapchain.ImageCount);
        _frameFence = new VulkanFence(_runtime.VulkanDevice);

        _initialized = true;
    }

    /// <summary>
    /// Drains the bridge, draws the scene and presents it. When the swapchain is out of date it is
    /// recreated: at acquire this frame is not drawn, at present it was drawn and may not be shown.
    /// </summary>
    public void RenderFrame(double deltaSeconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized)
        {
            throw new InvalidOperationException("LauncherRenderer.RenderFrame called before Initialize.");
        }

        _bridge.DrainCommands(_dispatcher.Dispatch);

        uint imageIndex = _runtime.Swapchain.AcquireNextImage(
            _imageAvailable!.Handle, IntPtr.Zero, out bool outOfDate);
        if (outOfDate)
        {
            RecreateSwapchain();
            return;
        }

        // The ambient multiplier scales the sprite tints and the clear colour alike, so it reads as
        // light over the whole scene. At strength 0 it is exactly one and changes nothing.
        Vector3 ambient = _dispatcher.AmbientModulation;
        uint ambientTint = SpriteVertex.PackTintRgba(
            (byte)(ambient.X * 255f), (byte)(ambient.Y * 255f), (byte)(ambient.Z * 255f), 255);

        var sprites = new List<Sprite>(_sceneState.ActivePawnCount);
        foreach (PawnSpriteEntry entry in _sceneState.EnumerateActiveSprites())
        {
            sprites.Add(new Sprite(
                Texture: _atlasTexture,
                Region: entry.Region,
                Transform: new SpriteTransform(
                    Position: entry.Position,
                    Scale: entry.Scale,
                    Rotation: 0f,
                    TintRgba: ambientTint)));
        }

        _commandBuffer!.Reset();
        _commandBuffer.Begin(VkCommandBufferUsageFlagsPublic.OneTimeSubmit);
        _runtime.RecordSpritesFrame(
            _commandBuffer, (int)imageIndex, sprites, _runtime.Camera,
            clearColor: new Vector4(
                BaseClearColor.X * ambient.X,
                BaseClearColor.Y * ambient.Y,
                BaseClearColor.Z * ambient.Z,
                BaseClearColor.W));
        _runtime.FrameCapture?.Record(_commandBuffer, (int)imageIndex);
        _commandBuffer.End();

        IntPtr renderFinishedHandle = _renderFinished![imageIndex].Handle;
        _commandBuffer.SubmitTo(
            _runtime.VulkanDevice.GraphicsQueue,
            waitSemaphore: _imageAvailable.Handle,
            waitStage: VkPipelineStageFlagsPublic.ColorAttachmentOutput,
            signalSemaphore: renderFinishedHandle,
            fence: _frameFence!);

        bool presentOutOfDate = _runtime.Swapchain.Present(
            _runtime.VulkanDevice.GraphicsQueue, renderFinishedHandle, imageIndex);

        // Whatever present reported, the submission above was made and will signal the fence, so the
        // wait comes before any recreation.
        _frameFence!.Wait();
        _frameFence.Reset();

        if (presentOutOfDate)
        {
            // A picture asked for is not collected: it would show a frame that may not have been shown.
            RecreateSwapchain();
            return;
        }
        _runtime.FrameCapture?.Collect();
    }

    // Everything sized by the swapchain follows it here: the framebuffers by its views, the semaphores
    // by its image count, the camera by its extent.
    private void RecreateSwapchain()
    {
        // A closing window may have lost its surface already, and then every surface query fails.
        if (!_runtime.Window.IsOpen)
        {
            return;
        }

        _runtime.VulkanDevice.WaitIdle();
        _runtime.Swapchain.Recreate((uint)_runtime.Window.Width, (uint)_runtime.Window.Height);
        _runtime.RecreateFramebuffersForSwapchain();
        _renderFinished!.Resize(_runtime.Swapchain.ImageCount);
        FitCameraToSwapchain();
    }

    private void FitCameraToSwapchain()
    {
        var viewport = new Vector2(_runtime.Swapchain.Width, _runtime.Swapchain.Height);
        _runtime.Camera.ViewportSize = viewport;
        _runtime.Camera.Zoom = MathF.Min(viewport.X / MapWorldSize.X, viewport.Y / MapWorldSize.Y);
    }

    public void Shutdown()
    {
        if (_disposed) return;

        // Not gated on _initialized: an Initialize that threw part way leaves objects to release.
        _runtime.VulkanDevice.WaitIdleForTeardown();
        _renderFinished?.Dispose();
        _frameFence?.Dispose();
        _imageAvailable?.Dispose();
        _commandBuffer?.Dispose();
        _disposed = true;
    }

    public bool IsRunning => !_disposed && _runtime.Window.IsOpen;

    public void Dispose() => Shutdown();
}
