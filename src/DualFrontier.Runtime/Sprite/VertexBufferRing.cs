using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Sprite;

/// <summary>
/// Sprite vertices for the GPU, one slot per frame index modulo <see cref="FrameCount"/>. A slot
/// holds one batch, and the CPU writes it in place, so a slot must not be begun again while a
/// batch in it can still be drawn. Two rules keep that:
/// <list type="bullet">
/// <item>until the batch is submitted, <see cref="BeginFrame"/> refuses its slot;</item>
/// <item>from the submission to the end of the GPU's read, the caller's frame fence is the only
/// protection. The ring sees no fence: wait it before beginning a frame whose slot the submission
/// may use (VULKAN_SUBSTRATE section 5.3, graphics-side frame synchronization).</item>
/// </list>
/// Submitting one recording a second time, after its slot was begun again, is not detected.
/// The memory is host-coherent, so a submission sees every write made before it.
/// </summary>
public sealed class VertexBufferRing : IDisposable
{
    private readonly VulkanDevice _device;
    private readonly VulkanBuffer _buffer;
    private readonly int _frameCount;
    private readonly int _maxSpritesPerFrame;
    private readonly ulong _chunkSize;
    private readonly RecordedBatch[] _slotBatches;
    private uint _activeSlot;
    private IntPtr _mappedPtr;
    private ulong _writeOffset;
    private int _spritesSubmittedThisFrame;
    private bool _disposed;

    /// <summary>Size of one slot in bytes.</summary>
    public ulong ChunkSize => _chunkSize;

    /// <summary>
    /// Number of slots, fixed at construction. A swapchain that grows past it shares slots between
    /// images, which the two rules above still cover.
    /// </summary>
    public int FrameCount => _frameCount;

    /// <summary>Sprites one slot can hold.</summary>
    public int MaxSpritesPerFrame => _maxSpritesPerFrame;

    /// <summary>The VkBuffer to bind, at the offset <see cref="EndFrame"/> returns.</summary>
    public IntPtr Handle => _buffer.Handle;

    /// <summary>Sprites written since the last <see cref="BeginFrame"/>.</summary>
    public int SpritesSubmittedThisFrame => _spritesSubmittedThisFrame;

    public VertexBufferRing(
        VulkanDevice device,
        MemoryAllocator allocator,
        int frameCount,
        int maxSpritesPerFrame)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(allocator);
        if (frameCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount), "Frame count must be positive.");
        }
        if (maxSpritesPerFrame <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSpritesPerFrame), "Max sprites per frame must be positive.");
        }

        _device = device;
        _frameCount = frameCount;
        _maxSpritesPerFrame = maxSpritesPerFrame;
        _slotBatches = new RecordedBatch[frameCount];
        // 4 vertices of 20 bytes (SpriteVertex) per sprite.
        _chunkSize = (ulong)maxSpritesPerFrame * 4UL * 20UL;
        ulong totalSize = _chunkSize * (ulong)frameCount;

        _buffer = new VulkanBuffer(
            device, allocator, totalSize,
            VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            VkBufferUsageFlagsPublic.VertexBuffer);
    }

    /// <summary>
    /// Opens the slot of <paramref name="frameIndex"/> for writing. The same index may come twice in
    /// a row: a recreated swapchain restarts its indices, and a mailbox present can release an image
    /// at once. What is refused is a slot whose batch is recorded and not submitted, because that
    /// batch would draw the new vertices.
    /// </summary>
    /// <exception cref="InvalidOperationException">A frame is open, or the slot's batch awaits
    /// submission.</exception>
    public void BeginFrame(uint frameIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_mappedPtr != IntPtr.Zero)
        {
            throw new InvalidOperationException("VertexBufferRing.BeginFrame called twice without EndFrame.");
        }

        uint slot = frameIndex % (uint)_frameCount;
        if (_slotBatches[slot].AwaitsSubmission)
        {
            throw new InvalidOperationException(
                $"VertexBufferRing.BeginFrame: slot {slot} holds a sprite batch that is recorded and not " +
                "submitted; its draws would read the new vertices. Submit or reset its command buffer " +
                "first, or put all sprites of the frame into one batch.");
        }

        _activeSlot = slot;
        ulong chunkOffset = slot * _chunkSize;

        VkResult result = VkApi.vkMapMemory(
            _device.Handle,
            _buffer.Allocation.DeviceMemory,
            _buffer.Allocation.Offset + chunkOffset,
            _chunkSize,
            0,
            out _mappedPtr);
        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException($"vkMapMemory (vertex ring) failed: {result}");
        }

        _writeOffset = 0;
        _spritesSubmittedThisFrame = 0;
    }

    /// <summary>
    /// Writes one quad into the open slot, in the vertex order <see cref="SpriteIndexBuffer"/>
    /// expects.
    /// </summary>
    public unsafe void WriteSprite(in SpriteVertex tl, in SpriteVertex tr, in SpriteVertex br, in SpriteVertex bl)
    {
        if (_mappedPtr == IntPtr.Zero)
        {
            throw new InvalidOperationException("VertexBufferRing.WriteSprite without BeginFrame.");
        }
        if (_spritesSubmittedThisFrame >= _maxSpritesPerFrame)
        {
            throw new InvalidOperationException(
                $"VertexBufferRing capacity exceeded ({_maxSpritesPerFrame} sprites per frame).");
        }

        byte* dst = (byte*)_mappedPtr + _writeOffset;
        *(SpriteVertex*)(dst + 0) = tl;
        *(SpriteVertex*)(dst + 20) = tr;
        *(SpriteVertex*)(dst + 40) = br;
        *(SpriteVertex*)(dst + 60) = bl;

        _writeOffset += 80;
        _spritesSubmittedThisFrame++;
    }

    /// <summary>
    /// Closes the open slot and returns its byte offset in the buffer. The slot stays closed to
    /// <see cref="BeginFrame"/> until the current recording of <paramref name="commandBuffer"/>, the
    /// one that draws this batch, is submitted or discarded.
    /// </summary>
    public ulong EndFrame(VulkanCommandBuffer commandBuffer)
    {
        ArgumentNullException.ThrowIfNull(commandBuffer);
        if (_mappedPtr == IntPtr.Zero)
        {
            throw new InvalidOperationException("VertexBufferRing.EndFrame without BeginFrame.");
        }

        VkApi.vkUnmapMemory(_device.Handle, _buffer.Allocation.DeviceMemory);
        _mappedPtr = IntPtr.Zero;
        _slotBatches[_activeSlot] = new RecordedBatch(commandBuffer, commandBuffer.Recording);

        return _activeSlot * _chunkSize;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_mappedPtr != IntPtr.Zero)
        {
            VkApi.vkUnmapMemory(_device.Handle, _buffer.Allocation.DeviceMemory);
            _mappedPtr = IntPtr.Zero;
        }
        _buffer.Dispose();
        _disposed = true;
    }

    /// <summary>The batch last written into a slot: the command buffer that draws it, and which
    /// recording of that buffer.</summary>
    private readonly record struct RecordedBatch(VulkanCommandBuffer? CommandBuffer, ulong Recording)
    {
        public bool AwaitsSubmission => CommandBuffer is not null && CommandBuffer.AwaitsSubmission(Recording);
    }
}
