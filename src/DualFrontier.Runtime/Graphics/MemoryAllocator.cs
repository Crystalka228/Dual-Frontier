using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>The values of VkMemoryPropertyFlags for callers outside this assembly.</summary>
[Flags]
public enum VkMemoryPropertyFlagsPublic : uint
{
    DeviceLocal = 0x00000001,
    HostVisible = 0x00000002,
    HostCoherent = 0x00000004,
    HostCached = 0x00000008,
    LazilyAllocated = 0x00000010,
}

/// <summary>
/// Device memory in one block for each memory type, handed out from front to back. Nothing is given
/// back on its own: <see cref="Reset"/> empties every block at once, and disposing frees them.
///
/// <para>
/// Only <see cref="Map"/> maps this memory. Vulkan lets a block be mapped once at a time, and buffers that
/// know nothing of each other lie in the same one.
/// </para>
/// </summary>
public sealed class MemoryAllocator : IDisposable
{
    private const ulong DefaultBlockSize = 64UL * 1024UL * 1024UL;

    private readonly IntPtr _device;
    private readonly IntPtr _physicalDevice;
    private readonly Dictionary<uint, MemoryBlock> _blocks = new();
    private bool _disposed;

    public MemoryAllocator(VulkanDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device.Handle;
        _physicalDevice = device.PhysicalDevice;
    }

    /// <summary>
    /// Takes a region from the block of the first memory type that fits. The caller binds it to a
    /// buffer or an image.
    /// </summary>
    /// <exception cref="InvalidOperationException">The block has no room left, or the region is larger
    /// than a block.</exception>
    public MemoryAllocation Allocate(
        ulong size,
        ulong alignment,
        VkMemoryPropertyFlagsPublic requiredProperties,
        uint memoryTypeBits)
    {
        return Allocate(size, alignment, (VkMemoryPropertyFlags)(uint)requiredProperties, memoryTypeBits);
    }

    internal MemoryAllocation Allocate(
        ulong size,
        ulong alignment,
        VkMemoryPropertyFlags requiredProperties,
        uint memoryTypeBits)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        uint memoryTypeIndex = FindMemoryType(memoryTypeBits, requiredProperties, out VkMemoryPropertyFlags properties);

