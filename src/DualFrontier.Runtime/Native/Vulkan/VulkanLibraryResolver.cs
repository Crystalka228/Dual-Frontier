using System.Reflection;
using System.Runtime.InteropServices;

namespace DualFrontier.Runtime.Native.Vulkan;

/// <summary>
/// Maps the one library name of the <see cref="VkApi"/> declarations to the Vulkan loader of the host. The
/// name is that of Windows, and on Linux the runtime would never try the real one from it.
/// </summary>
internal static class VulkanLibraryResolver
{
    /// <summary>The name of the Vulkan loader on this host.</summary>
    internal static string HostLoader => OperatingSystem.IsLinux() ? "libvulkan.so.1" : VkApi.VulkanLib;

    /// <summary>
    /// For the static constructor of <see cref="VkApi"/>, which runs before the first call that needs the
    /// mapping. An assembly takes one resolver.
    /// </summary>
    internal static void Register()
    {
        NativeLibrary.SetDllImportResolver(typeof(VulkanLibraryResolver).Assembly, Resolve);
    }

    // Zero hands a name back to the default search.
    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        => OperatingSystem.IsLinux() && string.Equals(libraryName, VkApi.VulkanLib, StringComparison.Ordinal)
            ? NativeLibrary.Load(HostLoader, assembly, searchPath)
            : IntPtr.Zero;
}
