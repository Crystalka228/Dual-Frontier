using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// A VkBuffer with memory from a <see cref="MemoryAllocator"/>. Disposing destroys the buffer; its
/// memory stays with the allocator.
/// </summary>
public sealed class VulkanBuffer : IDisposable
{
    private readonly IntPtr _device;
    private readonly MemoryAllocator _allocator;
    private IntPtr _buffer;
    private MemoryAllocation _allocation;
    private bool _disposed;

    public IntPtr Handle => _buffer;
    public ulong Size { get; }
    public VkMemoryPropertyFlagsPublic MemoryProperties { get; }
    public MemoryAllocation Allocation => _allocation;

    internal VkBufferUsageFlags Usage { get; }

    public VulkanBuffer(
        VulkanDevice device,
        MemoryAllocator allocator,
        ulong size,
        VkMemoryPropertyFlagsPublic memoryProperties,
        VkBufferUsageFlagsPublic usage)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(allocator);
        if (size == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Buffer size must be > 0.");
        }

        _device = device.Handle;
        _allocator = allocator;
        Size = size;
        MemoryProperties = memoryProperties;
        Usage = (VkBufferUsageFlags)(uint)usage;

        unsafe
        {
            var createInfo = new VkBufferCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO,
                pNext = IntPtr.Zero,
                flags = 0,
                size = size,
                usage = Usage,
                sharingMode = VkSharingMode.VK_SHARING_MODE_EXCLUSIVE,
                queueFamilyIndexCount = 0,
                pQueueFamilyIndices = null,
            };

            VkResult result = VkApi.vkCreateBuffer(_device, in createInfo, IntPtr.Zero, out _buffer);
            if (result != VkResult.VK_SUCCESS)
            {
                throw new InvalidOperationException($"vkCreateBuffer failed: {result}");
            }
        }

        VkApi.vkGetBufferMemoryRequirements(_device, _buffer, out VkMemoryRequirements memReqs);
        try
        {
            _allocation = allocator.Allocate(memReqs.size, memReqs.alignment, (VkMemoryPropertyFlags)(uint)memoryProperties, memReqs.memoryTypeBits);
        }
        catch
        {
            VkApi.vkDestroyBuffer(_device, _buffer, IntPtr.Zero);
            _buffer = IntPtr.Zero;
            throw;
        }
        VkResult bindResult = VkApi.vkBindBufferMemory(_device, _buffer, _allocation.DeviceMemory, _allocation.Offset);
        if (bindResult != VkResult.VK_SUCCESS)
        {
            VkApi.vkDestroyBuffer(_device, _buffer, IntPtr.Zero);
            _buffer = IntPtr.Zero;
            throw new InvalidOperationException($"vkBindBufferMemory failed: {bindResult}");
        }
    }

    /// <summary>The address of the buffer for the CPU, good until the allocator is disposed or reset
    /// (<see cref="MemoryAllocator.Map"/>).</summary>
    public IntPtr Map()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _allocator.Map(in _allocation);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_buffer != IntPtr.Zero)
        {
            VkApi.vkDestroyBuffer(_device, _buffer, IntPtr.Zero);
            _buffer = IntPtr.Zero;
        }
        _disposed = true;
    }
}

/// <summary>
/// The values of <c>VkBufferUsageFlags</c> for callers outside this assembly, which do not see the
/// Vulkan enums.
/// </summary>
[Flags]
public enum VkBufferUsageFlagsPublic : uint
{
    TransferSrc = 0x00000001,
    TransferDst = 0x00000002,
    UniformTexelBuffer = 0x00000004,
    StorageTexelBuffer = 0x00000008,
    UniformBuffer = 0x00000010,
    StorageBuffer = 0x00000020,
    IndexBuffer = 0x00000040,
    VertexBuffer = 0x00000080,
    IndirectBuffer = 0x00000100,
}
