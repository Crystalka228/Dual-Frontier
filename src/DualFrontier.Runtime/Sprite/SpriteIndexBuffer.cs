using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Sprite;

/// <summary>
/// Constant uint16 indices for a run of quads: two triangles (0,1,2 and 2,3,0) over the vertices
/// top-left, top-right, bottom-right, bottom-left. Quad q already points at vertices 4q to 4q+3, so
/// a draw always starts at index 0 and selects its quads with the vertex offset alone.
/// </summary>
public sealed class SpriteIndexBuffer : IDisposable
{
    public const int IndicesPerQuad = 6;

    /// <summary>
    /// Quads one draw can cover. The last vertex must stay addressable by a uint16 index;
    /// <see cref="SpriteRenderer"/> splits a longer run into several draws.
    /// </summary>
    public const int MaxUint16Quads = 10_000;

    private readonly VulkanBuffer _buffer;
    private readonly int _quadCapacity;
    private bool _disposed;

    public IntPtr Handle => _buffer.Handle;
    public int QuadCapacity => _quadCapacity;
    public int IndexCount => _quadCapacity * IndicesPerQuad;

    public unsafe SpriteIndexBuffer(
        VulkanDevice device,
        MemoryAllocator allocator,
        int quadCapacity)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(allocator);
        if (quadCapacity <= 0 || quadCapacity > MaxUint16Quads)
        {
            throw new ArgumentOutOfRangeException(nameof(quadCapacity),
                $"Quad capacity must be 1..{MaxUint16Quads} (uint16 index range constraint).");
        }

        _quadCapacity = quadCapacity;
        ulong totalBytes = (ulong)quadCapacity * (ulong)IndicesPerQuad * sizeof(ushort);

        _buffer = new VulkanBuffer(
            device, allocator, totalBytes,
            VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            VkBufferUsageFlagsPublic.IndexBuffer);

        VkResult mapResult = VkApi.vkMapMemory(
            device.Handle,
            _buffer.Allocation.DeviceMemory,
            _buffer.Allocation.Offset,
            totalBytes,
            0,
            out IntPtr mappedPtr);
        if (mapResult != VkResult.VK_SUCCESS)
        {
            _buffer.Dispose();
            throw new InvalidOperationException($"vkMapMemory (index buffer pre-pop) failed: {mapResult}");
        }

        try
        {
            ushort* indices = (ushort*)mappedPtr;
            for (int q = 0; q < quadCapacity; q++)
            {
                int baseVertex = q * 4;
                int baseIndex = q * IndicesPerQuad;
                indices[baseIndex + 0] = (ushort)(baseVertex + 0);
                indices[baseIndex + 1] = (ushort)(baseVertex + 1);
                indices[baseIndex + 2] = (ushort)(baseVertex + 2);
                indices[baseIndex + 3] = (ushort)(baseVertex + 2);
                indices[baseIndex + 4] = (ushort)(baseVertex + 3);
                indices[baseIndex + 5] = (ushort)(baseVertex + 0);
            }
        }
        finally
        {
            VkApi.vkUnmapMemory(device.Handle, _buffer.Allocation.DeviceMemory);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _buffer.Dispose();
        _disposed = true;
    }
}
