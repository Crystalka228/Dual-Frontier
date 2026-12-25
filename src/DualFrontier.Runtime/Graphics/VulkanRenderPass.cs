using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// A render pass of one colour attachment, cleared at its beginning, without depth. The image comes in with no
/// content and leaves the pass ready for its reader: the display, or a shader.
/// </summary>
public sealed class VulkanRenderPass : IDisposable
{
    private readonly IntPtr _device;
    private IntPtr _renderPass;
    private bool _disposed;

    public IntPtr Handle => _renderPass;
    internal VkFormat Format { get; }

    /// <param name="device">Draws.</param>
    /// <param name="colorAttachmentFormat">What the pass draws to.</param>
    /// <param name="sampledAfterwards">
    /// The image is not presented: a fragment shader reads it later in the same command buffer.
    /// </param>
    public VulkanRenderPass(VulkanDevice device, VkFormatPublic colorAttachmentFormat, bool sampledAfterwards = false)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device.Handle;
        Format = (VkFormat)(int)colorAttachmentFormat;

        unsafe
        {
            var colorAttachment = new VkAttachmentDescription
            {
                flags = 0,
                format = Format,
                samples = VkSampleCountFlagBits.VK_SAMPLE_COUNT_1_BIT,
                loadOp = VkAttachmentLoadOp.VK_ATTACHMENT_LOAD_OP_CLEAR,
                storeOp = VkAttachmentStoreOp.VK_ATTACHMENT_STORE_OP_STORE,
                stencilLoadOp = VkAttachmentLoadOp.VK_ATTACHMENT_LOAD_OP_DONT_CARE,
                stencilStoreOp = VkAttachmentStoreOp.VK_ATTACHMENT_STORE_OP_DONT_CARE,
                initialLayout = VkImageLayout.VK_IMAGE_LAYOUT_UNDEFINED,
                finalLayout = sampledAfterwards
                    ? VkImageLayout.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL
                    : VkImageLayout.VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
            };

            var colorRef = new VkAttachmentReference
            {
                attachment = 0,
                layout = VkImageLayout.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL,
            };

            var subpass = new VkSubpassDescription
            {
                flags = 0,
                pipelineBindPoint = VkPipelineBindPoint.VK_PIPELINE_BIND_POINT_GRAPHICS,
                inputAttachmentCount = 0,
                pInputAttachments = null,
                colorAttachmentCount = 1,
                pColorAttachments = &colorRef,
                pResolveAttachments = null,
                pDepthStencilAttachment = null,
                preserveAttachmentCount = 0,
                pPreserveAttachments = null,
            };

            const uint VK_SUBPASS_EXTERNAL = unchecked((uint)~0);
            VkSubpassDependency* dependencies = stackalloc VkSubpassDependency[2];
            dependencies[0] = new VkSubpassDependency
            {
                srcSubpass = VK_SUBPASS_EXTERNAL,
                dstSubpass = 0,
                srcStageMask = VkPipelineStageFlags.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
                dstStageMask = VkPipelineStageFlags.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
                srcAccessMask = 0,
                dstAccessMask = VkAccessFlags.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT,
                dependencyFlags = 0,
            };
            // Only for an image that a shader reads: nothing else waits for the end of the pass. The dependency is a
            // part of what makes two passes compatible, so a pass for the display has the first one alone.
            dependencies[1] = new VkSubpassDependency
            {
                srcSubpass = 0,
                dstSubpass = VK_SUBPASS_EXTERNAL,
                srcStageMask = VkPipelineStageFlags.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
                dstStageMask = VkPipelineStageFlags.VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT,
                srcAccessMask = VkAccessFlags.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT,
                dstAccessMask = VkAccessFlags.VK_ACCESS_SHADER_READ_BIT,
                dependencyFlags = 0,
            };

            var createInfo = new VkRenderPassCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO,
                pNext = IntPtr.Zero,
                flags = 0,
                attachmentCount = 1,
                pAttachments = &colorAttachment,
                subpassCount = 1,
                pSubpasses = &subpass,
                dependencyCount = sampledAfterwards ? 2u : 1u,
                pDependencies = dependencies,
            };

            VkResult result = VkApi.vkCreateRenderPass(_device, in createInfo, IntPtr.Zero, out _renderPass);
            if (result != VkResult.VK_SUCCESS)
            {
                throw new InvalidOperationException($"vkCreateRenderPass failed: {result}");
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_renderPass != IntPtr.Zero)
        {
            VkApi.vkDestroyRenderPass(_device, _renderPass, IntPtr.Zero);
            _renderPass = IntPtr.Zero;
        }
        _disposed = true;
    }
}
