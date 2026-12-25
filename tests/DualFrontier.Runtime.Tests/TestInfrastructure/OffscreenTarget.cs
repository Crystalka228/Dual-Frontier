using System.Runtime.InteropServices;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// An off-screen image that the real pipelines draw to and that is read back, so a test can assert what the GPU
/// drew. Needs a Vulkan device and no window.
/// </summary>
internal sealed unsafe class OffscreenTarget : IDisposable
{
    private const uint SubpassExternal = ~0u;

    private readonly uint _width;
    private readonly uint _height;
    private readonly VkFormatPublic _format;
    private readonly VulkanInstance _instance;
    private readonly ValidationLayer? _validation;
    private readonly VulkanCommandPool _commandPool;
    private readonly VulkanImage _image;
    private readonly VulkanFramebuffer _framebuffer;
    private readonly ImageReadback _readback;
    private IntPtr _readableRenderPass;

    public OffscreenTarget(uint width, uint height, VkFormatPublic format, bool enableValidation = false)
    {
        _width = width;
        _height = height;
        _format = format;
        _instance = new VulkanInstance(enableValidation);
        _validation = enableValidation ? new ValidationLayer(_instance) : null;
        Device = new VulkanDevice(_instance);
        Allocator = new MemoryAllocator(Device);
        _commandPool = new VulkanCommandPool(Device, Device.GraphicsQueueFamilyIndex);
        Uploader = new TextureUploader(Device, Allocator, _commandPool);
        RenderPass = new VulkanRenderPass(Device, format);
        _image = new VulkanImage(
            Device, Allocator, width, height, format,
            VkImageUsageFlagsPublic.ColorAttachment | VkImageUsageFlagsPublic.TransferSrc,
            VkMemoryPropertyFlagsPublic.DeviceLocal);
        _framebuffer = new VulkanFramebuffer(Device, RenderPass, _image.ViewHandle, width, height);
        _readback = new ImageReadback(Device);
        CreateReadableRenderPass();
    }

    public VulkanDevice Device { get; }
    public MemoryAllocator Allocator { get; }
    public TextureUploader Uploader { get; }

    /// <summary>What a pipeline for this target is built against.</summary>
    public VulkanRenderPass RenderPass { get; }

    /// <summary>Null unless the target was built with validation.</summary>
    public ValidationLog? Log => _validation?.Log;

    /// <summary>
    /// Runs <paramref name="record"/> inside a render pass over a black image and returns the pixels, row by row,
    /// as opaque 0xAABBGGRR.
    /// </summary>
    /// <param name="record">Records into the pass.</param>
    /// <param name="before">Records before the pass begins, for what has a pass of its own.</param>
    public uint[] Draw(Action<VulkanCommandBuffer> record, Action<VulkanCommandBuffer>? before = null)
    {
        using VulkanCommandBuffer commands = _commandPool.AllocateBuffer();
        using var fence = new VulkanFence(Device);

        commands.Begin();
        before?.Invoke(commands);
        BeginRenderPass(commands);
        record(commands);
        VkApi.vkCmdEndRenderPass(commands.Handle);
        _readback.Record(
            commands, _image.Handle, VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, _format, _width, _height);
        commands.End();
        commands.SubmitTo(Device.GraphicsQueue, fence: fence);
        fence.Wait();

        return MemoryMarshal.Cast<byte, uint>(_readback.Read()).ToArray();
    }

    public void Dispose()
    {
        Device.WaitIdle();
        VkApi.vkDestroyRenderPass(Device.Handle, _readableRenderPass, IntPtr.Zero);
        _readback.Dispose();
        _framebuffer.Dispose();
        _image.Dispose();
        RenderPass.Dispose();
        Uploader.Dispose();
        _commandPool.Dispose();
        Allocator.Dispose();
        Device.Dispose();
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
            format = (VkFormat)(int)_format,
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
            Device.Handle, in createInfo, IntPtr.Zero, out _readableRenderPass);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkCreateRenderPass failed: {result}");
        }
    }

    private void BeginRenderPass(VulkanCommandBuffer commands)
    {
        VkClearValue clear = default;
        clear.color.float32[3] = 1f;
        var area = new VkRect2D { width = _width, height = _height };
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
        var viewport = new VkViewport { width = _width, height = _height, maxDepth = 1f };
        VkApi.vkCmdSetViewport(commands.Handle, 0, 1, &viewport);
        VkApi.vkCmdSetScissor(commands.Handle, 0, 1, &area);
    }
}
