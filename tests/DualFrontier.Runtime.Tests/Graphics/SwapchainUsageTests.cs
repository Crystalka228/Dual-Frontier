using AwesomeAssertions;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>What the swapchain asks the driver for, with and without readable images. Needs no device.</summary>
public sealed class SwapchainUsageTests
{
    private const VkImageUsageFlags DrawOnly = VkImageUsageFlags.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
    private const VkImageUsageFlags DrawAndCopy = DrawOnly | VkImageUsageFlags.VK_IMAGE_USAGE_TRANSFER_SRC_BIT;

    [Fact]
    public void By_default_the_images_are_only_drawn_into_whatever_the_surface_offers()
    {
        VkSwapchainCreateInfoKHR info = CreateInfo(supported: DrawAndCopy, readable: false);

        info.imageUsage.Should().Be(DrawOnly);
    }

    [Fact]
    public void Readable_images_are_asked_for_as_a_copy_source_and_nothing_else_changes()
    {
        VkSwapchainCreateInfoKHR plain = CreateInfo(supported: DrawAndCopy, readable: false);

        VkSwapchainCreateInfoKHR readable = CreateInfo(supported: DrawAndCopy, readable: true);

        readable.imageUsage.Should().Be(DrawAndCopy);
        readable.imageUsage = plain.imageUsage;
        readable.Should().Be(plain);
    }

    [Fact]
    public void A_surface_that_cannot_be_copied_from_is_refused_by_name()
    {
        Action act = () => CreateInfo(supported: DrawOnly, readable: true);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*EnableFrameCapture*VK_IMAGE_USAGE_TRANSFER_SRC_BIT*");
    }

    [Fact]
    public void A_surface_that_cannot_be_copied_from_serves_a_plain_swapchain()
    {
        CreateInfo(supported: DrawOnly, readable: false).imageUsage.Should().Be(DrawOnly);
    }

    private static VkSwapchainCreateInfoKHR CreateInfo(VkImageUsageFlags supported, bool readable)
    {
        var capabilities = new VkSurfaceCapabilitiesKHR
        {
            currentTransform = VkSurfaceTransformFlagsKHR.VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR,
            supportedUsageFlags = supported,
        };
        var format = new VkSurfaceFormatKHR { format = VkFormat.VK_FORMAT_B8G8R8A8_SRGB };
        return VulkanSwapchain.CreateInfo(
            surface: 1, in capabilities, imageCount: 3, format, new VkExtent2D { width = 640, height = 480 },
            VkPresentModeKHR.VK_PRESENT_MODE_FIFO_KHR, oldSwapchain: 0, readable);
    }
}
