using System.Runtime.InteropServices;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// The physical device the runtime runs on, by the order of <see cref="Choose"/>, and
/// its logical device with the graphics and async-compute queues. Selection happens before a surface exists,
/// so it cannot ask whether the graphics family can present; <see cref="Runtime.Create"/> checks that.
/// </summary>
public sealed class VulkanDevice : IDisposable
{
    private readonly IntPtr _instance;
    private IntPtr _physicalDevice;
    private IntPtr _device;
    private uint _graphicsQueueFamilyIndex;
    private uint? _asyncComputeQueueFamilyIndex;
    private IntPtr _graphicsQueue;
    private IntPtr _asyncComputeQueue;
    private bool _disposed;

    // The driver's wait behind both idle waits; a test substitutes its result.
    internal Func<IntPtr, VkResult> DeviceWaitIdle { get; set; } = VkApi.vkDeviceWaitIdle;

    /// <summary><see cref="RuntimeOptions.Log"/>.</summary>
    internal Action<string> Log { get; set; } = static line => Console.Error.WriteLine(line);

    public IntPtr Handle => _device;
    public IntPtr PhysicalDevice => _physicalDevice;
    public IntPtr GraphicsQueue => _graphicsQueue;
    public uint GraphicsQueueFamilyIndex => _graphicsQueueFamilyIndex;

    /// <summary>
    /// Queue for field compute. The same queue as <see cref="GraphicsQueue"/> when the device has no
    /// separate compute family.
    /// </summary>
    public IntPtr AsyncComputeQueue => _asyncComputeQueue;

    /// <summary>
    /// Null when no family of the device can compute; <see cref="HardwareCapabilityCheck"/> refuses
    /// such a device per К-L19.
    /// </summary>
    public uint? AsyncComputeQueueFamilyIndex => _asyncComputeQueueFamilyIndex;

    public PhysicalDeviceInfo SelectedDevice { get; private set; } = null!;
    public IReadOnlyList<PhysicalDeviceInfo> AvailableDevices { get; private set; } = Array.Empty<PhysicalDeviceInfo>();

    public VulkanDevice(VulkanInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        _instance = instance.Handle;
        EnumeratePhysicalDevices();
        SelectPhysicalDevice();
        CreateLogicalDevice();
    }

    private unsafe void EnumeratePhysicalDevices()
    {
        uint count = 0;
        VkResult enumResult = VkApi.vkEnumeratePhysicalDevices(_instance, ref count, null);
        if (enumResult != VkResult.VK_SUCCESS && enumResult != VkResult.VK_INCOMPLETE)
        {
            throw new InvalidOperationException(
                $"vkEnumeratePhysicalDevices (count query) failed: {enumResult}");
        }
        if (count == 0)
        {
            return;
        }

        var handles = new IntPtr[count];
        fixed (IntPtr* handlesPtr = handles)
        {
            enumResult = VkApi.vkEnumeratePhysicalDevices(_instance, ref count, handlesPtr);
        }
        if (enumResult != VkResult.VK_SUCCESS && enumResult != VkResult.VK_INCOMPLETE)
        {
            throw new InvalidOperationException(
                $"vkEnumeratePhysicalDevices (fill query) failed: {enumResult}");
        }

        var devices = new List<PhysicalDeviceInfo>((int)count);
        foreach (IntPtr handle in handles)
        {
            VkApi.vkGetPhysicalDeviceProperties(handle, out VkPhysicalDeviceProperties props);

            // props is a local, so its inline name buffer is already pinned.
            string deviceName = Marshal.PtrToStringUTF8((IntPtr)props.deviceName) ?? "<unknown>";

            uint qfCount = 0;
            VkApi.vkGetPhysicalDeviceQueueFamilyProperties(handle, ref qfCount, null);
            var qfProps = new VkQueueFamilyProperties[qfCount];
            fixed (VkQueueFamilyProperties* qfPtr = qfProps)
            {
                VkApi.vkGetPhysicalDeviceQueueFamilyProperties(handle, ref qfCount, qfPtr);
            }

            var queueFamilies = new List<QueueFamilyInfo>((int)qfCount);
            for (uint i = 0; i < qfCount; i++)
            {
                VkQueueFamilyProperties qf = qfProps[i];
                queueFamilies.Add(new QueueFamilyInfo(
                    Index: i,
                    QueueCount: qf.queueCount,
                    SupportsGraphics: (qf.queueFlags & VkQueueFlags.VK_QUEUE_GRAPHICS_BIT) != 0,
                    SupportsCompute: (qf.queueFlags & VkQueueFlags.VK_QUEUE_COMPUTE_BIT) != 0,
                    SupportsTransfer: (qf.queueFlags & VkQueueFlags.VK_QUEUE_TRANSFER_BIT) != 0,
                    SupportsSparseBinding: (qf.queueFlags & VkQueueFlags.VK_QUEUE_SPARSE_BINDING_BIT) != 0));
            }

            devices.Add(new PhysicalDeviceInfo(
                Handle: handle,
                DeviceName: deviceName,
                DeviceType: (PhysicalDeviceType)(int)props.deviceType,
                VendorId: props.vendorID,
                DeviceId: props.deviceID,
                ApiVersion: props.apiVersion,
                DriverVersion: props.driverVersion,
                QueueFamilies: queueFamilies));
        }

        AvailableDevices = devices;
    }

