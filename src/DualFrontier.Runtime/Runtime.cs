using System.Numerics;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Backdrop;
using DualFrontier.Runtime.Compute;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Ui;
using DualFrontier.Runtime.Window;

namespace DualFrontier.Runtime;

/// <summary>
/// The composed Vulkan substrate: a window, the device, the swapchain, the sprite path and field
/// compute. It owns everything it exposes, and <see cref="Dispose"/> releases it in reverse order.
/// </summary>
public sealed class Runtime : IDisposable
{
    // One frame's sprites, all atlases together. Every ring slot reserves room for this many, one slot
    // per swapchain image, out of the allocator's fixed block.
    private const int MaxSpritesPerFrame = 65_536;

    public IWindow Window { get; private set; } = null!;
    public VulkanInstance VulkanInstance { get; private set; } = null!;
    public VulkanDevice VulkanDevice { get; private set; } = null!;
    public ValidationLayer? ValidationLayer { get; private set; }
    public InputEventQueue InputQueue { get; private set; } = null!;

    public VulkanSurface Surface { get; private set; } = null!;
    public VulkanSwapchain Swapchain { get; private set; } = null!;
    /// <summary>Null unless <see cref="RuntimeOptions.EnableFrameCapture"/> asked for it.</summary>
    public FrameCapture? FrameCapture { get; private set; }
    public VulkanRenderPass RenderPass { get; private set; } = null!;
    public IReadOnlyList<VulkanFramebuffer> Framebuffers => _framebuffers;
    public VulkanCommandPool GraphicsCommandPool { get; private set; } = null!;
    public VulkanCommandPool ComputeCommandPool { get; private set; } = null!;
    public MemoryAllocator MemoryAllocator { get; private set; } = null!;
    public ComputePipelineRegistry ComputePipelines { get; private set; } = null!;

    public AssetManager AssetManager { get; private set; } = null!;
    public VulkanSampler DefaultSampler { get; private set; } = null!;
    public TextureUploader TextureUploader { get; private set; } = null!;
    public VulkanShaderModule SpriteVertexShader { get; private set; } = null!;
    public VulkanShaderModule SpriteFragmentShader { get; private set; } = null!;
    public SpriteDescriptorSetLayout SpriteDescriptorSetLayout { get; private set; } = null!;
    public VulkanPipelineLayout SpritePipelineLayout { get; private set; } = null!;
    public VulkanSpritePipeline SpritePipeline { get; private set; } = null!;
    public SpriteRenderer SpriteRenderer { get; private set; } = null!;

    /// <summary>Draws views over the sprites; the graphics card holds nothing for it before the first.</summary>
    public UiRenderer Ui { get; private set; } = null!;

    public Camera2D Camera { get; private set; } = null!;

    private readonly List<VulkanFramebuffer> _framebuffers = new();
    private byte[]? _v1DiffusionSpirvCache;
    private bool _disposed;

    private Runtime()
    {
    }

