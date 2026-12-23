using System.Runtime.InteropServices;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// Copies pixels to an image of the graphics card and waits until they are there. The staging memory of each
/// upload stays taken, because the allocator gives nothing back. The bytes go over as they are: a texture has
/// straight alpha, and its shader multiplies it in.
/// </summary>
public sealed class TextureUploader : IDisposable
{
    private const uint QueueFamilyIgnored = ~0u;

    private readonly VulkanDevice _device;
    private readonly MemoryAllocator _allocator;
    private readonly VulkanCommandPool _commandPool;
    private bool _disposed;

    public TextureUploader(VulkanDevice device, MemoryAllocator allocator, VulkanCommandPool commandPool)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(allocator);
        ArgumentNullException.ThrowIfNull(commandPool);
        _device = device;
        _allocator = allocator;
        _commandPool = commandPool;
    }

    /// <summary>
    /// Fills the whole image and leaves it ready to be sampled by a fragment shader.
    /// </summary>
    /// <param name="destImage">What it held is lost.</param>
    /// <param name="pixels">Tightly packed rows in the format of the image.</param>
    public void Upload(VulkanImage destImage, byte[] pixels)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(destImage);
        ArgumentNullException.ThrowIfNull(pixels);

        ulong size = (ulong)pixels.Length;
        if (size == 0)
        {
            throw new ArgumentException("Pixel buffer is empty.", nameof(pixels));
        }

        using var staging = new VulkanBuffer(
            _device, _allocator, size,
            VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            VkBufferUsageFlagsPublic.TransferSrc);

        Marshal.Copy(pixels, 0, staging.Map(), pixels.Length);

        using var commandBuffer = _commandPool.AllocateBuffer();
        commandBuffer.Begin();

        RecordImageLayoutTransition(commandBuffer.Handle, destImage.Handle,
            VkImageLayout.VK_IMAGE_LAYOUT_UNDEFINED,
            VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
            srcAccess: 0,
            dstAccess: VkAccessFlags.VK_ACCESS_TRANSFER_WRITE_BIT,
            srcStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT,
            dstStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_TRANSFER_BIT);

        var region = new VkBufferImageCopy
        {
            bufferOffset = 0,
            bufferRowLength = 0,
            bufferImageHeight = 0,
            imageSubresource = new VkImageSubresourceLayers
            {
                aspectMask = VkImageAspectFlags.VK_IMAGE_ASPECT_COLOR_BIT,
                mipLevel = 0,
                baseArrayLayer = 0,
                layerCount = 1,
            },
            imageOffset = new VkOffset3D { x = 0, y = 0, z = 0 },
            imageExtent = new VkExtent3D { width = destImage.Width, height = destImage.Height, depth = 1 },
        };
        VkApi.vkCmdCopyBufferToImage(
            commandBuffer.Handle, staging.Handle, destImage.Handle,
            VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
            1, in region);

        RecordImageLayoutTransition(commandBuffer.Handle, destImage.Handle,
            VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
            VkImageLayout.VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
            srcAccess: VkAccessFlags.VK_ACCESS_TRANSFER_WRITE_BIT,
            dstAccess: VkAccessFlags.VK_ACCESS_SHADER_READ_BIT,
            srcStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_TRANSFER_BIT,
            dstStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT);

        commandBuffer.End();

        using var fence = new VulkanFence(_device);
        commandBuffer.SubmitTo(_device.GraphicsQueue, fence: fence);
        fence.Wait();
    }

    private static unsafe void RecordImageLayoutTransition(
        IntPtr commandBuffer, IntPtr image,
        VkImageLayout oldLayout, VkImageLayout newLayout,
        VkAccessFlags srcAccess, VkAccessFlags dstAccess,
        VkPipelineStageFlags srcStage, VkPipelineStageFlags dstStage)
    {
        var barrier = new VkImageMemoryBarrier
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
            pNext = IntPtr.Zero,
            srcAccessMask = srcAccess,
            dstAccessMask = dstAccess,
            oldLayout = oldLayout,
            newLayout = newLayout,
            srcQueueFamilyIndex = QueueFamilyIgnored,
            dstQueueFamilyIndex = QueueFamilyIgnored,
            image = image,
            subresourceRange = new VkImageSubresourceRange
            {
                aspectMask = VkImageAspectFlags.VK_IMAGE_ASPECT_COLOR_BIT,
                baseMipLevel = 0,
                levelCount = 1,
                baseArrayLayer = 0,
                layerCount = 1,
            },
        };

        VkApi.vkCmdPipelineBarrier(
            commandBuffer,
            srcStageMask: srcStage,
            dstStageMask: dstStage,
            dependencyFlags: 0,
            memoryBarrierCount: 0, pMemoryBarriers: IntPtr.Zero,
            bufferMemoryBarrierCount: 0, pBufferMemoryBarriers: IntPtr.Zero,
            imageMemoryBarrierCount: 1, pImageMemoryBarriers: &barrier);
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(TextureUploader));
        }
    }
}
