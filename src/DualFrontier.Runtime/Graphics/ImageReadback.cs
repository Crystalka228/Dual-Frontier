using System.Runtime.InteropServices;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// Copies a colour image into memory the CPU can read. It owns that memory: the runtime's shared
/// allocator frees nothing, and Vulkan lets a block be mapped only once at a time. One buffer serves
/// every copy and is replaced when the image size changes.
/// </summary>
internal sealed class ImageReadback : IDisposable
{
    /// <summary>
    /// What the copy buffer can hold: it comes out of one block of <see cref="MemoryAllocator"/>, which has
    /// 64 MiB. A larger image cannot be copied.
    /// </summary>
    public const int MaxPixels = 64 * 1024 * 1024 / BytesPerPixel;

    private const int BytesPerPixel = 4;
    private const uint QueueFamilyIgnored = ~0u;
    private const uint OpaqueAlpha = 0xFF000000;

    private readonly VulkanDevice _device;
    private readonly MemoryAllocator _allocator;

    private int _pixelCount;
    private bool _blueFirst;
    private bool _disposed;

    /// <summary>Null until the first copy, then as large as the last picture.</summary>
    public VulkanBuffer? Buffer { get; private set; }

    public ImageReadback(VulkanDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _allocator = new MemoryAllocator(device);
    }

    /// <summary>
    /// True when a texel starts with its blue byte, false when with its red one. Throws for a format
    /// that is not four bytes of colour and alpha.
    /// </summary>
    public static bool IsBlueFirst(VkFormatPublic format) => format switch
    {
        VkFormatPublic.B8G8R8A8_UNorm or VkFormatPublic.B8G8R8A8_SRgb => true,
        VkFormatPublic.R8G8B8A8_UNorm or VkFormatPublic.R8G8B8A8_SRgb => false,
        _ => throw new NotSupportedException(
            $"A picture in the format {format} cannot be read back; only 8-bit RGBA and BGRA can."),
    };

    /// <summary>Whether <see cref="Record"/> can copy an image of this size.</summary>
    public static bool Fits(uint width, uint height) => (ulong)width * height <= MaxPixels;

    /// <summary>
    /// Records a copy of the image, which stays in <paramref name="layout"/>. The image must have been
    /// drawn by earlier commands of the same queue, and no earlier copy may still be running.
    /// </summary>
    public void Record(
        VulkanCommandBuffer commandBuffer,
        IntPtr image,
        VkImageLayout layout,
        VkFormatPublic format,
        uint width,
        uint height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _blueFirst = IsBlueFirst(format);
        _pixelCount = checked((int)(width * height));
        VulkanBuffer buffer = EnsureBuffer((ulong)_pixelCount * BytesPerPixel);

        // The pass changes the layout as it ends, and the dependency that closes it reaches no further
        // than the bottom of the pipe. A barrier from the colour output stage would not follow on from
        // that; one from ALL_COMMANDS does.
        TransitionImage(
            commandBuffer, image,
            oldLayout: layout,
            newLayout: VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
            srcAccess: VkAccessFlags.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT,
            dstAccess: VkAccessFlags.VK_ACCESS_TRANSFER_READ_BIT,
            srcStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_ALL_COMMANDS_BIT,
            dstStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_TRANSFER_BIT);

        var region = new VkBufferImageCopy
        {
            imageSubresource = new VkImageSubresourceLayers
            {
                aspectMask = VkImageAspectFlags.VK_IMAGE_ASPECT_COLOR_BIT,
                layerCount = 1,
            },
            imageExtent = new VkExtent3D { width = width, height = height, depth = 1 },
        };
        VkApi.vkCmdCopyImageToBuffer(
            commandBuffer.Handle, image, VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
            buffer.Handle, 1, in region);

        // Present waits on a semaphore, which covers all of this submission; nothing more is needed
        // after the transition back.
        TransitionImage(
            commandBuffer, image,
            oldLayout: VkImageLayout.VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
            newLayout: layout,
            srcAccess: 0,
            dstAccess: 0,
            srcStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_TRANSFER_BIT,
            dstStage: VkPipelineStageFlags.VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT);

        MakeCopyVisibleToHost(commandBuffer);
    }