    /// <summary>
    /// The device to draw with. Hardware goes before a driver that draws on the processor, so that an old
    /// card is refused with advice and not replaced by a slow picture without a word. Among hardware one that
    /// meets the tier goes first, then a discrete GPU, an integrated and a virtual one, then the order of the
    /// driver. When none meets the tier one is chosen all the same, so that the refusal of
    /// <see cref="HardwareCapabilityCheck"/> can name it.
    /// </summary>
    /// <exception cref="CannotStartException">No device can draw.</exception>
    internal static PhysicalDeviceInfo Choose(IReadOnlyList<PhysicalDeviceInfo> devices)
    {
        PhysicalDeviceInfo? best = null;
        int bestRank = -1;
        foreach (PhysicalDeviceInfo device in devices)
        {
            if (!HasGraphicsQueueFamily(device))
            {
                continue;
            }

            int rank = RankOf(device);
            if (rank > bestRank)
            {
                best = device;
                bestRank = rank;
            }
        }

        return best ?? throw new CannotStartException(
            devices.Count == 0
                ? "this computer has no graphics device with a Vulkan driver"
                : "no Vulkan device of this computer can draw",
            "install or update the driver of your graphics card, with Vulkan 1.3");
    }

    // The steps are wide enough that a lower rule never outweighs a higher one.
    private static int RankOf(PhysicalDeviceInfo device)
    {
        int kind = device.DeviceType switch
        {
            PhysicalDeviceType.DiscreteGpu => 3,
            PhysicalDeviceType.IntegratedGpu => 2,
            PhysicalDeviceType.VirtualGpu => 1,
            _ => 0,
        };
        return (device.DeviceType == PhysicalDeviceType.Cpu ? 0 : 20)
            + (HardwareCapabilityCheck.ShortfallOf(device) is null ? 10 : 0)
            + kind;
    }

    private void SelectPhysicalDevice()
    {
        PhysicalDeviceInfo selected = Choose(AvailableDevices);
        SelectedDevice = selected;
        _physicalDevice = selected.Handle;

        foreach (QueueFamilyInfo qf in selected.QueueFamilies)
        {
            if (qf.SupportsGraphics)
            {
                _graphicsQueueFamilyIndex = qf.Index;
                break;
            }
        }

        _asyncComputeQueueFamilyIndex = FindAsyncComputeQueueFamilyIndex(selected.QueueFamilies);
    }

    /// <summary>
    /// Prefers a compute-only family, whose work runs beside the graphics queue (К-L16), and accepts
    /// any family that can compute.
    /// </summary>
    internal static uint? FindAsyncComputeQueueFamilyIndex(IReadOnlyList<QueueFamilyInfo> queueFamilies)
    {
        foreach (QueueFamilyInfo qf in queueFamilies)
        {
            if (qf.SupportsCompute && !qf.SupportsGraphics)
            {
                return qf.Index;
            }
        }
        foreach (QueueFamilyInfo qf in queueFamilies)
        {
            if (qf.SupportsCompute)
            {
                return qf.Index;
            }
        }
        return null;
    }

    private static bool HasGraphicsQueueFamily(PhysicalDeviceInfo device)
    {
        foreach (QueueFamilyInfo qf in device.QueueFamilies)
        {
            if (qf.SupportsGraphics)
            {
                return true;
            }
        }
        return false;
    }

