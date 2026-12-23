using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// The swapchain of a window surface and the views of its images. It chooses the format, the extent
/// and the present mode; the caller calls <see cref="Recreate"/> when acquire or present reports that
/// it is out of date.
/// </summary>
public sealed class VulkanSwapchain : IDisposable
{
    private readonly IntPtr _device;
    private readonly IntPtr _physicalDevice;
    private readonly IntPtr _surface;
    private readonly bool _readable;

    private IntPtr _swapchain;
    private SwapchainImage[] _images = Array.Empty<SwapchainImage>();
    private bool _disposed;

    public IntPtr Handle => _swapchain;
    public IReadOnlyList<SwapchainImage> Images => _images;
    public int ImageCount => _images.Length;
    public VkFormatPublic Format { get; private set; }
    public uint Width { get; private set; }
    public uint Height { get; private set; }
    public VkPresentModePublic PresentMode { get; private set; }

    /// <param name="device">Must be able to present to <paramref name="surface"/>.</param>
    /// <param name="surface">Stays the caller's and outlives the swapchain.</param>
    /// <param name="width">Used only when the surface leaves its size to the swapchain.</param>
    /// <param name="height">As <paramref name="width"/>.</param>
    /// <param name="readable">
    /// Asks for images that can be copied from, which <see cref="FrameCapture"/> needs. Throws when the
    /// surface does not offer them.
    /// </param>
    public VulkanSwapchain(
        VulkanDevice device, VulkanSurface surface, uint width, uint height, bool readable = false)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(surface);
        _device = device.Handle;
        _physicalDevice = device.PhysicalDevice;
        _surface = surface.Handle;
        _readable = readable;
        Commit(PrepareSwapchain(width, height, oldSwapchain: IntPtr.Zero));
    }

    /// <summary>
    /// Replaces the swapchain and its views. The device must be idle. The new set is built beside the
    /// old one and published in one step, so a failure leaves the old set in use
    /// (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 2.5, swapchain recreation).
    /// </summary>
    public void Recreate(uint width, uint height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IntPtr oldSwapchain = _swapchain;
        SwapchainImage[] oldImages = _images;

        Commit(PrepareSwapchain(width, height, oldSwapchain));

        DestroyImageViews(oldImages);
        if (oldSwapchain != IntPtr.Zero)
        {
            VkApi.vkDestroySwapchainKHR(_device, oldSwapchain, IntPtr.Zero);
        }
    }

    /// <summary>Publishes a prepared set. It makes no Vulkan call and cannot fail.</summary>
    private void Commit(SwapchainResources prepared)
    {
        _swapchain = prepared.Swapchain;
        _images = prepared.Images;
        Format = prepared.Format;
        Width = prepared.Width;
        Height = prepared.Height;
        PresentMode = prepared.PresentMode;
    }

    /// <summary>
    /// The index of the next image to draw. When <paramref name="outOfDate"/> is set there is none,
    /// nothing was signalled, and the swapchain must be recreated.
    /// </summary>
    public uint AcquireNextImage(IntPtr signalSemaphore, IntPtr signalFence, out bool outOfDate)
    {
        VkResult result = VkApi.vkAcquireNextImageKHR(
            _device, _swapchain, ulong.MaxValue, signalSemaphore, signalFence, out uint imageIndex);
        outOfDate = result == VkResult.VK_ERROR_OUT_OF_DATE_KHR;
        DeviceLost.ThrowIfLost(result, DeviceLostContext.ForSwapchain(VulkanCall.AcquireNextImage, this));
        if (result != VkResult.VK_SUCCESS && result != VkResult.VK_SUBOPTIMAL_KHR && !outOfDate)
        {
            throw new InvalidOperationException($"vkAcquireNextImageKHR failed: {result}");
        }
        return imageIndex;
    }

    /// <summary>
    /// Presents an image once <paramref name="waitSemaphore"/> is signalled. True when the swapchain no
    /// longer fits the surface and should be recreated.
    /// </summary>
    public unsafe bool Present(IntPtr queue, IntPtr waitSemaphore, uint imageIndex)
    {
        IntPtr swapchain = _swapchain;
        uint imgIdx = imageIndex;
        var presentInfo = new VkPresentInfoKHR
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_PRESENT_INFO_KHR,
            pNext = IntPtr.Zero,
            waitSemaphoreCount = waitSemaphore == IntPtr.Zero ? 0u : 1u,
            pWaitSemaphores = waitSemaphore == IntPtr.Zero ? null : &waitSemaphore,
            swapchainCount = 1,
            pSwapchains = &swapchain,
            pImageIndices = &imgIdx,
            pResults = null,
        };

        VkResult result = VkApi.vkQueuePresentKHR(queue, in presentInfo);
        if (result == VkResult.VK_ERROR_OUT_OF_DATE_KHR || result == VkResult.VK_SUBOPTIMAL_KHR)
        {
            return true;
        }
        DeviceLost.ThrowIfLost(result, DeviceLostContext.ForSwapchain(VulkanCall.QueuePresent, this));
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkQueuePresentKHR failed: {result}");
        }
        return false;
    }

    /// <summary>
    /// Builds a swapchain and its views and touches no field. A failure releases what was built.
    /// </summary>
    private unsafe SwapchainResources PrepareSwapchain(uint width, uint height, IntPtr oldSwapchain)
    {
        VkResult capResult = VkApi.vkGetPhysicalDeviceSurfaceCapabilitiesKHR(
            _physicalDevice, _surface, out VkSurfaceCapabilitiesKHR caps);
        if (capResult != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkGetPhysicalDeviceSurfaceCapabilitiesKHR failed: {capResult}");
        }

        // An extent of 0xFFFFFFFF says that the swapchain sets the size of the surface.
        uint actualWidth = caps.currentExtent.width != uint.MaxValue ? caps.currentExtent.width
            : Math.Clamp(width, caps.minImageExtent.width, caps.maxImageExtent.width);
        uint actualHeight = caps.currentExtent.height != uint.MaxValue ? caps.currentExtent.height
            : Math.Clamp(height, caps.minImageExtent.height, caps.maxImageExtent.height);

        // One image above the minimum, so that acquire need not wait for the driver. A maximum of zero
        // means that there is none.
        uint imageCount = caps.minImageCount + 1;
        if (caps.maxImageCount > 0 && imageCount > caps.maxImageCount)
        {
            imageCount = caps.maxImageCount;
        }

        uint fmtCount = 0;
        VkApi.vkGetPhysicalDeviceSurfaceFormatsKHR(_physicalDevice, _surface, ref fmtCount, null);
        var formats = new VkSurfaceFormatKHR[fmtCount];
        fixed (VkSurfaceFormatKHR* fmtPtr = formats)
        {
            VkApi.vkGetPhysicalDeviceSurfaceFormatsKHR(_physicalDevice, _surface, ref fmtCount, fmtPtr);
        }
        VkSurfaceFormatKHR chosenFormat = formats[0];
        foreach (VkSurfaceFormatKHR f in formats)
        {
            if (f.format == VkFormat.VK_FORMAT_B8G8R8A8_SRGB
                && f.colorSpace == VkColorSpaceKHR.VK_COLOR_SPACE_SRGB_NONLINEAR_KHR)
            {
                chosenFormat = f;
                break;
            }
        }

        // FIFO is the one mode every surface has.
        uint pmCount = 0;
        VkApi.vkGetPhysicalDeviceSurfacePresentModesKHR(_physicalDevice, _surface, ref pmCount, null);
        var presentModes = new VkPresentModeKHR[pmCount];
        fixed (VkPresentModeKHR* pmPtr = presentModes)
        {
            VkApi.vkGetPhysicalDeviceSurfacePresentModesKHR(_physicalDevice, _surface, ref pmCount, pmPtr);
        }
        VkPresentModeKHR chosenPresent = VkPresentModeKHR.VK_PRESENT_MODE_FIFO_KHR;
        foreach (VkPresentModeKHR m in presentModes)
        {
            if (m == VkPresentModeKHR.VK_PRESENT_MODE_MAILBOX_KHR)
            {
                chosenPresent = m;
                break;
            }
        }

        VkSwapchainCreateInfoKHR createInfo = CreateInfo(
            _surface, in caps, imageCount, chosenFormat,
            new VkExtent2D { width = actualWidth, height = actualHeight },
            chosenPresent, oldSwapchain, _readable);

        VkResult result = VkApi.vkCreateSwapchainKHR(_device, in createInfo, IntPtr.Zero, out IntPtr newSwapchain);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkCreateSwapchainKHR failed: {result}");
        }

        try
        {
            uint count = 0;
            VkApi.vkGetSwapchainImagesKHR(_device, newSwapchain, ref count, null);
            var rawImages = new IntPtr[count];
            fixed (IntPtr* imgsPtr = rawImages)
            {
                VkApi.vkGetSwapchainImagesKHR(_device, newSwapchain, ref count, imgsPtr);
            }

            SwapchainImage[] newImages = PrepareBeforeReclaim.Build(
                rawImages,
                build: img => new SwapchainImage(img, CreateImageView(img, chosenFormat.format)),
                reclaim: si =>
                {
                    if (si.ImageViewHandle != IntPtr.Zero)
                    {
                        VkApi.vkDestroyImageView(_device, si.ImageViewHandle, IntPtr.Zero);
                    }
                });

            return new SwapchainResources(
                newSwapchain,
                newImages,
                (VkFormatPublic)(int)chosenFormat.format,
                actualWidth,
                actualHeight,
                (VkPresentModePublic)(int)chosenPresent);
        }
        catch
        {
            // Build has released the views it made.
            VkApi.vkDestroySwapchainKHR(_device, newSwapchain, IntPtr.Zero);
            throw;
        }
    }

    /// <summary>
    /// What the driver is asked for. Only a <paramref name="readable"/> swapchain asks for more than
    /// drawing, and it throws when the surface cannot give it.
    /// </summary>
    internal static unsafe VkSwapchainCreateInfoKHR CreateInfo(
        IntPtr surface,
        in VkSurfaceCapabilitiesKHR capabilities,
        uint imageCount,
        VkSurfaceFormatKHR format,
        VkExtent2D extent,
        VkPresentModeKHR presentMode,
        IntPtr oldSwapchain,
        bool readable)
    {
        VkImageUsageFlags usage = VkImageUsageFlags.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
        if (readable)
        {
            if ((capabilities.supportedUsageFlags & VkImageUsageFlags.VK_IMAGE_USAGE_TRANSFER_SRC_BIT) == 0)
            {
                throw new InvalidOperationException(
                    "Frame capture is switched on (RuntimeOptions.EnableFrameCapture), but this window " +
                    "surface does not allow copying from its images: its supported usage is " +
                    $"{capabilities.supportedUsageFlags}, without VK_IMAGE_USAGE_TRANSFER_SRC_BIT. " +
                    "Switch frame capture off, or run on another display or driver.");
            }
            usage |= VkImageUsageFlags.VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
        }

        return new VkSwapchainCreateInfoKHR
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR,
            pNext = IntPtr.Zero,
            flags = 0,
            surface = surface,
            minImageCount = imageCount,
            imageFormat = format.format,
            imageColorSpace = format.colorSpace,
            imageExtent = extent,
            imageArrayLayers = 1,
            imageUsage = usage,
            imageSharingMode = VkSharingMode.VK_SHARING_MODE_EXCLUSIVE,
            queueFamilyIndexCount = 0,
            pQueueFamilyIndices = null,
            preTransform = capabilities.currentTransform,
            compositeAlpha = VkCompositeAlphaFlagsKHR.VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR,
            presentMode = presentMode,
            clipped = 1,
            oldSwapchain = oldSwapchain,
        };
    }

    private unsafe IntPtr CreateImageView(IntPtr image, VkFormat format)
    {
        var viewInfo = new VkImageViewCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO,
            pNext = IntPtr.Zero,
            flags = 0,
            image = image,
            viewType = VkImageViewType.VK_IMAGE_VIEW_TYPE_2D,
            format = format,
            components = new VkComponentMapping
            {
                r = VkComponentSwizzle.VK_COMPONENT_SWIZZLE_IDENTITY,
                g = VkComponentSwizzle.VK_COMPONENT_SWIZZLE_IDENTITY,
                b = VkComponentSwizzle.VK_COMPONENT_SWIZZLE_IDENTITY,
                a = VkComponentSwizzle.VK_COMPONENT_SWIZZLE_IDENTITY,
            },
            subresourceRange = new VkImageSubresourceRange
            {
                aspectMask = VkImageAspectFlags.VK_IMAGE_ASPECT_COLOR_BIT,
                baseMipLevel = 0,
                levelCount = 1,
                baseArrayLayer = 0,
                layerCount = 1,
            },
        };
        VkResult viewResult = VkApi.vkCreateImageView(_device, in viewInfo, IntPtr.Zero, out IntPtr view);
        if (viewResult != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkCreateImageView failed: {viewResult}");
        }
        return view;
    }

    private void DestroyImageViews(SwapchainImage[] images)
    {
        foreach (SwapchainImage img in images)
        {
            if (img.ImageViewHandle != IntPtr.Zero)
            {
                VkApi.vkDestroyImageView(_device, img.ImageViewHandle, IntPtr.Zero);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        DestroyImageViews(_images);
        _images = Array.Empty<SwapchainImage>();
        if (_swapchain != IntPtr.Zero)
        {
            VkApi.vkDestroySwapchainKHR(_device, _swapchain, IntPtr.Zero);
            _swapchain = IntPtr.Zero;
        }
        _disposed = true;
    }

    /// <summary>A built swapchain that no field names so far.</summary>
    private readonly record struct SwapchainResources(
        IntPtr Swapchain,
        SwapchainImage[] Images,
        VkFormatPublic Format,
        uint Width,
        uint Height,
        VkPresentModePublic PresentMode);
}

/// <summary>Public mirror of VkPresentModeKHR.</summary>
public enum VkPresentModePublic : int
{
    Immediate = 0,
    Mailbox = 1,
    Fifo = 2,
    FifoRelaxed = 3,
}
