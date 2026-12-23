using System.Numerics;
using System.Runtime.InteropServices;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// Draws sprites through the real pipeline into an off-screen image and reads the pixels back, so
/// a test can assert what the GPU drew. Needs a Vulkan device and no window.
/// </summary>
internal sealed unsafe class OffscreenSpriteTarget : IDisposable
{
    public const int Size = 64;

    private const VkFormatPublic Format = VkFormatPublic.R8G8B8A8_UNorm;
    private const VkPipelineStageFlags HostStage = (VkPipelineStageFlags)0x4000;
    private const uint HostReadAccess = 0x2000;
    private const uint SubpassExternal = ~0u;

    private readonly VulkanInstance _instance;
    private readonly ValidationLayer? _validation;
    private readonly VulkanDevice _device;
    private readonly MemoryAllocator _allocator;
    private readonly VulkanCommandPool _commandPool;
    private readonly TextureUploader _uploader;
    private readonly VulkanRenderPass _renderPass;
    private readonly VulkanShaderModule _vertexShader;
    private readonly VulkanShaderModule _fragmentShader;
    private readonly SpriteDescriptorSetLayout _descriptorSetLayout;
    private readonly VulkanPipelineLayout _pipelineLayout;
    private readonly VulkanSpritePipeline _pipeline;
    private readonly VulkanImage _image;
    private readonly VulkanFramebuffer _framebuffer;
    private readonly VulkanBuffer _readback;
    private readonly delegate* unmanaged<IntPtr, IntPtr, VkImageLayout, IntPtr, uint, VkBufferImageCopy*, void>
        _copyImageToBuffer;
    private readonly List<SpriteTexture> _textures = new();
    private IntPtr _readableRenderPass;

    public OffscreenSpriteTarget(bool enableValidation = false)
    {
        _instance = new VulkanInstance(enableValidation);
        _validation = enableValidation ? new ValidationLayer(_instance) : null;
        _device = new VulkanDevice(_instance);
        _allocator = new MemoryAllocator(_device);
        _commandPool = new VulkanCommandPool(_device, _device.GraphicsQueueFamilyIndex);
        _uploader = new TextureUploader(_device, _allocator, _commandPool);
        _renderPass = new VulkanRenderPass(_device, Format);
        _vertexShader = VulkanShaderModule.LoadFromFile(_device, FindShaderPath("sprite.vert.spv"));
        _fragmentShader = VulkanShaderModule.LoadFromFile(_device, FindShaderPath("sprite.frag.spv"));
        _descriptorSetLayout = new SpriteDescriptorSetLayout(_device);
        _pipelineLayout = new VulkanPipelineLayout(
            _device,
            descriptorSetLayouts: new[] { _descriptorSetLayout.Handle },
            pushConstantRanges: new[] { new VkPushConstantRangePublic(VkShaderStageFlagsPublic.Vertex, 0, 64) });
        _pipeline = new VulkanSpritePipeline(
            _device, _renderPass, _vertexShader, _fragmentShader, _descriptorSetLayout, _pipelineLayout);
        _image = new VulkanImage(
            _device, _allocator, Size, Size, Format,
            VkImageUsageFlagsPublic.ColorAttachment | VkImageUsageFlagsPublic.TransferSrc,
            VkMemoryPropertyFlagsPublic.DeviceLocal);
        _framebuffer = new VulkanFramebuffer(_device, _renderPass, _image.ViewHandle, Size, Size);
        _readback = new VulkanBuffer(
            _device, _allocator, Size * Size * sizeof(uint),
            VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            VkBufferUsageFlagsPublic.TransferDst);
        _copyImageToBuffer =
            (delegate* unmanaged<IntPtr, IntPtr, VkImageLayout, IntPtr, uint, VkBufferImageCopy*, void>)
            VkApi.vkGetInstanceProcAddr(_instance.Handle, "vkCmdCopyImageToBuffer");
        CreateReadableRenderPass();
    }

    public VulkanDevice Device => _device;
    public VulkanSpritePipeline Pipeline => _pipeline;

    /// <summary>Null unless the target was built with validation.</summary>
    public ValidationLog? Log => _validation?.Log;

    public SpriteRenderer CreateRenderer(int maxSpritesPerFrame)
        => new(_device, _allocator, _pipeline, swapchainImageCount: 1, maxSpritesPerFrame);