    /// <summary>
    /// Opens the window and builds the substrate. On failure it disposes what it had built, after a caller
    /// that catches the exception has seen it in a filter.
    /// </summary>
    /// <exception cref="CannotStartException">
    /// The computer lacks a display, a system library, a Vulkan driver or a fit device, or the folder of the
    /// game lacks its assets.
    /// </exception>
    public static Runtime Create(RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var runtime = new Runtime();
        bool built = false;
        try
        {
            runtime.InputQueue = new InputEventQueue();
            runtime.Window = global::DualFrontier.Runtime.Window.PlatformWindow.Create(
                options.Window, runtime.InputQueue);
            runtime.VulkanInstance = new VulkanInstance(options.EnableValidationLayer);

            if (options.EnableValidationLayer)
            {
                runtime.ValidationLayer = new ValidationLayer(runtime.VulkanInstance);
            }

            runtime.VulkanDevice = new VulkanDevice(runtime.VulkanInstance);
            runtime.VulkanDevice.Log = options.Log ?? runtime.VulkanDevice.Log;

            // К-L19: refuse the device before anything is built on it.
            HardwareCapabilityCheck.Verify(runtime.VulkanDevice);

            runtime.Surface = new VulkanSurface(runtime.VulkanInstance, runtime.Window);

            // Only now, because the graphics family was chosen before the surface existed.
            VkResult presentSupportResult = VkApi.vkGetPhysicalDeviceSurfaceSupportKHR(
                runtime.VulkanDevice.PhysicalDevice,
                runtime.VulkanDevice.GraphicsQueueFamilyIndex,
                runtime.Surface.Handle,
                out uint graphicsFamilyPresentSupport);
            HardwareCapabilityCheck.VerifyPresentSupport(
                presentSupportResult, graphicsFamilyPresentSupport, runtime.VulkanDevice.GraphicsQueueFamilyIndex);

            runtime.Swapchain = new VulkanSwapchain(
                runtime.VulkanDevice, runtime.Surface,
                (uint)options.Window.Width, (uint)options.Window.Height,
                readable: options.EnableFrameCapture);
            if (options.EnableFrameCapture)
            {
                runtime.FrameCapture = new FrameCapture(runtime.VulkanDevice, runtime.Swapchain);
            }
            runtime.RenderPass = new VulkanRenderPass(runtime.VulkanDevice, runtime.Swapchain.Format);
            foreach (SwapchainImage img in runtime.Swapchain.Images)
            {
                runtime._framebuffers.Add(new VulkanFramebuffer(
                    runtime.VulkanDevice, runtime.RenderPass, img.ImageViewHandle,
                    runtime.Swapchain.Width, runtime.Swapchain.Height));
            }
            runtime.GraphicsCommandPool = new VulkanCommandPool(
                runtime.VulkanDevice, runtime.VulkanDevice.GraphicsQueueFamilyIndex);
            runtime.ComputeCommandPool = new VulkanCommandPool(
                runtime.VulkanDevice, runtime.VulkanDevice.AsyncComputeQueueFamilyIndex!.Value);
            runtime.MemoryAllocator = new MemoryAllocator(runtime.VulkanDevice);
            runtime.ComputePipelines = new ComputePipelineRegistry(runtime.VulkanDevice);

            runtime.AssetManager = new AssetManager(options.AssetsDirectory, options.AssetSearchStart);
            runtime.DefaultSampler = new VulkanSampler(runtime.VulkanDevice);
            runtime.TextureUploader = new TextureUploader(
                runtime.VulkanDevice, runtime.MemoryAllocator, runtime.GraphicsCommandPool);

            string spriteVertPath = Path.Combine(runtime.AssetManager.RootDirectory, "shaders", "sprite.vert.spv");
            string spriteFragPath = Path.Combine(runtime.AssetManager.RootDirectory, "shaders", "sprite.frag.spv");
            runtime.SpriteVertexShader = VulkanShaderModule.LoadFromFile(runtime.VulkanDevice, spriteVertPath);
            runtime.SpriteFragmentShader = VulkanShaderModule.LoadFromFile(runtime.VulkanDevice, spriteFragPath);

            runtime.SpriteDescriptorSetLayout = new SpriteDescriptorSetLayout(runtime.VulkanDevice);
            var pushConstantRange = new VkPushConstantRangePublic(
                StageFlags: VkShaderStageFlagsPublic.Vertex,
                Offset: 0,
                Size: 64);
            runtime.SpritePipelineLayout = new VulkanPipelineLayout(
                runtime.VulkanDevice,
                descriptorSetLayouts: new[] { runtime.SpriteDescriptorSetLayout.Handle },
                pushConstantRanges: new[] { pushConstantRange });
            runtime.SpritePipeline = new VulkanSpritePipeline(
                runtime.VulkanDevice,
                runtime.RenderPass,
                runtime.SpriteVertexShader,
                runtime.SpriteFragmentShader,
                runtime.SpriteDescriptorSetLayout,
                runtime.SpritePipelineLayout);

            runtime.SpriteRenderer = new SpriteRenderer(
                runtime.VulkanDevice,
                runtime.MemoryAllocator,
                runtime.SpritePipeline,
                runtime.Swapchain.Images.Count,
                MaxSpritesPerFrame);
            runtime.Ui = new UiRenderer(
                runtime.VulkanDevice,
                runtime.MemoryAllocator,
                runtime.TextureUploader,
                runtime.RenderPass,
                runtime.Swapchain.Format,
                runtime.SpriteDescriptorSetLayout,
                runtime.AssetManager.RootDirectory);

            runtime.Camera = new Camera2D
            {
                Position = Vector2.Zero,
                Zoom = 1.0f,
                Rotation = 0f,
                ViewportSize = new Vector2(options.Window.Width, options.Window.Height),
            };

            built = true;
            return runtime;
        }
        finally
        {
            // Not a catch: that would release before the caller can say why, and a release that hangs or
            // ends the process would take the reason with it.
            if (!built)
            {
                runtime.Dispose();
            }
        }
    }