    private unsafe void CreateLogicalDevice()
    {
        float queuePriority = 1.0f;

        // Vulkan forbids two create infos for one family, so a shared family is requested once and
        // both queue fields hold the same handle.
        bool distinctAsyncCompute =
            _asyncComputeQueueFamilyIndex.HasValue
            && _asyncComputeQueueFamilyIndex.Value != _graphicsQueueFamilyIndex;

        Span<VkDeviceQueueCreateInfo> queueCreateInfos = stackalloc VkDeviceQueueCreateInfo[distinctAsyncCompute ? 2 : 1];
        queueCreateInfos[0] = new VkDeviceQueueCreateInfo
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO,
            pNext = IntPtr.Zero,
            flags = 0,
            queueFamilyIndex = _graphicsQueueFamilyIndex,
            queueCount = 1,
            pQueuePriorities = &queuePriority,
        };
        if (distinctAsyncCompute)
        {
            queueCreateInfos[1] = new VkDeviceQueueCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO,
                pNext = IntPtr.Zero,
                flags = 0,
                queueFamilyIndex = _asyncComputeQueueFamilyIndex!.Value,
                queueCount = 1,
                pQueuePriorities = &queuePriority,
            };
        }

        IntPtr swapchainNamePtr = Marshal.StringToCoTaskMemUTF8(VkConstants.VK_KHR_SWAPCHAIN_EXTENSION_NAME);
        var extPtrs = new[] { swapchainNamePtr };

        try
        {
            fixed (VkDeviceQueueCreateInfo* queuesPtr = queueCreateInfos)
            fixed (IntPtr* extPtrsPinned = extPtrs)
            {
                var createInfo = new VkDeviceCreateInfo
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO,
                    pNext = IntPtr.Zero,
                    flags = 0,
                    queueCreateInfoCount = (uint)queueCreateInfos.Length,
                    pQueueCreateInfos = queuesPtr,
                    enabledLayerCount = 0,
                    ppEnabledLayerNames = null,
                    enabledExtensionCount = 1,
                    ppEnabledExtensionNames = (byte**)extPtrsPinned,
                    pEnabledFeatures = IntPtr.Zero,
                };

                VkResult result = VkApi.vkCreateDevice(_physicalDevice, in createInfo, IntPtr.Zero, out _device);
                if (result != VkResult.VK_SUCCESS)
                {
                    throw new InvalidOperationException($"vkCreateDevice failed: {result}");
                }
            }

            VkApi.vkGetDeviceQueue(_device, _graphicsQueueFamilyIndex, 0, out _graphicsQueue);

            if (_asyncComputeQueueFamilyIndex.HasValue)
            {
                VkApi.vkGetDeviceQueue(_device, _asyncComputeQueueFamilyIndex.Value, 0, out _asyncComputeQueue);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(swapchainNamePtr);
        }
    }

    /// <summary>
    /// Blocks until the device is idle, and throws when that was not reached: the caller is about to
    /// replace resources the GPU may still use, and a failed quiesce aborts the transition
    /// (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 1.1, atomic commit and best-effort reclaim).
    /// </summary>
    /// <exception cref="DeviceLostException">The device is lost.</exception>
    /// <exception cref="InvalidOperationException">The wait failed for another reason.</exception>
    public void WaitIdle()
    {
        if (_device != IntPtr.Zero)
        {
            ThrowUnlessIdle(DeviceWaitIdle(_device));
        }
    }

    /// <summary>
    /// The wait before final release. A failure other than device loss is written to <see cref="Log"/> and
    /// the release goes on: teardown can run while another exception unwinds, and a throw here would
    /// hide that one and leak every handle.
    /// </summary>
    /// <exception cref="DeviceLostException">The device is lost.</exception>
    public void WaitIdleForTeardown()
    {
        if (_device != IntPtr.Zero)
        {
            ReportUnlessIdle(DeviceWaitIdle(_device), Log);
        }
    }

    internal static void ThrowUnlessIdle(VkResult result)
    {
        DeviceLost.ThrowIfLost(result, new DeviceLostContext(VulkanCall.DeviceWaitIdle));
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkDeviceWaitIdle failed: {result}");
        }
    }

    internal static void ReportUnlessIdle(VkResult result, Action<string> log)
    {
        DeviceLost.ThrowIfLost(result, new DeviceLostContext(VulkanCall.DeviceWaitIdle));
        if (result != VkResult.VK_SUCCESS)
        {
            log($"vkDeviceWaitIdle failed during teardown: {result}; releasing GPU resources anyway.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_device != IntPtr.Zero)
        {
            VkApi.vkDestroyDevice(_device, IntPtr.Zero);
            _device = IntPtr.Zero;
        }
        _disposed = true;
    }
}
