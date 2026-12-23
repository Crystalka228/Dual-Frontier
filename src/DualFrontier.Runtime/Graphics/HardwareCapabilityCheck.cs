using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// Refuses at startup a device that cannot run the game: the hardware tier of K-L19 (Vulkan 1.3 and a queue
/// family that can compute), and a graphics queue that can present to the window.
/// </summary>
public static class HardwareCapabilityCheck
{
    /// <exception cref="HardwareCapabilityException">The device is below the tier.</exception>
    public static void Verify(VulkanDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        Verify(device.SelectedDevice, device.AsyncComputeQueueFamilyIndex);
    }

    // The version is that of the device. The loader has one of its own, and a loader for 1.3 also offers
    // devices whose driver stops below it.
    internal static void Verify(PhysicalDeviceInfo device, uint? asyncComputeQueueFamilyIndex)
    {
        VerifyVulkanApiVersion(device.ApiVersion, device.DeviceName);
        VerifyAsyncComputeQueueFamily(asyncComputeQueueFamilyIndex, device.DeviceName);
    }

    internal static void VerifyVulkanApiVersion(uint apiVersion, string deviceName)
    {
        if (apiVersion < VkConstants.VK_API_VERSION_1_3)
        {
            throw new HardwareCapabilityException(
                $"the graphics device '{deviceName}' offers Vulkan {Version(apiVersion)} and the game needs Vulkan 1.3",
                "update its driver, or use a graphics card that has Vulkan 1.3");
        }
    }

    internal static void VerifyAsyncComputeQueueFamily(uint? asyncComputeQueueFamilyIndex, string deviceName)
    {
        if (!asyncComputeQueueFamilyIndex.HasValue)
        {
            throw new HardwareCapabilityException(
                $"the graphics device '{deviceName}' has no compute queue, which the game needs",
                "use a graphics card of these or later: NVIDIA GTX 16xx or RTX 20xx, AMD RX 5500, Intel Arc A380");
        }
    }

    /// <summary>
    /// Judges the answer to whether the graphics family can present to the window. Vulkan does not promise
    /// it, and presenting on a family that cannot is invalid use
    /// (VULKAN_SUBSTRATE section 0.1, startup gates).
    /// </summary>
    internal static void VerifyPresentSupport(VkResult result, uint supported, uint queueFamilyIndex)
    {
        if (result != VkResult.VK_SUCCESS || supported == 0)
        {
            string reason = result != VkResult.VK_SUCCESS
                ? $"vkGetPhysicalDeviceSurfaceSupportKHR failed: {result}"
                : $"its graphics queue family {queueFamilyIndex} cannot present to the window";
            throw new CannotStartException(
                $"the graphics driver cannot draw into a window of this display ({reason})",
                "start the game on the display the graphics card drives, or update the graphics driver");
        }
    }

    /// <summary>The two parts of a packed Vulkan version that a reader knows it by.</summary>
    internal static string Version(uint packed) => $"{(packed >> 22) & 0x7F}.{(packed >> 12) & 0x3FF}";
}
