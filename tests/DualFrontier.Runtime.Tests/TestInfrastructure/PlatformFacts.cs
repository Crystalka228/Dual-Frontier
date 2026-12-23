using System.Runtime.InteropServices;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Xcb;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// What this machine can do; the attributes below skip a test by it, before its class is constructed. They
/// ask for a capability and not for the operating system: some tests need only the Vulkan loader and a
/// device, and others a display as well.
/// </summary>
internal static class HostCapability
{
    private const string WindowsVulkanLoader = "vulkan-1.dll";
    private const string LinuxVulkanLoader = "libvulkan.so.1";
    private const string LinuxXcb = "libxcb.so.1";

    /// <summary>
    /// True when an instance and a device can be made. The loader alone is no evidence: a machine without a
    /// screen can have it and no driver, and every test behind the gate would then fail and not skip.
    /// </summary>
    internal static bool HasVulkanLoader() => VulkanDeviceProbe.Value;

    private static readonly Lazy<bool> VulkanDeviceProbe = new(() =>
    {
        string loader = OperatingSystem.IsWindows() ? WindowsVulkanLoader : LinuxVulkanLoader;
        if (!NativeLibrary.TryLoad(loader, out IntPtr handle))
        {
            return false;
        }
        // Not released: the tests that follow use the library.
        _ = handle;

        try
        {
            using var instance = new VulkanInstance(enableValidation: false);
            using var device = new VulkanDevice(instance);
            return device.Handle != IntPtr.Zero;
        }
        catch (Exception ex) when (ex is CannotStartException or InvalidOperationException)
        {
            // No driver, no device, or one that does not work.
            return false;
        }
    });

    /// <summary>True when a window can be opened: Vulkan as above, and a display that answers.</summary>
    internal static bool HasDisplay()
    {
        if (!HasVulkanLoader())
        {
            return false;
        }
        return OperatingSystem.IsWindows() || HasXcbDisplay();
    }

    /// <summary>
    /// True when an xcb connection can be opened. It is opened and not guessed from the environment: a Wayland
    /// session without XWayland has no display that xcb can reach.
    /// </summary>
    internal static bool HasXcbDisplay() => XcbConnectionProbe.Value;

    private static readonly Lazy<bool> XcbConnectionProbe = new(() =>
    {
        if (!OperatingSystem.IsLinux() || !NativeLibrary.TryLoad(LinuxXcb, out _))
        {
            return false;
        }

        IntPtr connection = XcbApi.xcb_connect(null, out _);
        if (connection == IntPtr.Zero)
        {
            return false;
        }
        try
        {
            return XcbApi.xcb_connection_has_error(connection) == 0;
        }
        finally
        {
            // A failed connection is an object too.
            XcbApi.xcb_disconnect(connection);
        }
    });

    /// <summary>What a test with a display of its own lacks here; null when nothing.</summary>
    internal static string? WhyNoVirtualDisplay()
        => OperatingSystem.IsLinux() && VirtualDisplay.IsInstalled && NativeLibrary.TryLoad(LinuxXcb, out _)
            ? null
            : "Requires Linux with Xvfb and libxcb.so.1; skipped on this host.";

    internal const string NoVulkanReason =
        "Requires a working platform Vulkan loader (vulkan-1.dll / libvulkan.so.1); skipped on this host.";

    /// <summary>
    /// Whether an instance can be made with the validation layer. It is tried, because the layer is installed
    /// apart from the loader and can lie anywhere the loader looks.
    /// </summary>
    private static readonly Lazy<bool> ValidationLayerProbe = new(() =>
    {
        if (!HasVulkanLoader())
        {
            return false;
        }
        try
        {
            using var instance = new VulkanInstance(enableValidation: true);
            return true;
        }
        catch (Exception ex) when (ex is CannotStartException or InvalidOperationException)
        {
            return false;
        }
    });

    internal static bool HasVulkanValidationLayer() => ValidationLayerProbe.Value;

