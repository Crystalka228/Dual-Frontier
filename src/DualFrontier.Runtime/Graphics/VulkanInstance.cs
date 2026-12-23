using System.Runtime.InteropServices;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Native;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// The VkInstance, with the surface extension of the platform and, when asked for, the validation layer. It
/// refuses a computer without a Vulkan loader for version 1.3 or without a driver (K-L19).
/// </summary>
public sealed class VulkanInstance : IDisposable
{
    private const string InstallDriver = "install or update the driver of your graphics card, with Vulkan 1.3";

    private IntPtr _instance;
    private bool _disposed;

    public IntPtr Handle => _instance;

    /// <summary>The version the instance was created for. A device has one of its own.</summary>
    public uint ApiVersion { get; private set; }
    public bool ValidationLayerEnabled { get; }

    public VulkanInstance(bool enableValidation)
    {
        ValidationLayerEnabled = enableValidation;
        SystemLibrary.Require(VulkanLibraryResolver.HostLoader, InstallDriver);
        VerifyLoaderVersion(ReadLoaderVersion());
        CreateInstance();
    }

    private static uint ReadLoaderVersion()
    {
        VkResult result;
        uint version;
        try
        {
            result = VkApi.vkEnumerateInstanceVersion(out version);
        }
        catch (EntryPointNotFoundException)
        {
            // The function came with 1.1.
            return VkConstants.VK_API_VERSION_1_0;
        }
        return result == VkResult.VK_SUCCESS
            ? version
            : throw new InvalidOperationException($"vkEnumerateInstanceVersion failed: {result}");
    }

    internal static void VerifyLoaderVersion(uint version)
    {
        if (version < VkConstants.VK_API_VERSION_1_3)
        {
            throw new CannotStartException(
                $"the Vulkan of this computer is {HardwareCapabilityCheck.Version(version)} and the game needs 1.3",
                InstallDriver);
        }
    }

    /// <summary>What a failed creation means for the player.</summary>
    internal static CannotStartException Refusal(VkResult result, bool validation) => result switch
    {
        VkResult.VK_ERROR_INCOMPATIBLE_DRIVER => new(
            "this computer has no Vulkan driver that can be used", InstallDriver),
        VkResult.VK_ERROR_EXTENSION_NOT_PRESENT => new(
            "the Vulkan driver of this computer cannot draw into a window", InstallDriver),
        VkResult.VK_ERROR_LAYER_NOT_PRESENT when validation => new(
            "this debug build of the game needs the Vulkan validation layer, and it is not installed",
            "install the Vulkan validation layers, or use a release build"),
        _ => new($"Vulkan does not start on this computer (vkCreateInstance failed: {result})", InstallDriver),
    };

    private unsafe void CreateInstance()
    {
        IntPtr appNamePtr = Marshal.StringToCoTaskMemUTF8("Dual Frontier");
        IntPtr engineNamePtr = Marshal.StringToCoTaskMemUTF8("Dual Frontier V Substrate");

        // The second extension must fit the surface the window will create. The host is not asked first
        // whether it has them: one that has not cannot present, and the creation says so.
        var extensionNames = new List<string>
        {
            VkConstants.VK_KHR_SURFACE_EXTENSION_NAME,
            OperatingSystem.IsWindows()
                ? VkConstants.VK_KHR_WIN32_SURFACE_EXTENSION_NAME
                : VkConstants.VK_KHR_XCB_SURFACE_EXTENSION_NAME,
        };
        var layerNames = new List<string>();

        if (ValidationLayerEnabled)
        {
            extensionNames.Add(VkConstants.VK_EXT_DEBUG_UTILS_EXTENSION_NAME);
            layerNames.Add(VkConstants.VK_LAYER_KHRONOS_VALIDATION);
        }

        var extPtrs = new IntPtr[extensionNames.Count];
        var layerPtrs = new IntPtr[layerNames.Count];

        try
        {
            for (int i = 0; i < extensionNames.Count; i++)
            {
                extPtrs[i] = Marshal.StringToCoTaskMemUTF8(extensionNames[i]);
            }
            for (int i = 0; i < layerNames.Count; i++)
            {
                layerPtrs[i] = Marshal.StringToCoTaskMemUTF8(layerNames[i]);
            }

            var appInfo = new VkApplicationInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_APPLICATION_INFO,
                pNext = IntPtr.Zero,
                pApplicationName = (byte*)appNamePtr,
                applicationVersion = 1,
                pEngineName = (byte*)engineNamePtr,
                engineVersion = 1,
                apiVersion = VkConstants.VK_API_VERSION_1_3,
            };

            fixed (IntPtr* extPtrsPinned = extPtrs)
            fixed (IntPtr* layerPtrsPinned = layerPtrs)
            {
                var createInfo = new VkInstanceCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,
                    pNext = IntPtr.Zero,
                    flags = 0,
                    pApplicationInfo = &appInfo,
                    enabledLayerCount = (uint)layerNames.Count,
                    ppEnabledLayerNames = (byte**)layerPtrsPinned,
                    enabledExtensionCount = (uint)extensionNames.Count,
                    ppEnabledExtensionNames = (byte**)extPtrsPinned,
                };

                VkResult result = VkApi.vkCreateInstance(in createInfo, IntPtr.Zero, out _instance);
                if (result != VkResult.VK_SUCCESS)
                {
                    throw Refusal(result, ValidationLayerEnabled);
                }

                ApiVersion = VkConstants.VK_API_VERSION_1_3;
            }
        }
        finally
        {
            for (int i = 0; i < extPtrs.Length; i++)
            {
                if (extPtrs[i] != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(extPtrs[i]);
                }
            }
            for (int i = 0; i < layerPtrs.Length; i++)
            {
                if (layerPtrs[i] != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(layerPtrs[i]);
                }
            }
            Marshal.FreeCoTaskMem(appNamePtr);
            Marshal.FreeCoTaskMem(engineNamePtr);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_instance != IntPtr.Zero)
        {
            VkApi.vkDestroyInstance(_instance, IntPtr.Zero);
            _instance = IntPtr.Zero;
        }
        _disposed = true;
    }
}