        if (!_blocks.TryGetValue(memoryTypeIndex, out MemoryBlock block))
        {
            var allocInfo = new VkMemoryAllocateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO,
                pNext = IntPtr.Zero,
                allocationSize = DefaultBlockSize,
                memoryTypeIndex = memoryTypeIndex,
            };
            VkResult result = VkApi.vkAllocateMemory(_device, in allocInfo, IntPtr.Zero, out IntPtr memory);
            if (result != VkResult.VK_SUCCESS)
            {
                throw new InvalidOperationException(
                    $"vkAllocateMemory failed: {result} (size={DefaultBlockSize}, memoryTypeIndex={memoryTypeIndex})");
            }
            // Kept at once: the region may not fit, and the block must be freed all the same.
            block = new MemoryBlock(memory, DefaultBlockSize, 0, properties, Mapped: IntPtr.Zero);
            _blocks[memoryTypeIndex] = block;
        }

        ulong alignedOffset = AlignUp(block.UsedBytes, alignment);
        ulong newUsedBytes = alignedOffset + size;
        if (newUsedBytes > block.Capacity)
        {
            throw new InvalidOperationException(
                $"MemoryAllocator bumper exhausted (memoryTypeIndex={memoryTypeIndex}, " +
                $"requested {size} bytes aligned {alignment}, available {block.Capacity - alignedOffset}). " +
                "Only Reset() gives memory back.");
        }

        _blocks[memoryTypeIndex] = block with { UsedBytes = newUsedBytes };
        return new MemoryAllocation(block.DeviceMemory, alignedOffset, size, memoryTypeIndex);
    }

    /// <summary>
    /// The address of a region for the CPU. The first call maps the whole block, which then stays mapped until
    /// the allocator is disposed. A write is seen by every submission made after it, because memory that would need a
    /// flush for that is refused: nobody here flushes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The memory is not host visible and host coherent, or the driver
    /// refuses.</exception>
    public IntPtr Map(in MemoryAllocation allocation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        MemoryBlock block = _blocks[allocation.MemoryTypeIndex];
        if (!CanBeMapped(block.Properties))
        {
            throw new InvalidOperationException(
                $"Memory of the type {allocation.MemoryTypeIndex} ({block.Properties}) cannot be mapped; ask for " +
                "host visible and host coherent memory.");
        }
        if (block.Mapped == IntPtr.Zero)
        {
            VkResult result = VkApi.vkMapMemory(
                _device, block.DeviceMemory, offset: 0, block.Capacity, flags: 0, out IntPtr mapped);
            if (result != VkResult.VK_SUCCESS)
            {
                throw new InvalidOperationException($"vkMapMemory failed: {result}");
            }
            block = block with { Mapped = mapped };
            _blocks[allocation.MemoryTypeIndex] = block;
        }
        return block.Mapped + (nint)allocation.Offset;
    }

    /// <summary>Whether <see cref="Map"/> takes memory of these properties.</summary>
    internal static bool CanBeMapped(VkMemoryPropertyFlags properties)
    {
        const VkMemoryPropertyFlags Needed =
            VkMemoryPropertyFlags.VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT
            | VkMemoryPropertyFlags.VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
        return (properties & Needed) == Needed;
    }

    /// <summary>
    /// Empties every block. No buffer or image may still use this memory, so the device must be idle.
    /// </summary>
    public void Reset()
    {
        foreach ((uint key, MemoryBlock block) in _blocks.ToList())
        {
            _blocks[key] = block with { UsedBytes = 0 };
        }
    }

    /// <summary>Bytes handed out of all blocks.</summary>
    internal ulong UsedBytes
    {
        get
        {
            ulong used = 0;
            foreach (MemoryBlock block in _blocks.Values)
            {
                used += block.UsedBytes;
            }
            return used;
        }
    }

    private uint FindMemoryType(
        uint typeBits, VkMemoryPropertyFlags requiredProperties, out VkMemoryPropertyFlags properties)
    {
        VkApi.vkGetPhysicalDeviceMemoryProperties(_physicalDevice, out VkPhysicalDeviceMemoryProperties memProps);
        for (uint i = 0; i < memProps.memoryTypeCount; i++)
        {
            bool typeOk = (typeBits & (1u << (int)i)) != 0;
            VkMemoryType memType = memProps.GetMemoryType((int)i);
            bool propsOk = (memType.propertyFlags & requiredProperties) == requiredProperties;
            if (typeOk && propsOk)
            {
                properties = memType.propertyFlags;
                return i;
            }
        }
        throw new InvalidOperationException(
            $"No suitable memory type found (typeBits=0x{typeBits:X}, requiredProperties={requiredProperties})");
    }

    private static ulong AlignUp(ulong value, ulong alignment)
    {
        if (alignment == 0)
        {
            return value;
        }
        return (value + alignment - 1) & ~(alignment - 1);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        foreach ((_, MemoryBlock block) in _blocks)
        {
            // Freeing a mapped block unmaps it.
            VkApi.vkFreeMemory(_device, block.DeviceMemory, IntPtr.Zero);
        }
        _blocks.Clear();
        _disposed = true;
    }
}

/// <summary>A region of a block: what vkBindBufferMemory and vkBindImageMemory take.</summary>
public readonly record struct MemoryAllocation(IntPtr DeviceMemory, ulong Offset, ulong Size, uint MemoryTypeIndex);

internal record struct MemoryBlock(
    IntPtr DeviceMemory, ulong Capacity, ulong UsedBytes, VkMemoryPropertyFlags Properties, IntPtr Mapped);