    internal const string NoValidationLayerReason =
        "Requires the VK_LAYER_KHRONOS_validation layer (Vulkan SDK / vulkan-validationlayers); " +
        "skipped on this host.";

    internal const string NoDisplayReason =
        "Requires a usable Vulkan device AND a display server (Windows desktop, or a reachable " +
        "X/XWayland display via libxcb.so.1); skipped on this host.";

    internal const string NoXcbReason =
        "Requires Linux with a reachable X/XWayland display (probed by opening an xcb " +
        "connection); skipped on this host.";
}

/// <summary>
/// A <see cref="FactAttribute"/> skipped unless the platform Vulkan loader is present. For tests
/// that build a VkInstance/VkDevice and never need a window or a surface.
/// </summary>
public sealed class RequiresVulkanFactAttribute : FactAttribute
{
    public RequiresVulkanFactAttribute()
    {
        if (!HostCapability.HasVulkanLoader())
        {
            Skip = HostCapability.NoVulkanReason;
        }
    }
}

/// <summary>
/// A <see cref="TheoryAttribute"/> skipped unless the platform Vulkan loader is present. See
/// <see cref="RequiresVulkanFactAttribute"/>.
/// </summary>
public sealed class RequiresVulkanTheoryAttribute : TheoryAttribute
{
    public RequiresVulkanTheoryAttribute()
    {
        if (!HostCapability.HasVulkanLoader())
        {
            Skip = HostCapability.NoVulkanReason;
        }
    }
}

/// <summary>
/// A <see cref="FactAttribute"/> skipped unless a window can be opened on this host. For tests
/// that construct a real window, a VkSurfaceKHR, or a full <c>Runtime</c>.
/// </summary>
public sealed class RequiresDisplayFactAttribute : FactAttribute
{
    public RequiresDisplayFactAttribute()
    {
        if (!HostCapability.HasDisplay())
        {
            Skip = HostCapability.NoDisplayReason;
        }
    }
}

/// <summary>
/// A <see cref="FactAttribute"/> skipped unless a window can be opened and the Khronos validation layer is
/// installed. A machine can have everything else and not the layer.
/// </summary>
public sealed class RequiresVulkanValidationFactAttribute : FactAttribute
{
    public RequiresVulkanValidationFactAttribute()
    {
        if (!HostCapability.HasDisplay())
        {
            Skip = HostCapability.NoDisplayReason;
        }
        else if (!HostCapability.HasVulkanValidationLayer())
        {
            Skip = HostCapability.NoValidationLayerReason;
        }
    }
}

/// <summary>
/// A <see cref="FactAttribute"/> skipped unless this is Linux with an X display that answers. For tests that
/// name <c>XcbWindow</c>: <see cref="RequiresDisplayFactAttribute"/> passes on Windows too.
/// </summary>
public sealed class RequiresXcbFactAttribute : FactAttribute
{
    public RequiresXcbFactAttribute()
    {
        if (!HostCapability.HasVulkanLoader())
        {
            Skip = HostCapability.NoVulkanReason;
        }
        else if (!HostCapability.HasXcbDisplay())
        {
            Skip = HostCapability.NoXcbReason;
        }
    }
}

/// <summary>
/// A <see cref="FactAttribute"/> skipped unless this is Linux with Xvfb and libxcb, so that the test can have a
/// display of its own.
/// </summary>
public sealed class RequiresVirtualDisplayFactAttribute : FactAttribute
{
    public RequiresVirtualDisplayFactAttribute() => Skip = HostCapability.WhyNoVirtualDisplay();
}

/// <summary>The <see cref="RequiresVirtualDisplayFactAttribute"/> of a theory.</summary>
public sealed class RequiresVirtualDisplayTheoryAttribute : TheoryAttribute
{
    public RequiresVirtualDisplayTheoryAttribute() => Skip = HostCapability.WhyNoVirtualDisplay();
}