    /// <summary>
    /// The pixels of the last recorded copy as RGBA, with an opaque alpha. The caller has waited on the
    /// fence of the submission that made the copy.
    /// </summary>
    public unsafe byte[] Read()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Buffer is null)
        {
            throw new InvalidOperationException("Nothing was copied, so there is nothing to read.");
        }

        VkResult result = VkApi.vkMapMemory(
            _device.Handle, Buffer.Allocation.DeviceMemory, Buffer.Allocation.Offset,
            Buffer.Size, 0, out IntPtr mapped);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkMapMemory failed: {result}");
        }
        try
        {
            // The memory is usually not cached, and a read of it costs the same for four bytes as for a
            // whole vector: copy first, convert after.
            byte[] rgba = new ReadOnlySpan<byte>((void*)mapped, _pixelCount * BytesPerPixel).ToArray();
            ToOpaqueRgba(MemoryMarshal.Cast<byte, uint>(rgba.AsSpan()), _blueFirst);
            return rgba;
        }
        finally
        {
            VkApi.vkUnmapMemory(_device.Handle, Buffer.Allocation.DeviceMemory);
        }
    }

    /// <summary>
    /// The alpha a sprite left in the image is dropped: the window is composited as opaque, so a
    /// picture that kept it would look transparent where the screen does not.
    /// </summary>
    internal static void ToOpaqueRgba(Span<uint> texels, bool blueFirst)
    {
        for (int i = 0; i < texels.Length; i++)
        {
            uint texel = texels[i];
            if (blueFirst)
            {
                texel = (texel & 0x0000FF00) | ((texel >> 16) & 0xFF) | ((texel & 0xFF) << 16);
            }
            texels[i] = texel | OpaqueAlpha;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        Buffer?.Dispose();
        _allocator.Dispose();
        _disposed = true;
    }

    private VulkanBuffer EnsureBuffer(ulong size)
    {
        if (Buffer is not null && Buffer.Size == size)
        {
            return Buffer;
        }

        Buffer?.Dispose();
        Buffer = null;
        _allocator.Reset();
        Buffer = new VulkanBuffer(
            _device, _allocator, size,
            VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            VkBufferUsageFlagsPublic.TransferDst);
        return Buffer;
    }

    private static unsafe void TransitionImage(
        VulkanCommandBuffer commandBuffer,
        IntPtr image,
        VkImageLayout oldLayout,
        VkImageLayout newLayout,
        VkAccessFlags srcAccess,
        VkAccessFlags dstAccess,
        VkPipelineStageFlags srcStage,
        VkPipelineStageFlags dstStage)
    {
        var barrier = new VkImageMemoryBarrier
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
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
                levelCount = 1,
                layerCount = 1,
            },
        };
        VkApi.vkCmdPipelineBarrier(
            commandBuffer.Handle, srcStage, dstStage, 0,
            memoryBarrierCount: 0, pMemoryBarriers: IntPtr.Zero,
            bufferMemoryBarrierCount: 0, pBufferMemoryBarriers: IntPtr.Zero,
            imageMemoryBarrierCount: 1, pImageMemoryBarriers: &barrier);
    }

    // A signalled fence alone does not make device writes visible to the host.
    private static unsafe void MakeCopyVisibleToHost(VulkanCommandBuffer commandBuffer)
    {
        var barrier = new VkMemoryBarrier
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_MEMORY_BARRIER,
            srcAccessMask = VkAccessFlags.VK_ACCESS_TRANSFER_WRITE_BIT,
            dstAccessMask = VkAccessFlags.VK_ACCESS_HOST_READ_BIT,
        };
        VkApi.vkCmdPipelineBarrier(
            commandBuffer.Handle,
            VkPipelineStageFlags.VK_PIPELINE_STAGE_TRANSFER_BIT,
            VkPipelineStageFlags.VK_PIPELINE_STAGE_HOST_BIT,
            0,
            memoryBarrierCount: 1, pMemoryBarriers: (IntPtr)(&barrier),
            bufferMemoryBarrierCount: 0, pBufferMemoryBarriers: IntPtr.Zero,
            imageMemoryBarrierCount: 0, pImageMemoryBarriers: null);
    }
}