    /// <summary>A texture of one opaque texel; the target owns it.</summary>
    public SpriteTexture CreateTexture(byte r, byte g, byte b)
    {
        VulkanImage image = VulkanImage.CreateFromPngImage(
            _device, _allocator, _uploader, new PngImage(1, 1, new byte[] { r, g, b, 255 }));
        var texture = new SpriteTexture(image, new VulkanSampler(_device));
        _textures.Add(texture);
        return texture;
    }

    /// <summary>
    /// Draws one batch over a black background and returns the pixels, row by row, as 0xAABBGGRR.
    /// Sprite positions are clip-space coordinates.
    /// </summary>
    public uint[] Draw(SpriteRenderer renderer, IReadOnlyList<global::DualFrontier.Runtime.Sprite.Sprite> sprites)
    {
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();
        using var fence = new VulkanFence(_device);

        commands.Begin();
        BeginRenderPass(commands);
        renderer.BeginFrame(0);
        foreach (global::DualFrontier.Runtime.Sprite.Sprite sprite in sprites)
        {
            renderer.Submit(sprite);
        }
        renderer.EndFrame(commands, Matrix4x4.Identity);
        VkApi.vkCmdEndRenderPass(commands.Handle);
        CopyToReadback(commands);
        commands.End();
        commands.SubmitTo(_device.GraphicsQueue, fence: fence);
        fence.Wait();

        return ReadPixels();
    }

    /// <summary>The pixel under a clip-space position.</summary>
    public static uint PixelAt(uint[] pixels, Vector2 clipPosition)
    {
        int x = (int)((clipPosition.X + 1f) * 0.5f * Size);
        int y = (int)((clipPosition.Y + 1f) * 0.5f * Size);
        return pixels[y * Size + x];
    }

    public void Dispose()
    {
        _device.WaitIdle();
        foreach (SpriteTexture texture in _textures)
        {
            texture.Dispose();
        }
        VkApi.vkDestroyRenderPass(_device.Handle, _readableRenderPass, IntPtr.Zero);
        _readback.Dispose();
        _framebuffer.Dispose();
        _image.Dispose();
        _pipeline.Dispose();
        _pipelineLayout.Dispose();
        _descriptorSetLayout.Dispose();
        _fragmentShader.Dispose();
        _vertexShader.Dispose();
        _renderPass.Dispose();
        _uploader.Dispose();
        _commandPool.Dispose();
        _allocator.Dispose();
        _device.Dispose();
        _validation?.Dispose();
        _instance.Dispose();
    }