    /// <summary>
    /// Rebuilds the framebuffers over the current swapchain images. Every
    /// <see cref="VulkanSwapchain.Recreate"/> must be followed by this call before the next frame is
    /// recorded: the old framebuffers name image views that call destroyed, and the driver reads them
    /// without a check. The device must be idle. A failure to build leaves the old list in place
    /// (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 2.5, swapchain recreation).
    /// </summary>
    public void RecreateFramebuffersForSwapchain()
    {
        VulkanFramebuffer[] prepared = PrepareBeforeReclaim.Build(
            Swapchain.Images,
            build: img => new VulkanFramebuffer(
                VulkanDevice, RenderPass, img.ImageViewHandle, Swapchain.Width, Swapchain.Height),
            reclaim: fb => fb.Dispose());

        VulkanFramebuffer[] old = _framebuffers.ToArray();
        _framebuffers.Clear();
        _framebuffers.AddRange(prepared);

        foreach (VulkanFramebuffer fb in old)
        {
            fb.Dispose();
        }
    }

    /// <summary>Records a frame of one sprite under an explicit matrix.</summary>
    public unsafe void RecordSpriteFrame(
        VulkanCommandBuffer commandBuffer,
        int imageIndex,
        Sprite.Sprite sprite,
        Matrix4x4 mvp,
        Vector4 clearColor)
    {
        RecordSpritesFrame(commandBuffer, imageIndex, new[] { sprite }, mvp, clearColor);
    }

