using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Window;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>
/// How the allocator hands out memory and maps it, on a real device: which memory types there are is the driver's
/// to say.
/// </summary>
public sealed class MemoryAllocatorTests : IDisposable
{
    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;

    public MemoryAllocatorTests()
    {
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
    }

    public void Dispose()
    {
        _device.Dispose();
        _instance.Dispose();
    }

    [RequiresVulkanFact]
    public void Allocate_returns_allocation_with_aligned_offset_zero_on_first_call()
    {
        using var allocator = new MemoryAllocator(_device);

        MemoryAllocation alloc = allocator.Allocate(
            size: 1024,
            alignment: 256,
            requiredProperties: VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
            memoryTypeBits: uint.MaxValue);

        alloc.Size.Should().Be(1024UL);
        alloc.Offset.Should().Be(0UL);
        alloc.DeviceMemory.Should().NotBe(IntPtr.Zero);
    }

    [RequiresVulkanFact]
    public void Allocate_bumps_offset_aligned_to_requested_alignment()
    {
        using var allocator = new MemoryAllocator(_device);
        var props = VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent;

        MemoryAllocation a = allocator.Allocate(100, 256, props, uint.MaxValue);
        MemoryAllocation b = allocator.Allocate(100, 256, props, uint.MaxValue);

        a.Offset.Should().Be(0UL);
        b.Offset.Should().Be(256UL, "the next region begins at the first aligned place behind the last");
    }

    [RequiresVulkanFact]
    public void Reset_rewinds_offset_to_zero()
    {
        using var allocator = new MemoryAllocator(_device);
        var props = VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent;

        allocator.Allocate(1024, 1, props, uint.MaxValue);
        allocator.Reset();
        MemoryAllocation after = allocator.Allocate(512, 1, props, uint.MaxValue);

        after.Offset.Should().Be(0UL);
    }

    [RequiresVulkanFact]
    public unsafe void Two_buffers_of_one_block_can_be_written_at_the_same_time()
    {
        using var allocator = new MemoryAllocator(_device);
        using VulkanBuffer one = HostBuffer(allocator);
        using VulkanBuffer other = HostBuffer(allocator);
        one.Allocation.DeviceMemory.Should().Be(other.Allocation.DeviceMemory);

        var first = new Span<byte>((void*)one.Map(), 256);
        var second = new Span<byte>((void*)other.Map(), 256);
        first.Fill(1);
        second.Fill(2);

        first.ToArray().Should().OnlyContain(value => value == 1);
        second.ToArray().Should().OnlyContain(value => value == 2);
        other.Map().Should().Be(one.Map() + (nint)(other.Allocation.Offset - one.Allocation.Offset));
    }

    /// <summary>
    /// Memory that needs a flush would show the card what was there before, and on many computers never: hosts without
    /// such a memory type are common, so the rule is held here and not by a buffer.
    /// </summary>
    [Theory]
    [InlineData(VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent, true)]
    [InlineData(
        VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent | VkMemoryPropertyFlagsPublic.DeviceLocal,
        true)]
    [InlineData(VkMemoryPropertyFlagsPublic.HostVisible, false)]
    [InlineData(VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCached, false)]
    [InlineData(VkMemoryPropertyFlagsPublic.DeviceLocal, false)]
    public void Only_memory_that_needs_no_flush_is_mapped(VkMemoryPropertyFlagsPublic properties, bool expected)
        => MemoryAllocator.CanBeMapped((VkMemoryPropertyFlags)(uint)properties).Should().Be(expected);

    [RequiresVulkanFact]
    public void A_block_stays_mapped_over_a_reset()
    {
        using var allocator = new MemoryAllocator(_device);
        using VulkanBuffer before = HostBuffer(allocator);
        IntPtr address = before.Map();

        allocator.Reset();

        using VulkanBuffer after = HostBuffer(allocator);
        after.Map().Should().Be(address);
    }

    [RequiresVulkanFact]
    public void A_disposed_buffer_is_not_mapped()
    {
        using var allocator = new MemoryAllocator(_device);
        VulkanBuffer buffer = HostBuffer(allocator);
        buffer.Dispose();

        buffer.Invoking(b => b.Map()).Should().Throw<ObjectDisposedException>();
    }

    [RequiresVulkanFact]
    public void Dispose_does_not_throw()
    {
        var allocator = new MemoryAllocator(_device);
        allocator.Dispose();
        var act = () => allocator.Dispose();
        act.Should().NotThrow();
    }

    [RequiresVulkanFact]
    public void Use_after_dispose_throws_object_disposed()
    {
        var allocator = new MemoryAllocator(_device);
        allocator.Dispose();
        var act = () => allocator.Allocate(100, 1, VkMemoryPropertyFlagsPublic.HostVisible, uint.MaxValue);
        act.Should().Throw<ObjectDisposedException>();
    }

    [RequiresVulkanFact]
    public void VulkanBuffer_with_storage_buffer_usage_constructs_and_binds_memory()
    {
        using var allocator = new MemoryAllocator(_device);
        using var buffer = new VulkanBuffer(
            _device,
            allocator,
            size: 4096,
            memoryProperties: VkMemoryPropertyFlagsPublic.DeviceLocal,
            usage: VkBufferUsageFlagsPublic.StorageBuffer | VkBufferUsageFlagsPublic.TransferDst);

        buffer.Handle.Should().NotBe(IntPtr.Zero);
        buffer.Size.Should().Be(4096UL);
    }

    private VulkanBuffer HostBuffer(MemoryAllocator allocator) => new(
        _device, allocator, 256, VkMemoryPropertyFlagsPublic.HostVisible | VkMemoryPropertyFlagsPublic.HostCoherent,
        VkBufferUsageFlagsPublic.VertexBuffer);
}