    // The runtime's render pass leaves the image in the present layout, which only a swapchain
    // image may use. Render-pass compatibility ignores layouts, so the pipeline and framebuffer
    // built against that pass also work with this one, which ends ready to be copied.
    private void CreateReadableRenderPass()
    {
        var color = new VkAttachmentDescription
        {
            format = (VkFormat)(int)Format,
            samples = VkSampleCountFlagBits.VK_SAMPLE_COUNT_1_BIT,
            loadOp = VkAttachmentLoadOp.VK_ATTACHMENT_LOAD_OP_CLEAR,
            storeOp = VkAttachmentStoreOp.VK_ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp = VkAttachmentLoadOp.VK_ATTACHMENT_LOAD_OP_DONT_CARE,
            stencilStoreOp = VkAttachmentStoreOp.VK_ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = VkImageLayout.VK_IMAGE_LAYOUT_UNDEFINED,
            finalLayout = VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
        };
        var colorRef = new VkAttachmentReference
        {
            attachment = 0,
            layout = VkImageLayout.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL,
        };
        var subpass = new VkSubpassDescription
        {
            pipelineBindPoint = VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS,
            colorAttachmentCount = 1,
            pColorAttachments = &colorRef,
        };
        // Compatibility does cover the subpass dependency, so it repeats the runtime's.
        var dependency = new VkSubpassDependency
        {
            srcSubpass = SubpassExternal,
            dstSubpass = 0,
            srcStageMask = VkPipelineStageFlags.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
            dstStageMask = VkPipelineStageFlags.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
            srcAccessMask = 0,
            dstAccessMask = VkAccessFlags.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT,
        };
        var createInfo = new VkRenderPassCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO,
            attachmentCount = 1,
            pAttachments = &color,
            subpassCount = 1,
            pSubpasses = &subpass,
            dependencyCount = 1,
            pDependencies = &dependency,
        };
        VkResult result = VkApi.vkCreateRenderPass(
            _device.Handle, in createInfo, IntPtr.Zero, out _readableRenderPass);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkCreateRenderPass failed: {result}");
        }
    }

    private void BeginRenderPass(VulkanCommandBuffer commands)
    {
        VkClearValue clear = default;
        clear.color.float32[3] = 1f;
        var area = new VkRect2D { width = Size, height = Size };
        var begin = new VkRenderPassBeginInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO,
            renderPass = _readableRenderPass,
            framebuffer = _framebuffer.Handle,
            renderArea = area,
            clearValueCount = 1,
            pClearValues = &clear,
        };
        VkApi.vkCmdBeginRenderPass(commands.Handle, in begin, VkSubpassContents.VK_SUBPASS_CONTENTS_INLINE);
        var viewport = new VkViewport { width = Size, height = Size, maxDepth = 1f };
        VkApi.vkCmdSetViewport(commands.Handle, 0, 1, &viewport);
        VkApi.vkCmdSetScissor(commands.Handle, 0, 1, &area);
    }

    private void CopyToReadback(VulkanCommandBuffer commands)
    {
        var rendered = new MemoryBarrier
        {
            SType = MemoryBarrier.StructureType,
            SrcAccess = (uint)VkAccessFlags.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT,
            DstAccess = (uint)VkAccessFlags.VK_ACCESS_TRANSFER_READ_BIT,
        };
        Barrier(
            commands, &rendered,
            VkPipelineStageFlags.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
            VkPipelineStageFlags.VK_PIPELINE_STAGE_TRANSFER_BIT);

        var region = new VkBufferImageCopy
        {
            imageSubresource = new VkImageSubresourceLayers
            {
                aspectMask = VkImageAspectFlags.VK_IMAGE_ASPECT_COLOR_BIT,
                layerCount = 1,
            },
            imageExtent = new VkExtent3D { width = Size, height = Size, depth = 1 },
        };
        _copyImageToBuffer(
            commands.Handle, _image.Handle, VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
            _readback.Handle, 1, &region);

        var copied = new MemoryBarrier
        {
            SType = MemoryBarrier.StructureType,
            SrcAccess = (uint)VkAccessFlags.VK_ACCESS_TRANSFER_WRITE_BIT,
            DstAccess = HostReadAccess,
        };
        Barrier(commands, &copied, VkPipelineStageFlags.VK_PIPELINE_STAGE_TRANSFER_BIT, HostStage);
    }

    private static void Barrier(
        VulkanCommandBuffer commands,
        MemoryBarrier* barrier,
        VkPipelineStageFlags source,
        VkPipelineStageFlags destination)
        => VkApi.vkCmdPipelineBarrier(
            commands.Handle,
            srcStageMask: source,
            dstStageMask: destination,
            dependencyFlags: 0,
            memoryBarrierCount: 1, pMemoryBarriers: (IntPtr)barrier,
            bufferMemoryBarrierCount: 0, pBufferMemoryBarriers: IntPtr.Zero,
            imageMemoryBarrierCount: 0, pImageMemoryBarriers: null);

    private uint[] ReadPixels()
    {
        VkResult result = VkApi.vkMapMemory(
            _device.Handle, _readback.Allocation.DeviceMemory, _readback.Allocation.Offset,
            _readback.Size, 0, out IntPtr mapped);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkMapMemory failed: {result}");
        }
        uint[] pixels = new ReadOnlySpan<uint>((void*)mapped, Size * Size).ToArray();
        VkApi.vkUnmapMemory(_device.Handle, _readback.Allocation.DeviceMemory);
        return pixels;
    }

    private static string FindShaderPath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DualFrontier.sln")))
        {
            dir = dir.Parent;
        }
        return dir is null
            ? throw new InvalidOperationException("Could not locate DualFrontier.sln from test base dir.")
            : Path.Combine(dir.FullName, "assets", "shaders", name);
    }

    /// <summary>VkMemoryBarrier; the runtime itself has no use for one.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBarrier
    {
        public const uint StructureType = 46;

        public uint SType;
        public IntPtr PNext;
        public uint SrcAccess;
        public uint DstAccess;
    }
}