    /// <summary>
    /// Begins the render pass of a swapchain image and clears it, for a caller that drives
    /// <see cref="SpriteRenderer"/> itself, as one batch, and then calls
    /// <see cref="EndSpriteRenderPass"/>.
    /// </summary>
    public unsafe void BeginRenderPassForSprites(
        VulkanCommandBuffer commandBuffer,
        int imageIndex,
        Vector4 clearColor)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        if ((uint)imageIndex >= _framebuffers.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(imageIndex));
        }

        VulkanFramebuffer framebuffer = _framebuffers[imageIndex];

        VkClearValue clearValue = default;
        clearValue.color.float32[0] = clearColor.X;
        clearValue.color.float32[1] = clearColor.Y;
        clearValue.color.float32[2] = clearColor.Z;
        clearValue.color.float32[3] = clearColor.W;

        var renderPassBegin = new VkRenderPassBeginInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO,
            pNext = IntPtr.Zero,
            renderPass = RenderPass.Handle,
            framebuffer = framebuffer.Handle,
            renderArea = new VkRect2D
            {
                offsetX = 0, offsetY = 0,
                width = framebuffer.Width, height = framebuffer.Height,
            },
            clearValueCount = 1,
            _padBeforePtr = 0,
            pClearValues = &clearValue,
        };
        VkApi.vkCmdBeginRenderPass(commandBuffer.Handle, in renderPassBegin, VkSubpassContents.VK_SUBPASS_CONTENTS_INLINE);

        VkViewport viewport = new()
        {
            x = 0, y = 0,
            width = framebuffer.Width, height = framebuffer.Height,
            minDepth = 0.0f, maxDepth = 1.0f,
        };
        VkApi.vkCmdSetViewport(commandBuffer.Handle, 0, 1, &viewport);

        VkRect2D scissor = new()
        {
            offsetX = 0, offsetY = 0,
            width = framebuffer.Width, height = framebuffer.Height,
        };
        VkApi.vkCmdSetScissor(commandBuffer.Handle, 0, 1, &scissor);
    }

    /// <summary>Ends the render pass <see cref="BeginRenderPassForSprites"/> began.</summary>
    public void EndSpriteRenderPass(VulkanCommandBuffer commandBuffer)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        VkApi.vkCmdEndRenderPass(commandBuffer.Handle);
    }

    /// <summary>
    /// Records a whole frame, render pass included: the sprites as seen by <paramref name="camera"/>, and over
    /// them the view, when there is one. A backdrop lies behind them all.
    /// </summary>
    public unsafe void RecordSpritesFrame(
        VulkanCommandBuffer commandBuffer,
        int imageIndex,
        IEnumerable<Sprite.Sprite> sprites,
        Camera2D camera,
        Vector4 clearColor,
        IUiView? view = null,
        PlanetBackdrop? backdrop = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        RecordSpritesFrame(commandBuffer, imageIndex, sprites, camera.ViewProjectionMatrix, clearColor, view, backdrop);
    }

    /// <summary>
    /// Records a whole frame, render pass included, under an explicit matrix. Submit the command
    /// buffer, and wait its fence, before recording another frame: an unsubmitted frame on the same
    /// image makes the next one throw, and an unfinished one is not detected
    /// (<see cref="VertexBufferRing"/>). A frame without a view lets go of the one drawn last.
    /// </summary>
    public unsafe void RecordSpritesFrame(
        VulkanCommandBuffer commandBuffer,
        int imageIndex,
        IEnumerable<Sprite.Sprite> sprites,
        Matrix4x4 mvp,
        Vector4 clearColor,
        IUiView? view = null,
        PlanetBackdrop? backdrop = null)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        ArgumentNullException.ThrowIfNull(sprites);
        if ((uint)imageIndex >= _framebuffers.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(imageIndex));
        }

        VulkanFramebuffer framebuffer = _framebuffers[imageIndex];

        // Before the pass begins: the backdrop has a pass of its own, and passes do not nest.
        backdrop?.Prepare(commandBuffer, framebuffer.Width, framebuffer.Height);

        VkClearValue clearValue = default;
        clearValue.color.float32[0] = clearColor.X;
        clearValue.color.float32[1] = clearColor.Y;
        clearValue.color.float32[2] = clearColor.Z;
        clearValue.color.float32[3] = clearColor.W;

        var renderPassBegin = new VkRenderPassBeginInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO,
            pNext = IntPtr.Zero,
            renderPass = RenderPass.Handle,
            framebuffer = framebuffer.Handle,
            renderArea = new VkRect2D
            {
                offsetX = 0, offsetY = 0,
                width = framebuffer.Width, height = framebuffer.Height,
            },
            clearValueCount = 1,
            _padBeforePtr = 0,
            pClearValues = &clearValue,
        };
        VkApi.vkCmdBeginRenderPass(commandBuffer.Handle, in renderPassBegin, VkSubpassContents.VK_SUBPASS_CONTENTS_INLINE);

        VkViewport viewport = new()
        {
            x = 0, y = 0,
            width = framebuffer.Width, height = framebuffer.Height,
            minDepth = 0.0f, maxDepth = 1.0f,
        };
        VkApi.vkCmdSetViewport(commandBuffer.Handle, 0, 1, &viewport);

        VkRect2D scissor = new()
        {
            offsetX = 0, offsetY = 0,
            width = framebuffer.Width, height = framebuffer.Height,
        };
        VkApi.vkCmdSetScissor(commandBuffer.Handle, 0, 1, &scissor);

        backdrop?.Record(commandBuffer, framebuffer.Width, framebuffer.Height);

        SpriteRenderer.BeginFrame((uint)imageIndex);
        foreach (var sprite in sprites)
        {
            SpriteRenderer.Submit(sprite);
        }
        SpriteRenderer.EndFrame(commandBuffer, mvp);

        // In this pass and not in one of its own, which would clear the sprites.
        if (view is not null)
        {
            Ui.Record(commandBuffer, view, framebuffer.Width, framebuffer.Height);
        }
        else
        {
            Ui.Forget();
        }

        VkApi.vkCmdEndRenderPass(commandBuffer.Handle);
    }

    /// <summary>
    /// Makes the planet that a frame can have behind its sprites. It is the caller's, who disposes it before this
    /// runtime and with the device idle. Make one and keep it, also over a recreated swapchain: the allocator gives
    /// no memory back.
    /// </summary>
    /// <exception cref="CannotStartException">A shader is missing or damaged.</exception>
    public PlanetBackdrop CreatePlanetBackdrop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new PlanetBackdrop(
            VulkanDevice, MemoryAllocator, RenderPass, Swapchain.Format, SpriteDescriptorSetLayout,
            AssetManager.RootDirectory);
    }

    /// <summary>
    /// Attaches a world to this device so that its fields can run compute pipelines. The world stays
    /// the caller's and must be disposed before the runtime: it releases its pipelines through this
    /// device.
    /// </summary>
    public FieldStorageBinding CreateFieldStorageBinding(NativeWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var binding = new FieldStorageBinding(world);
        if (!binding.Attach(VulkanInstance, VulkanDevice))
        {
            throw new InvalidOperationException(
                "FieldStorageBinding.Attach failed: the NativeWorld could not bind to the Vulkan device.");
        }
        return binding;
    }

    /// <summary>
    /// Registers a diffusion pipeline with the world of <paramref name="binding"/>. The shader file is
    /// read once and reused.
    /// </summary>
    /// <param name="binding">From <see cref="CreateFieldStorageBinding"/>.</param>
    /// <param name="pipelineName">Chosen by the caller; unique within the world.</param>
    public V1DiffusionPipeline CreateV1DiffusionPipeline(FieldStorageBinding binding, string pipelineName)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrEmpty(pipelineName);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_v1DiffusionSpirvCache is null)
        {
            string spirvPath = Path.Combine(AssetManager.RootDirectory, "shaders", "diffusion.comp.spv");
            if (!File.Exists(spirvPath))
            {
                throw new FileNotFoundException(
                    $"Diffusion shader not found at '{spirvPath}'. The compiled shader is committed " +
                    "under the asset root, and a build regenerates it.", spirvPath);
            }
            _v1DiffusionSpirvCache = File.ReadAllBytes(spirvPath);
        }

        return new V1DiffusionPipeline(binding, pipelineName, _v1DiffusionSpirvCache);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        VulkanDevice?.WaitIdleForTeardown();

        Ui?.Dispose();
        SpriteRenderer?.Dispose();
        SpritePipeline?.Dispose();
        SpritePipelineLayout?.Dispose();
        SpriteDescriptorSetLayout?.Dispose();
        SpriteFragmentShader?.Dispose();
        SpriteVertexShader?.Dispose();
        TextureUploader?.Dispose();
        DefaultSampler?.Dispose();
        AssetManager?.Dispose();

        ComputePipelines?.Dispose();
        MemoryAllocator?.Dispose();
        ComputeCommandPool?.Dispose();
        GraphicsCommandPool?.Dispose();
        foreach (VulkanFramebuffer fb in _framebuffers)
        {
            fb.Dispose();
        }
        _framebuffers.Clear();
        RenderPass?.Dispose();
        FrameCapture?.Dispose();
        Swapchain?.Dispose();
        Surface?.Dispose();

        VulkanDevice?.Dispose();
        ValidationLayer?.Dispose();
        VulkanInstance?.Dispose();
        Window?.Dispose();
        _disposed = true;
    }
}
